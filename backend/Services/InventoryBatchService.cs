using System.Data;
using System.Text.Json;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace ERP.Warehouse.Api.Services;

public sealed record AllocatedBatchDetail(
    Guid BatchId,
    string BatchNumber,
    DateOnly ExpiryDate,
    decimal Quantity,
    decimal UnitCost,
    decimal? ClearanceDiscountPercent,
    string? ClearanceBundleTag,
    string AlertLevel,
    int DaysRemaining);

public sealed record BatchAllocationPlanResult(
    IReadOnlyList<AllocatedBatchDetail> Allocations,
    decimal WeightedUnitCost,
    decimal? EffectiveClearanceDiscountPercent,
    string? ClearanceBundleTag,
    bool HasCriticalWarning,
    int? MinDaysRemaining,
    bool ExpiredOverrideUsed);

public sealed class BatchOperationException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }
    public string Domain { get; }
    public Dictionary<string, object>? Metadata { get; }

    public BatchOperationException(
        int statusCode,
        string errorCode,
        string domain = "INVENTORY",
        Dictionary<string, object>? metadata = null)
        : base(errorCode)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        Domain = domain;
        Metadata = metadata;
    }
}

public interface IInventoryBatchService
{
    DateOnly GetTenantToday(string? countryCode = "IQ");

    Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> ReceiveBatchesInTransactionAsync(
        Guid tenantId,
        Guid? branchId,
        Guid warehouseId,
        Product product,
        decimal expectedQuantity,
        decimal unitCost,
        IReadOnlyList<BatchSplitInputDto>? splits,
        string sourceType,
        Guid? sourceId,
        Guid? supplierId,
        string actorName,
        bool canOverridePastExpiry,
        CancellationToken ct = default);

    Task<BatchAllocationPlanResult> AllocateBatchesInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Product product,
        decimal requiredQuantity,
        string documentType,
        Guid documentId,
        Guid? documentLineId,
        Guid? requestedBatchId,
        string? requestedBatchCode,
        bool reserveOnly,
        bool requestExpiredOverride,
        bool userHasExpiredOverridePermission,
        string actorName,
        CancellationToken ct = default);

    Task<IReadOnlyList<(Guid BatchId, Guid ProductId, decimal Quantity, decimal UnitCost)>> FulfillReservedAllocationsInTransactionAsync(
        Guid tenantId,
        string documentType,
        Guid documentId,
        CancellationToken ct = default);

    Task ReleaseReservedAllocationsInTransactionAsync(
        Guid tenantId,
        string documentType,
        Guid documentId,
        CancellationToken ct = default);

    Task<(Guid? RestoredBatchId, int SellableRestoredQty, int ExpiredQuarantinedQty)> HandleSalesReturnBatchInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Guid invoiceId,
        Product product,
        int sellableQty,
        int damagedQty,
        Guid? explicitBatchId,
        Guid? rmaReturnId,
        string rmaNumber,
        string reason,
        string actorName,
        CancellationToken ct = default);

    Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> DeductBatchesForAdjustmentInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Product product,
        decimal quantity,
        Guid? explicitBatchId,
        CancellationToken ct = default);

    Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> TransferBatchesIntoDestinationInTransactionAsync(
        Guid tenantId,
        Guid? destinationBranchId,
        Guid destinationWarehouseId,
        Guid sourceTransferId,
        IReadOnlyList<(InventoryBatch SourceBatch, Product Product, decimal Quantity)> transferItems,
        CancellationToken ct = default);

    Task<IReadOnlyList<InventoryBatchDto>> GetBatchesAsync(
        Guid tenantId,
        Guid? warehouseId = null,
        Guid? productId = null,
        string? alertLevel = null,
        string? status = null,
        string? search = null,
        bool includeDepleted = false,
        int limit = 250,
        CancellationToken ct = default);

    Task<IReadOnlyList<InventoryBatchDto>> GetProductBatchesForPosAsync(
        Guid tenantId,
        Guid warehouseId,
        Guid productId,
        CancellationToken ct = default);

    Task<InventoryBatchDto?> LookupBatchByCodeAsync(
        Guid tenantId,
        Guid warehouseId,
        string code,
        CancellationToken ct = default);

    Task<ExpiryRadarSummaryDto> GetRadarSummaryAsync(
        Guid tenantId,
        Guid? warehouseId = null,
        bool forceRefresh = false,
        CancellationToken ct = default);

    Task<BatchScanResultDto> ScanTenantBatchesAsync(
        Guid tenantId,
        CancellationToken ct = default);

    Task<InventoryBatchDto> DisposeExpiredBatchAsync(
        Guid tenantId,
        Guid batchId,
        DisposeExpiredBatchRequest request,
        string actorName,
        CancellationToken ct = default);

    Task<object> ReturnBatchToSupplierAsync(
        Guid tenantId,
        Guid batchId,
        ReturnBatchToSupplierRequest request,
        string actorName,
        CancellationToken ct = default);

    Task<InventoryBatchDto> CreateExpiryClearancePromoAsync(
        Guid tenantId,
        Guid batchId,
        CreateExpiryClearancePromoRequest request,
        string actorName,
        CancellationToken ct = default);

    Task<InventoryBatchDto> SetBatchQuarantineAsync(
        Guid tenantId,
        Guid batchId,
        QuarantineBatchRequest request,
        string actorName,
        CancellationToken ct = default);

    Task InvalidateSummaryCacheAsync(Guid tenantId);
}

public class InventoryBatchService : IInventoryBatchService
{
    private readonly AppDbContext _context;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher _realtimePublisher;
    private readonly ILogger<InventoryBatchService> _logger;
    private readonly IDatabase? _redisDb;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;
    private readonly IInventoryCostService _costService;

    public InventoryBatchService(
        AppDbContext context,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService auditLogService,
        IRealtimeEventPublisher realtimePublisher,
        ILogger<InventoryBatchService> logger,
        IInventoryCostService costService,
        IConnectionMultiplexer? redis = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _sequenceGenerator = sequenceGenerator;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _logger = logger;
        _costService = costService;
        _redisDb = redis?.GetDatabase();
        _profitabilityCache = profitabilityCache;
    }

    private static TimeZoneInfo GetTenantTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Baghdad");
        }
        catch
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Arabic Standard Time");
            }
            catch
            {
                return TimeZoneInfo.CreateCustomTimeZone("Asia/Baghdad", TimeSpan.FromHours(3), "Iraq Standard Time", "Iraq Standard Time");
            }
        }
    }

    public DateOnly GetTenantToday(string? countryCode = "IQ")
    {
        var tz = GetTenantTimeZone();
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        return DateOnly.FromDateTime(localNow);
    }

    private static string RadarCacheKey(Guid tenantId, Guid? warehouseId) =>
        warehouseId.HasValue && warehouseId.Value != Guid.Empty
            ? $"erp:{tenantId}:expiry:radar_summary:{warehouseId.Value}"
            : $"erp:{tenantId}:expiry:radar_summary";

    private async Task<CompanyFeatures> GetTenantFeaturesAsync(Guid tenantId, CancellationToken ct)
    {
        var features = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Features)
            .FirstOrDefaultAsync(ct);
        return features ?? new CompanyFeatures();
    }

    private static (int WarningDays, int CriticalDays) ResolveThresholds(Product? product, CompanyFeatures features)
    {
        var warning = Math.Max(1, product?.ExpiryAlertDaysWarning ?? features.ExpiryAlertDaysWarning);
        var critical = Math.Clamp(product?.ExpiryAlertDaysCritical ?? features.ExpiryAlertDaysCritical, 0, warning);
        return (warning, critical);
    }

    private static (string Status, string AlertLevel) EvaluateStatusAndAlert(
        DateOnly expiryDate,
        decimal remainingQuantity,
        string currentStatus,
        DateOnly today,
        int warningDays,
        int criticalDays)
    {
        var daysRemaining = expiryDate.DayNumber - today.DayNumber;
        var alert = daysRemaining <= 0
            ? ExpiryAlertLevels.Expired
            : daysRemaining <= criticalDays
                ? ExpiryAlertLevels.Critical
                : daysRemaining <= warningDays
                    ? ExpiryAlertLevels.Warning
                    : ExpiryAlertLevels.Safe;

        if (string.Equals(currentStatus, InventoryBatchStatuses.WrittenOff, StringComparison.OrdinalIgnoreCase))
        {
            return (InventoryBatchStatuses.WrittenOff, alert);
        }

        if (remainingQuantity <= 0m)
        {
            return (InventoryBatchStatuses.Depleted, alert);
        }

        if (string.Equals(currentStatus, InventoryBatchStatuses.Quarantined, StringComparison.OrdinalIgnoreCase))
        {
            return (InventoryBatchStatuses.Quarantined, alert);
        }

        if (daysRemaining <= 0)
        {
            return (InventoryBatchStatuses.Expired, ExpiryAlertLevels.Expired);
        }

        if (daysRemaining <= warningDays)
        {
            return (InventoryBatchStatuses.NearExpiry, alert);
        }

        return (InventoryBatchStatuses.Active, ExpiryAlertLevels.Safe);
    }

    private async Task<string> GenerateBatchNumberAsync(Guid tenantId, DateOnly today, CancellationToken ct)
    {
        var seqCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.BatchLot, ct);
        var digits = new string(seqCode.Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(digits))
        {
            digits = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        }
        return $"LOT-{today:yyyyMMdd}-{digits}";
    }

    public async Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> ReceiveBatchesInTransactionAsync(
        Guid tenantId,
        Guid? branchId,
        Guid warehouseId,
        Product product,
        decimal expectedQuantity,
        decimal unitCost,
        IReadOnlyList<BatchSplitInputDto>? splits,
        string sourceType,
        Guid? sourceId,
        Guid? supplierId,
        string actorName,
        bool canOverridePastExpiry,
        CancellationToken ct = default)
    {
        if (!product.HasExpiryDate || expectedQuantity <= 0m)
        {
            return Array.Empty<(InventoryBatch, decimal)>();
        }

        if (splits == null || splits.Count == 0)
        {
            throw new BatchOperationException(
                StatusCodes.Status400BadRequest,
                "ERR_BATCH_EXPIRY_REQUIRED",
                "INVENTORY",
                new Dictionary<string, object> { ["productId"] = product.Id, ["sku"] = product.Sku });
        }

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var (warningDays, criticalDays) = ResolveThresholds(product, features);

        decimal totalSplitQty = 0m;
        foreach (var split in splits)
        {
            if (split.Quantity <= 0m)
            {
                throw new BatchOperationException(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY", "INVENTORY");
            }
            if (!split.ExpiryDate.HasValue)
            {
                throw new BatchOperationException(
                    StatusCodes.Status400BadRequest,
                    "ERR_BATCH_EXPIRY_REQUIRED",
                    "INVENTORY",
                    new Dictionary<string, object> { ["productId"] = product.Id, ["sku"] = product.Sku });
            }
            if (split.ProductionDate.HasValue && split.ProductionDate.Value > split.ExpiryDate.Value)
            {
                throw new BatchOperationException(
                    StatusCodes.Status400BadRequest,
                    "ERR_INVALID_PRODUCTION_DATE",
                    "INVENTORY");
            }
            totalSplitQty += split.Quantity;
        }

        if (Math.Abs(totalSplitQty - expectedQuantity) > 0.0001m)
        {
            throw new BatchOperationException(
                StatusCodes.Status400BadRequest,
                "ERR_BATCH_SPLIT_QUANTITY_MISMATCH",
                "INVENTORY",
                new Dictionary<string, object>
                {
                    ["expectedQuantity"] = expectedQuantity,
                    ["splitQuantity"] = totalSplitQty
                });
        }

        var now = DateTime.UtcNow;
        var results = new List<(InventoryBatch Batch, decimal Quantity)>(splits.Count);

        foreach (var split in splits)
        {
            var expiryDate = split.ExpiryDate!.Value;
            bool isPastOrTodayExpired = expiryDate <= today;
            bool isQuarantinedOverride = false;

            if (isPastOrTodayExpired)
            {
                if (!split.AllowExpiredQuarantineOverride)
                {
                    throw new BatchOperationException(
                        StatusCodes.Status422UnprocessableEntity,
                        "ERR_PAST_EXPIRY_DATE",
                        "INVENTORY",
                        new Dictionary<string, object>
                        {
                            ["productId"] = product.Id,
                            ["sku"] = product.Sku,
                            ["expiryDate"] = expiryDate.ToString("yyyy-MM-dd")
                        });
                }

                if (!canOverridePastExpiry)
                {
                    throw new BatchOperationException(
                        StatusCodes.Status403Forbidden,
                        "ERR_EXPIRED_RECEIPT_OVERRIDE_FORBIDDEN",
                        "INVENTORY");
                }
                isQuarantinedOverride = true;
            }

            var batchNumber = string.IsNullOrWhiteSpace(split.BatchNumber)
                ? await GenerateBatchNumberAsync(tenantId, today, ct)
                : split.BatchNumber.Trim().ToUpperInvariant();

            var existingBatch = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId}
                      AND warehouse_id = {warehouseId}
                      AND product_id = {product.Id}
                      AND batch_number = {batchNumber}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (existingBatch != null)
            {
                if (existingBatch.ExpiryDate != expiryDate)
                {
                    throw new BatchOperationException(
                        StatusCodes.Status409Conflict,
                        "ERR_BATCH_NUMBER_EXPIRY_CONFLICT",
                        "INVENTORY",
                        new Dictionary<string, object>
                        {
                            ["batchNumber"] = batchNumber,
                            ["existingExpiryDate"] = existingBatch.ExpiryDate.ToString("yyyy-MM-dd"),
                            ["requestedExpiryDate"] = expiryDate.ToString("yyyy-MM-dd")
                        });
                }

                var combinedQty = existingBatch.RemainingQuantity + split.Quantity;
                var newWeightedCost = combinedQty > 0m
                    ? Math.Round(((existingBatch.RemainingQuantity * existingBatch.UnitCost) + (split.Quantity * unitCost)) / combinedQty, 4, MidpointRounding.AwayFromZero)
                    : unitCost;

                existingBatch.InitialQuantity += split.Quantity;
                existingBatch.RemainingQuantity = combinedQty;
                existingBatch.UnitCost = newWeightedCost;
                existingBatch.ProductionDate ??= split.ProductionDate;
                if (isQuarantinedOverride)
                {
                    existingBatch.Status = InventoryBatchStatuses.Quarantined;
                }
                var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                    existingBatch.ExpiryDate,
                    existingBatch.RemainingQuantity,
                    existingBatch.Status,
                    today,
                    warningDays,
                    criticalDays);
                existingBatch.Status = nextStatus;
                existingBatch.AlertLevel = nextAlert;
                existingBatch.UpdatedAt = now;
                results.Add((existingBatch, split.Quantity));
            }
            else
            {
                var initialStatus = isQuarantinedOverride
                    ? InventoryBatchStatuses.Quarantined
                    : InventoryBatchStatuses.Active;
                var (status, alertLevel) = EvaluateStatusAndAlert(
                    expiryDate,
                    split.Quantity,
                    initialStatus,
                    today,
                    warningDays,
                    criticalDays);

                var batch = new InventoryBatch
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = branchId,
                    WarehouseId = warehouseId,
                    ProductId = product.Id,
                    BatchNumber = batchNumber,
                    Barcode = string.IsNullOrWhiteSpace(split.Barcode) ? null : split.Barcode.Trim(),
                    ProductionDate = split.ProductionDate,
                    ExpiryDate = expiryDate,
                    InitialQuantity = split.Quantity,
                    RemainingQuantity = split.Quantity,
                    ReservedQuantity = 0m,
                    UnitCost = Math.Round(unitCost, 4, MidpointRounding.AwayFromZero),
                    Status = status,
                    AlertLevel = alertLevel,
                    SourceType = sourceType,
                    SourceId = sourceId,
                    SupplierId = supplierId,
                    Notes = string.IsNullOrWhiteSpace(split.Notes) ? null : split.Notes.Trim(),
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.InventoryBatches.Add(batch);
                results.Add((batch, split.Quantity));

                if (isQuarantinedOverride)
                {
                    _auditLogService.QueueLog(
                        action: "EXPIRED_BATCH_QUARANTINED_ON_RECEIPT",
                        entityName: "inventory_batches",
                        entityId: batch.Id.ToString(),
                        oldValues: null,
                        newValues: new
                        {
                            batchNumber = batch.BatchNumber,
                            productId = product.Id,
                            sku = product.Sku,
                            expiryDate = batch.ExpiryDate.ToString("yyyy-MM-dd"),
                            quantity = split.Quantity,
                            sourceType,
                            sourceId
                        },
                        tenantIdOverride: tenantId,
                        userIdOverride: actorName,
                        usernameOverride: actorName);
                }
            }
        }

        await InvalidateSummaryCacheAsync(tenantId);
        return results;
    }

    public async Task<BatchAllocationPlanResult> AllocateBatchesInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Product product,
        decimal requiredQuantity,
        string documentType,
        Guid documentId,
        Guid? documentLineId,
        Guid? requestedBatchId,
        string? requestedBatchCode,
        bool reserveOnly,
        bool requestExpiredOverride,
        bool userHasExpiredOverridePermission,
        string actorName,
        CancellationToken ct = default)
    {
        if (!product.HasExpiryDate || requiredQuantity <= 0m)
        {
            return new BatchAllocationPlanResult(
                Array.Empty<AllocatedBatchDetail>(),
                product.CostPrice,
                null,
                null,
                false,
                null,
                false);
        }

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var (warningDays, criticalDays) = ResolveThresholds(product, features);

        var lockedBatches = await _context.InventoryBatches
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batches
                WHERE tenant_id = {tenantId}
                  AND warehouse_id = {warehouseId}
                  AND product_id = {product.Id}
                  AND remaining_quantity > 0
                ORDER BY expiry_date ASC, created_at ASC, id ASC
                FOR UPDATE")
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        var selectedPlans = new List<(InventoryBatch Batch, decimal Qty, int DaysRemaining, string AlertLevel)>();
        bool expiredOverrideUsed = false;

        if (requestedBatchId.HasValue || !string.IsNullOrWhiteSpace(requestedBatchCode))
        {
            var codeNorm = requestedBatchCode?.Trim();
            var target = lockedBatches.FirstOrDefault(b =>
                (requestedBatchId.HasValue && b.Id == requestedBatchId.Value) ||
                (!string.IsNullOrWhiteSpace(codeNorm) &&
                 (string.Equals(b.BatchNumber, codeNorm, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(b.Barcode, codeNorm, StringComparison.OrdinalIgnoreCase))));

            if (target == null)
            {
                throw new BatchOperationException(
                    StatusCodes.Status404NotFound,
                    "ERR_BATCH_NOT_FOUND",
                    "INVENTORY",
                    new Dictionary<string, object> { ["productId"] = product.Id });
            }

            if (string.Equals(target.Status, InventoryBatchStatuses.Quarantined, StringComparison.OrdinalIgnoreCase))
            {
                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_BATCH_QUARANTINED",
                    "INVENTORY",
                    new Dictionary<string, object> { ["batchNumber"] = target.BatchNumber });
            }

            if (string.Equals(target.Status, InventoryBatchStatuses.WrittenOff, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(target.Status, InventoryBatchStatuses.Depleted, StringComparison.OrdinalIgnoreCase))
            {
                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_INSUFFICIENT_BATCH_STOCK",
                    "INVENTORY",
                    new Dictionary<string, object>
                    {
                        ["batchNumber"] = target.BatchNumber,
                        ["available"] = 0m,
                        ["requested"] = requiredQuantity
                    });
            }

            var daysRemaining = target.ExpiryDate.DayNumber - today.DayNumber;
            if (daysRemaining <= 0 || string.Equals(target.Status, InventoryBatchStatuses.Expired, StringComparison.OrdinalIgnoreCase))
            {
                bool allowed = features.AllowExpiredSaleOverride && userHasExpiredOverridePermission && requestExpiredOverride;
                if (!allowed)
                {
                    throw new BatchOperationException(
                        StatusCodes.Status422UnprocessableEntity,
                        "ERR_BATCH_EXPIRED",
                        "POS",
                        new Dictionary<string, object>
                        {
                            ["batchId"] = target.Id,
                            ["batchNumber"] = target.BatchNumber,
                            ["expiryDate"] = target.ExpiryDate.ToString("yyyy-MM-dd"),
                            ["productName"] = product.Name
                        });
                }
                expiredOverrideUsed = true;
            }

            var available = target.RemainingQuantity - target.ReservedQuantity;
            if (available < requiredQuantity)
            {
                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_INSUFFICIENT_BATCH_STOCK",
                    "INVENTORY",
                    new Dictionary<string, object>
                    {
                        ["batchNumber"] = target.BatchNumber,
                        ["available"] = available,
                        ["requested"] = requiredQuantity
                    });
            }

            var (_, alertLevel) = EvaluateStatusAndAlert(target.ExpiryDate, target.RemainingQuantity, target.Status, today, warningDays, criticalDays);
            selectedPlans.Add((target, requiredQuantity, daysRemaining, alertLevel));
        }
        else
        {
            // Strict FEFO: Active or NearExpiry batches with ExpiryDate > today, ordered ExpiryDate ASC
            var sellableBatches = new List<(InventoryBatch Batch, decimal Available, int DaysRemaining, string AlertLevel)>();
            decimal expiredAvailable = 0m;

            foreach (var b in lockedBatches)
            {
                var avail = b.RemainingQuantity - b.ReservedQuantity;
                if (avail <= 0m) continue;

                var daysRem = b.ExpiryDate.DayNumber - today.DayNumber;
                if (string.Equals(b.Status, InventoryBatchStatuses.Quarantined, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(b.Status, InventoryBatchStatuses.WrittenOff, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (daysRem <= 0 || string.Equals(b.Status, InventoryBatchStatuses.Expired, StringComparison.OrdinalIgnoreCase))
                {
                    expiredAvailable += avail;
                    continue;
                }

                var (_, alertLevel) = EvaluateStatusAndAlert(b.ExpiryDate, b.RemainingQuantity, b.Status, today, warningDays, criticalDays);
                sellableBatches.Add((b, avail, daysRem, alertLevel));
            }

            var totalSellable = sellableBatches.Sum(x => x.Available);
            if (totalSellable < requiredQuantity)
            {
                if (totalSellable == 0m && expiredAvailable > 0m)
                {
                    var expiredSample = lockedBatches.First(b => (b.RemainingQuantity - b.ReservedQuantity) > 0m && b.ExpiryDate <= today);
                    throw new BatchOperationException(
                        StatusCodes.Status422UnprocessableEntity,
                        "ERR_BATCH_EXPIRED",
                        "POS",
                        new Dictionary<string, object>
                        {
                            ["batchId"] = expiredSample.Id,
                            ["batchNumber"] = expiredSample.BatchNumber,
                            ["expiryDate"] = expiredSample.ExpiryDate.ToString("yyyy-MM-dd"),
                            ["productName"] = product.Name
                        });
                }

                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_INSUFFICIENT_BATCH_STOCK",
                    "INVENTORY",
                    new Dictionary<string, object>
                    {
                        ["productId"] = product.Id,
                        ["sku"] = product.Sku,
                        ["available"] = totalSellable,
                        ["requested"] = requiredQuantity
                    });
            }

            decimal remainingNeed = requiredQuantity;
            foreach (var item in sellableBatches)
            {
                if (remainingNeed <= 0m) break;
                var take = Math.Min(remainingNeed, item.Available);
                selectedPlans.Add((item.Batch, take, item.DaysRemaining, item.AlertLevel));
                remainingNeed -= take;
            }
        }

        var allocations = new List<AllocatedBatchDetail>(selectedPlans.Count);
        decimal totalCost = 0m;
        decimal totalClearanceWeighted = 0m;
        decimal qtyWithClearance = 0m;
        string? bundleTag = null;
        int? minDays = null;
        bool hasCriticalWarning = false;
        int posCriticalThreshold = Math.Max(0, features.PosCriticalExpiryWarningDays);

        foreach (var (batch, takeQty, daysRem, alertLevel) in selectedPlans)
        {
            if (reserveOnly)
            {
                batch.ReservedQuantity += takeQty;
            }
            else
            {
                batch.RemainingQuantity -= takeQty;
            }

            var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                batch.ExpiryDate,
                batch.RemainingQuantity,
                batch.Status,
                today,
                warningDays,
                criticalDays);
            batch.Status = nextStatus;
            batch.AlertLevel = nextAlert;
            batch.UpdatedAt = now;

            var allocation = new InventoryBatchAllocation
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BatchId = batch.Id,
                ProductId = product.Id,
                WarehouseId = warehouseId,
                DocumentType = documentType,
                DocumentId = documentId,
                DocumentLineId = documentLineId,
                Quantity = takeQty,
                ReservedQuantity = reserveOnly ? takeQty : 0m,
                ReturnedQuantity = 0m,
                UnitCost = batch.UnitCost,
                Status = reserveOnly ? BatchAllocationStatuses.Reserved : BatchAllocationStatuses.Allocated,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.InventoryBatchAllocations.Add(allocation);

            totalCost += takeQty * batch.UnitCost;
            if (batch.ClearanceDiscountPercent.HasValue && batch.ClearanceDiscountPercent.Value > 0m)
            {
                totalClearanceWeighted += takeQty * batch.ClearanceDiscountPercent.Value;
                qtyWithClearance += takeQty;
                bundleTag ??= batch.ClearanceBundleTag;
            }

            if (!minDays.HasValue || daysRem < minDays.Value)
            {
                minDays = daysRem;
            }

            if (daysRem <= posCriticalThreshold ||
                string.Equals(alertLevel, ExpiryAlertLevels.Critical, StringComparison.OrdinalIgnoreCase))
            {
                hasCriticalWarning = true;
            }

            if (expiredOverrideUsed)
            {
                _auditLogService.QueueLog(
                    action: "EXPIRED_BATCH_SALE_OVERRIDE",
                    entityName: "inventory_batches",
                    entityId: batch.Id.ToString(),
                    oldValues: new { status = batch.Status, expiryDate = batch.ExpiryDate.ToString("yyyy-MM-dd") },
                    newValues: new
                    {
                        batchNumber = batch.BatchNumber,
                        productId = product.Id,
                        sku = product.Sku,
                        quantity = takeQty,
                        documentType,
                        documentId
                    },
                    tenantIdOverride: tenantId,
                    userIdOverride: actorName,
                    usernameOverride: actorName);
            }

            allocations.Add(new AllocatedBatchDetail(
                batch.Id,
                batch.BatchNumber,
                batch.ExpiryDate,
                takeQty,
                batch.UnitCost,
                batch.ClearanceDiscountPercent,
                batch.ClearanceBundleTag,
                nextAlert,
                daysRem));
        }

        var weightedCost = requiredQuantity > 0m
            ? Math.Round(totalCost / requiredQuantity, 4, MidpointRounding.AwayFromZero)
            : product.CostPrice;

        decimal? effectiveClearancePct = qtyWithClearance > 0m
            ? Math.Round(totalClearanceWeighted / requiredQuantity, 2, MidpointRounding.AwayFromZero)
            : null;

        await InvalidateSummaryCacheAsync(tenantId);

        return new BatchAllocationPlanResult(
            allocations,
            weightedCost,
            effectiveClearancePct,
            bundleTag,
            hasCriticalWarning,
            minDays,
            expiredOverrideUsed);
    }

    public async Task<IReadOnlyList<(Guid BatchId, Guid ProductId, decimal Quantity, decimal UnitCost)>> FulfillReservedAllocationsInTransactionAsync(
        Guid tenantId,
        string documentType,
        Guid documentId,
        CancellationToken ct = default)
    {
        var allocations = await _context.InventoryBatchAllocations
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batch_allocations
                WHERE tenant_id = {tenantId}
                  AND document_type = {documentType}
                  AND document_id = {documentId}
                  AND status = {BatchAllocationStatuses.Reserved}
                FOR UPDATE")
            .OrderBy(a => a.BatchId)
            .ToListAsync(ct);

        if (allocations.Count == 0)
        {
            return Array.Empty<(Guid, Guid, decimal, decimal)>();
        }

        var batchIds = allocations.Select(a => a.BatchId).Distinct().OrderBy(id => id).ToList();
        var batches = await _context.InventoryBatches
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batches
                WHERE tenant_id = {tenantId}
                  AND id = ANY({batchIds.ToArray()})
                FOR UPDATE")
            .Include(b => b.Product)
            .ToDictionaryAsync(b => b.Id, ct);

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var now = DateTime.UtcNow;
        var fulfilled = new List<(Guid, Guid, decimal, decimal)>(allocations.Count);

        foreach (var alloc in allocations)
        {
            if (!batches.TryGetValue(alloc.BatchId, out var batch)) continue;
            var releaseQty = Math.Min(alloc.ReservedQuantity, batch.ReservedQuantity);
            batch.ReservedQuantity -= releaseQty;
            batch.RemainingQuantity = Math.Max(0m, batch.RemainingQuantity - alloc.Quantity);

            var (warningDays, criticalDays) = ResolveThresholds(batch.Product, features);
            var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                batch.ExpiryDate,
                batch.RemainingQuantity,
                batch.Status,
                today,
                warningDays,
                criticalDays);
            batch.Status = nextStatus;
            batch.AlertLevel = nextAlert;
            batch.UpdatedAt = now;

            alloc.ReservedQuantity = 0m;
            alloc.Status = BatchAllocationStatuses.Allocated;
            alloc.UpdatedAt = now;

            fulfilled.Add((batch.Id, alloc.ProductId, alloc.Quantity, batch.UnitCost));
        }

        await InvalidateSummaryCacheAsync(tenantId);
        return fulfilled;
    }

    public async Task ReleaseReservedAllocationsInTransactionAsync(
        Guid tenantId,
        string documentType,
        Guid documentId,
        CancellationToken ct = default)
    {
        var allocations = await _context.InventoryBatchAllocations
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batch_allocations
                WHERE tenant_id = {tenantId}
                  AND document_type = {documentType}
                  AND document_id = {documentId}
                  AND status = {BatchAllocationStatuses.Reserved}
                FOR UPDATE")
            .OrderBy(a => a.BatchId)
            .ToListAsync(ct);

        if (allocations.Count == 0) return;

        var batchIds = allocations.Select(a => a.BatchId).Distinct().OrderBy(id => id).ToList();
        var batches = await _context.InventoryBatches
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batches
                WHERE tenant_id = {tenantId}
                  AND id = ANY({batchIds.ToArray()})
                FOR UPDATE")
            .ToDictionaryAsync(b => b.Id, ct);

        var now = DateTime.UtcNow;
        foreach (var alloc in allocations)
        {
            if (batches.TryGetValue(alloc.BatchId, out var batch))
            {
                batch.ReservedQuantity = Math.Max(0m, batch.ReservedQuantity - alloc.ReservedQuantity);
                batch.UpdatedAt = now;
            }
            alloc.ReservedQuantity = 0m;
            alloc.Status = BatchAllocationStatuses.Released;
            alloc.UpdatedAt = now;
        }

        await InvalidateSummaryCacheAsync(tenantId);
    }

    public async Task<(Guid? RestoredBatchId, int SellableRestoredQty, int ExpiredQuarantinedQty)> HandleSalesReturnBatchInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Guid invoiceId,
        Product product,
        int sellableQty,
        int damagedQty,
        Guid? explicitBatchId,
        Guid? rmaReturnId,
        string rmaNumber,
        string reason,
        string actorName,
        CancellationToken ct = default)
    {
        if (!product.HasExpiryDate)
        {
            return (null, sellableQty, 0);
        }

        Guid? targetBatchId = explicitBatchId;
        if (!targetBatchId.HasValue)
        {
            targetBatchId = await _context.InventoryBatchAllocations
                .Where(a => a.TenantId == tenantId
                            && a.DocumentId == invoiceId
                            && a.ProductId == product.Id
                            && (a.Status == BatchAllocationStatuses.Allocated || a.Status == BatchAllocationStatuses.Reserved))
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => (Guid?)a.BatchId)
                .FirstOrDefaultAsync(ct);
        }

        if (!targetBatchId.HasValue)
        {
            return (null, sellableQty, 0);
        }

        var batch = await _context.InventoryBatches
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batches
                WHERE tenant_id = {tenantId} AND id = {targetBatchId.Value}
                FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (batch == null)
        {
            return (null, sellableQty, 0);
        }

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var (warningDays, criticalDays) = ResolveThresholds(product, features);
        var now = DateTime.UtcNow;

        bool isExpired = batch.ExpiryDate <= today
            || string.Equals(batch.Status, InventoryBatchStatuses.Expired, StringComparison.OrdinalIgnoreCase);

        int sellableRestored = 0;
        int expiredQuarantined = 0;

        if (sellableQty > 0)
        {
            if (isExpired || string.Equals(batch.Status, InventoryBatchStatuses.Quarantined, StringComparison.OrdinalIgnoreCase))
            {
                // Cannot return expired units back into sellable stock; route to non-sellable Defective/Expired quarantine
                expiredQuarantined = sellableQty;
                _context.DefectiveItems.Add(new DefectiveItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    WarehouseId = warehouseId,
                    RmaReturnId = rmaReturnId,
                    BatchId = batch.Id,
                    Sku = product.Sku,
                    ProductName = product.Name,
                    SourceType = DefectiveItemSourceTypes.ReturnWarranty,
                    Quantity = sellableQty,
                    Reason = $"EXPIRED_ON_RETURN ({batch.BatchNumber} / EXP {batch.ExpiryDate:yyyy-MM-dd}): {reason}",
                    Status = DefectiveItemStatuses.Defective,
                    Notes = rmaNumber,
                    CreatedBy = actorName,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                batch.RemainingQuantity += sellableQty;
                var prevStatus = batch.Status == InventoryBatchStatuses.Depleted ? InventoryBatchStatuses.Active : batch.Status;
                var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                    batch.ExpiryDate,
                    batch.RemainingQuantity,
                    prevStatus,
                    today,
                    warningDays,
                    criticalDays);
                batch.Status = nextStatus;
                batch.AlertLevel = nextAlert;
                batch.UpdatedAt = now;
                sellableRestored = sellableQty;
            }
        }

        if (damagedQty > 0)
        {
            var allocs = await _context.InventoryBatchAllocations
                .Where(a => a.TenantId == tenantId && a.DocumentId == invoiceId && a.BatchId == batch.Id)
                .FirstOrDefaultAsync(ct);
            if (allocs != null)
            {
                allocs.ReturnedQuantity += sellableQty + damagedQty;
                allocs.UpdatedAt = now;
            }
        }
        else if (sellableQty > 0)
        {
            var allocs = await _context.InventoryBatchAllocations
                .Where(a => a.TenantId == tenantId && a.DocumentId == invoiceId && a.BatchId == batch.Id)
                .FirstOrDefaultAsync(ct);
            if (allocs != null)
            {
                allocs.ReturnedQuantity += sellableQty;
                allocs.UpdatedAt = now;
            }
        }

        await InvalidateSummaryCacheAsync(tenantId);
        return (batch.Id, sellableRestored, expiredQuarantined);
    }

    public async Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> DeductBatchesForAdjustmentInTransactionAsync(
        Guid tenantId,
        Guid warehouseId,
        Product product,
        decimal quantity,
        Guid? explicitBatchId,
        CancellationToken ct = default)
    {
        if (!product.HasExpiryDate || quantity <= 0m)
        {
            return Array.Empty<(InventoryBatch, decimal)>();
        }

        var lockedBatches = await _context.InventoryBatches
            .FromSqlInterpolated($@"
                SELECT * FROM inventory_batches
                WHERE tenant_id = {tenantId}
                  AND warehouse_id = {warehouseId}
                  AND product_id = {product.Id}
                  AND remaining_quantity > 0
                ORDER BY expiry_date ASC, created_at ASC, id ASC
                FOR UPDATE")
            .ToListAsync(ct);

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var (warnDays, critDays) = ResolveThresholds(product, features);
        var now = DateTime.UtcNow;

        var candidates = explicitBatchId.HasValue
            ? lockedBatches.Where(b => b.Id == explicitBatchId.Value).ToList()
            : lockedBatches.Where(b => (b.RemainingQuantity - b.ReservedQuantity) > 0m).ToList();

        var totalAvail = candidates.Sum(b => b.RemainingQuantity - b.ReservedQuantity);
        if (totalAvail < quantity)
        {
            throw new BatchOperationException(
                StatusCodes.Status422UnprocessableEntity,
                "ERR_INSUFFICIENT_BATCH_STOCK",
                "INVENTORY",
                new Dictionary<string, object> { ["available"] = totalAvail, ["requested"] = quantity });
        }

        var deducted = new List<(InventoryBatch, decimal)>();
        decimal need = quantity;
        foreach (var b in candidates)
        {
            if (need <= 0m) break;
            var avail = b.RemainingQuantity - b.ReservedQuantity;
            if (avail <= 0m) continue;
            var take = Math.Min(need, avail);
            b.RemainingQuantity -= take;
            var (nextStatus, nextAlert) = EvaluateStatusAndAlert(b.ExpiryDate, b.RemainingQuantity, b.Status, today, warnDays, critDays);
            b.Status = nextStatus;
            b.AlertLevel = nextAlert;
            b.UpdatedAt = now;
            deducted.Add((b, take));
            need -= take;
        }

        await InvalidateSummaryCacheAsync(tenantId);
        return deducted;
    }

    public async Task<IReadOnlyList<(InventoryBatch Batch, decimal Quantity)>> TransferBatchesIntoDestinationInTransactionAsync(
        Guid tenantId,
        Guid? destinationBranchId,
        Guid destinationWarehouseId,
        Guid sourceTransferId,
        IReadOnlyList<(InventoryBatch SourceBatch, Product Product, decimal Quantity)> transferItems,
        CancellationToken ct = default)
    {
        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var now = DateTime.UtcNow;
        var results = new List<(InventoryBatch, decimal)>(transferItems.Count);

        foreach (var (src, product, qty) in transferItems)
        {
            if (!product.HasExpiryDate || qty <= 0m) continue;

            var (warnDays, critDays) = ResolveThresholds(product, features);
            var existingDest = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId}
                      AND warehouse_id = {destinationWarehouseId}
                      AND product_id = {product.Id}
                      AND batch_number = {src.BatchNumber}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (existingDest != null && existingDest.ExpiryDate == src.ExpiryDate)
            {
                var combined = existingDest.RemainingQuantity + qty;
                existingDest.UnitCost = combined > 0m
                    ? Math.Round(((existingDest.RemainingQuantity * existingDest.UnitCost) + (qty * src.UnitCost)) / combined, 4, MidpointRounding.AwayFromZero)
                    : src.UnitCost;
                existingDest.InitialQuantity += qty;
                existingDest.RemainingQuantity = combined;
                var (nextStatus, nextAlert) = EvaluateStatusAndAlert(existingDest.ExpiryDate, existingDest.RemainingQuantity, existingDest.Status, today, warnDays, critDays);
                existingDest.Status = nextStatus;
                existingDest.AlertLevel = nextAlert;
                existingDest.UpdatedAt = now;
                results.Add((existingDest, qty));
            }
            else
            {
                var lotNumber = existingDest == null ? src.BatchNumber : await GenerateBatchNumberAsync(tenantId, today, ct);
                var (status, alert) = EvaluateStatusAndAlert(src.ExpiryDate, qty, InventoryBatchStatuses.Active, today, warnDays, critDays);
                var destBatch = new InventoryBatch
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    BranchId = destinationBranchId,
                    WarehouseId = destinationWarehouseId,
                    ProductId = product.Id,
                    BatchNumber = lotNumber,
                    Barcode = src.Barcode,
                    ProductionDate = src.ProductionDate,
                    ExpiryDate = src.ExpiryDate,
                    InitialQuantity = qty,
                    RemainingQuantity = qty,
                    ReservedQuantity = 0m,
                    UnitCost = src.UnitCost,
                    Status = status,
                    AlertLevel = alert,
                    SourceType = "STOCK_TRANSFER",
                    SourceId = sourceTransferId,
                    SupplierId = src.SupplierId,
                    Notes = src.Notes,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _context.InventoryBatches.Add(destBatch);
                results.Add((destBatch, qty));
            }
        }

        await InvalidateSummaryCacheAsync(tenantId);
        return results;
    }

    public async Task<IReadOnlyList<InventoryBatchDto>> GetBatchesAsync(
        Guid tenantId,
        Guid? warehouseId = null,
        Guid? productId = null,
        string? alertLevel = null,
        string? status = null,
        string? search = null,
        bool includeDepleted = false,
        int limit = 250,
        CancellationToken ct = default)
    {
        var cappedLimit = Math.Clamp(limit, 1, 500);
        var today = GetTenantToday();

        var query = _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.Product)
            .Include(b => b.Supplier)
            .Where(b => b.TenantId == tenantId);

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(b => b.WarehouseId == warehouseId.Value);
        }

        if (productId.HasValue && productId.Value != Guid.Empty)
        {
            query = query.Where(b => b.ProductId == productId.Value);
        }

        if (!includeDepleted)
        {
            query = query.Where(b => b.RemainingQuantity > 0m && b.Status != InventoryBatchStatuses.WrittenOff);
        }

        if (!string.IsNullOrWhiteSpace(alertLevel) && !string.Equals(alertLevel.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normAlert = alertLevel.Trim();
            query = query.Where(b => b.AlertLevel.ToLower() == normAlert.ToLower());
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normStatus = status.Trim();
            query = query.Where(b => b.Status.ToLower() == normStatus.ToLower());
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(b =>
                b.BatchNumber.ToLower().Contains(term) ||
                (b.Barcode != null && b.Barcode.ToLower().Contains(term)) ||
                (b.Product != null && (b.Product.Name.ToLower().Contains(term) || b.Product.Sku.ToLower().Contains(term) || (b.Product.Barcode != null && b.Product.Barcode.ToLower().Contains(term)))));
        }

        var rows = await query
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.CreatedAt)
            .Take(cappedLimit)
            .ToListAsync(ct);

        return rows.Select(b => MapToDto(b, today)).ToList();
    }

    public async Task<IReadOnlyList<InventoryBatchDto>> GetProductBatchesForPosAsync(
        Guid tenantId,
        Guid warehouseId,
        Guid productId,
        CancellationToken ct = default)
    {
        var today = GetTenantToday();
        var rows = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.Product)
            .Include(b => b.Supplier)
            .Where(b => b.TenantId == tenantId
                        && b.WarehouseId == warehouseId
                        && b.ProductId == productId
                        && b.RemainingQuantity > 0m
                        && b.Status != InventoryBatchStatuses.WrittenOff
                        && b.Status != InventoryBatchStatuses.Depleted)
            .OrderBy(b => b.ExpiryDate)
            .ThenBy(b => b.CreatedAt)
            .ToListAsync(ct);

        return rows.Select(b => MapToDto(b, today)).ToList();
    }

    public async Task<InventoryBatchDto?> LookupBatchByCodeAsync(
        Guid tenantId,
        Guid warehouseId,
        string code,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var norm = code.Trim().ToLowerInvariant();
        var today = GetTenantToday();

        var batch = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.Product)
            .Include(b => b.Supplier)
            .Where(b => b.TenantId == tenantId
                        && b.WarehouseId == warehouseId
                        && (b.BatchNumber.ToLower() == norm || (b.Barcode != null && b.Barcode.ToLower() == norm)))
            .OrderBy(b => b.ExpiryDate)
            .FirstOrDefaultAsync(ct);

        return batch == null ? null : MapToDto(batch, today);
    }

    public async Task<ExpiryRadarSummaryDto> GetRadarSummaryAsync(
        Guid tenantId,
        Guid? warehouseId = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var cacheKey = RadarCacheKey(tenantId, warehouseId);
        if (!forceRefresh && _redisDb != null)
        {
            try
            {
                var cached = await _redisDb.StringGetAsync(cacheKey);
                if (cached.HasValue)
                {
                    var parsed = JsonSerializer.Deserialize<ExpiryRadarSummaryDto>(cached!);
                    if (parsed != null) return parsed;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read expiry radar summary from Redis for tenant {TenantId}", tenantId);
            }
        }

        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var query = _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Product)
            .Where(b => b.TenantId == tenantId && b.RemainingQuantity > 0m && b.Status != InventoryBatchStatuses.WrittenOff);

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(b => b.WarehouseId == warehouseId.Value);
        }

        var batches = await query.ToListAsync(ct);

        int warningCount = 0;
        int criticalCount = 0;
        int expiredCount = 0;
        int quarantinedCount = 0;
        decimal warningValue = 0m;
        decimal criticalValue = 0m;
        decimal expiredLossValue = 0m;

        foreach (var b in batches)
        {
            var (warnDays, critDays) = ResolveThresholds(b.Product, features);
            var (status, alert) = EvaluateStatusAndAlert(b.ExpiryDate, b.RemainingQuantity, b.Status, today, warnDays, critDays);
            var val = Math.Round(b.RemainingQuantity * b.UnitCost, 4, MidpointRounding.AwayFromZero);

            if (status == InventoryBatchStatuses.Quarantined)
            {
                quarantinedCount++;
            }

            if (alert == ExpiryAlertLevels.Expired)
            {
                expiredCount++;
                expiredLossValue += val;
            }
            else if (alert == ExpiryAlertLevels.Critical)
            {
                criticalCount++;
                criticalValue += val;
                warningCount++;
                warningValue += val;
            }
            else if (alert == ExpiryAlertLevels.Warning)
            {
                warningCount++;
                warningValue += val;
            }
        }

        var summary = new ExpiryRadarSummaryDto(
            ExpiringWarningCount: warningCount,
            CriticalCount: criticalCount,
            ExpiredCount: expiredCount,
            QuarantinedCount: quarantinedCount,
            WarningValueAtRisk: Math.Round(warningValue, 2, MidpointRounding.AwayFromZero),
            CriticalValueAtRisk: Math.Round(criticalValue, 2, MidpointRounding.AwayFromZero),
            ExpiredLossValue: Math.Round(expiredLossValue, 2, MidpointRounding.AwayFromZero),
            TotalValueAtRisk: Math.Round(warningValue + expiredLossValue, 2, MidpointRounding.AwayFromZero),
            GeneratedAtUtc: DateTime.UtcNow);

        if (_redisDb != null)
        {
            try
            {
                await _redisDb.StringSetAsync(cacheKey, JsonSerializer.Serialize(summary), TimeSpan.FromMinutes(5));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to cache expiry radar summary in Redis for tenant {TenantId}", tenantId);
            }
        }

        return summary;
    }

    public async Task<BatchScanResultDto> ScanTenantBatchesAsync(Guid tenantId, CancellationToken ct = default)
    {
        var today = GetTenantToday();
        var features = await GetTenantFeaturesAsync(tenantId, ct);
        var now = DateTime.UtcNow;

        var batches = await _context.InventoryBatches
            .IgnoreQueryFilters()
            .Include(b => b.Product)
            .Where(b => b.TenantId == tenantId
                        && b.RemainingQuantity > 0m
                        && b.Status != InventoryBatchStatuses.WrittenOff
                        && b.Status != InventoryBatchStatuses.Depleted)
            .ToListAsync(ct);

        int newlyNearExpiry = 0;
        int newlyCritical = 0;
        int newlyExpired = 0;

        foreach (var batch in batches)
        {
            var (warnDays, critDays) = ResolveThresholds(batch.Product, features);
            var prevStatus = batch.Status;
            var prevAlert = batch.AlertLevel;
            var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                batch.ExpiryDate,
                batch.RemainingQuantity,
                batch.Status,
                today,
                warnDays,
                critDays);

            if (nextStatus != prevStatus || nextAlert != prevAlert)
            {
                if (nextStatus == InventoryBatchStatuses.NearExpiry && prevStatus == InventoryBatchStatuses.Active)
                {
                    newlyNearExpiry++;
                }
                if (nextAlert == ExpiryAlertLevels.Critical && prevAlert != ExpiryAlertLevels.Critical && prevAlert != ExpiryAlertLevels.Expired)
                {
                    newlyCritical++;
                }
                if (nextAlert == ExpiryAlertLevels.Expired && prevAlert != ExpiryAlertLevels.Expired)
                {
                    newlyExpired++;
                }

                batch.Status = nextStatus;
                batch.AlertLevel = nextAlert;
                batch.UpdatedAt = now;
            }
            batch.LastScannedAt = now;
        }

        if (batches.Count > 0)
        {
            await _context.SaveChangesAsync(ct);
        }

        await InvalidateSummaryCacheAsync(tenantId);
        var summary = await GetRadarSummaryAsync(tenantId, null, forceRefresh: true, ct);

        if (newlyCritical > 0 || newlyExpired > 0)
        {
            await _realtimePublisher.PublishWarehouseAlertAsync(
                tenantId,
                RealtimeEventTypes.ExpiryAlertTriggered,
                warehouseId: null,
                entityId: tenantId.ToString(),
                referenceNumber: $"EXP-SCAN-{today:yyyyMMdd}",
                itemCount: newlyCritical + newlyExpired,
                reason: $"CRITICAL:{newlyCritical}|EXPIRED:{newlyExpired}",
                ct: ct);
        }

        return new BatchScanResultDto(
            ScannedBatches: batches.Count,
            NewlyNearExpiryCount: newlyNearExpiry,
            NewlyCriticalCount: newlyCritical,
            NewlyExpiredCount: newlyExpired,
            Summary: summary);
    }

    public async Task<InventoryBatchDto> DisposeExpiredBatchAsync(
        Guid tenantId,
        Guid batchId,
        DisposeExpiredBatchRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId} AND id = {batchId}
                    FOR UPDATE")
                .Include(b => b.Product)
                .Include(b => b.Warehouse)
                .Include(b => b.Supplier)
                .FirstOrDefaultAsync(ct);

            if (batch == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_BATCH_NOT_FOUND", "INVENTORY");
            }

            if (batch.Status == InventoryBatchStatuses.WrittenOff || batch.RemainingQuantity <= 0m)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status409Conflict, "ERR_BATCH_ALREADY_DEPLETED", "INVENTORY");
            }

            if (batch.ReservedQuantity > 0m)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(
                    StatusCodes.Status409Conflict,
                    "ERR_BATCH_HAS_RESERVED_STOCK",
                    "INVENTORY",
                    new Dictionary<string, object> { ["reservedQuantity"] = batch.ReservedQuantity });
            }

            var disposeQty = batch.RemainingQuantity;
            var wholeDisposeQty = (int)Math.Round(disposeQty, MidpointRounding.AwayFromZero);

            var stock = await _context.WarehouseStocks
                .FromSqlInterpolated($@"
                    SELECT * FROM warehouse_stock
                    WHERE tenant_id = {tenantId} AND warehouse_id = {batch.WarehouseId} AND product_id = {batch.ProductId}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (stock != null)
            {
                if (stock.Quantity - stock.ReservedQuantity < wholeDisposeQty)
                {
                    await tx.RollbackAsync(ct);
                    throw new BatchOperationException(
                        StatusCodes.Status422UnprocessableEntity,
                        "ERR_INSUFFICIENT_STOCK",
                        "INVENTORY",
                        new Dictionary<string, object>
                        {
                            ["available"] = stock.Quantity - stock.ReservedQuantity,
                            ["requested"] = wholeDisposeQty
                        });
                }
                stock.Quantity -= wholeDisposeQty;
                stock.LastCountedAt = DateTime.UtcNow;
            }

            var now = DateTime.UtcNow;
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? "EXPIRY_WRITE_OFF" : request.Reason.Trim();
            if (batch.Product == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_PRODUCT_NOT_FOUND", "INVENTORY");
            }
            // Weighted-average costing: written-off units leave at the product's current average.
            var writeOffUnitCost = batch.Product.CostPrice;
            var totalLossValue = Math.Round(disposeQty * writeOffUnitCost, 4, MidpointRounding.AwayFromZero);

            batch.RemainingQuantity = 0m;
            batch.Status = InventoryBatchStatuses.WrittenOff;
            batch.AlertLevel = ExpiryAlertLevels.Expired;
            batch.Notes = string.IsNullOrWhiteSpace(request.Notes) ? batch.Notes : $"{batch.Notes} | {request.Notes.Trim()}".Trim(' ', '|');
            batch.UpdatedAt = now;

            var movementNumber = $"MOV-EXP-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            var movement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = batch.BranchId ?? batch.Warehouse?.BranchId,
                MovementNumber = movementNumber,
                MovementType = "StockOut",
                FromWarehouseId = batch.WarehouseId,
                ToWarehouseId = null,
                ReferenceType = "EXPIRY_LOSS",
                ReferenceNumber = batch.BatchNumber,
                Notes = $"{reason} | {batch.BatchNumber} (EXP {batch.ExpiryDate:yyyy-MM-dd})",
                CreatedBy = actorName,
                MovementDate = now,
                Items = new List<StockMovementItem>
                {
                    new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = batch.ProductId,
                        BatchId = batch.Id,
                        Quantity = wholeDisposeQty,
                        UnitCost = writeOffUnitCost
                    }
                }
            };
            _context.StockMovements.Add(movement);

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionId = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = batch.ProductId,
                WarehouseId = batch.WarehouseId,
                QuantityChange = -wholeDisposeQty,
                TransactionType = "EXPIRY_LOSS",
                Reason = $"{reason} ({batch.BatchNumber})",
                ReferenceUserId = actorName,
                Notes = request.Notes?.Trim(),
                CreatedAt = now
            });

            _auditLogService.QueueLog(
                action: "DISPOSE_EXPIRED_BATCH",
                entityName: "inventory_batches",
                entityId: batch.Id.ToString(),
                oldValues: new { remainingQuantity = disposeQty, status = InventoryBatchStatuses.Expired },
                newValues: new
                {
                    batchNumber = batch.BatchNumber,
                    productId = batch.ProductId,
                    sku = batch.Product?.Sku,
                    disposedQuantity = disposeQty,
                    unitCost = batch.UnitCost,
                    totalLossValue,
                    movementNumber,
                    reason
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateSummaryCacheAsync(tenantId);
            if (_profitabilityCache != null)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
            }
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, batch.Id.ToString(), ct);

            return MapToDto(batch, GetTenantToday());
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<object> ReturnBatchToSupplierAsync(
        Guid tenantId,
        Guid batchId,
        ReturnBatchToSupplierRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        var refundMethod = string.IsNullOrWhiteSpace(request.RefundMethod)
            ? "SUPPLIER_CREDIT"
            : request.RefundMethod.Trim().ToUpperInvariant();
        if (refundMethod != "SUPPLIER_CREDIT" && refundMethod != "CASH_REFUND" && refundMethod != "BANK_REFUND")
        {
            throw new BatchOperationException(StatusCodes.Status400BadRequest, "ERR_INVALID_REFUND_METHOD", "PURCHASES");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId} AND id = {batchId}
                    FOR UPDATE")
                .Include(b => b.Product)
                .Include(b => b.Warehouse)
                .Include(b => b.Supplier)
                .FirstOrDefaultAsync(ct);

            if (batch == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_BATCH_NOT_FOUND", "INVENTORY");
            }

            var availableBatchQty = batch.RemainingQuantity - batch.ReservedQuantity;
            var requestedQty = request.Quantity ?? availableBatchQty;
            if (requestedQty <= 0m || requestedQty > availableBatchQty)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_INSUFFICIENT_BATCH_STOCK",
                    "INVENTORY",
                    new Dictionary<string, object>
                    {
                        ["available"] = availableBatchQty,
                        ["requested"] = requestedQty
                    });
            }

            var resolvedSupplierId = request.SupplierId ?? batch.SupplierId;
            if (!resolvedSupplierId.HasValue || resolvedSupplierId.Value == Guid.Empty)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status400BadRequest, "ERR_SUPPLIER_NOT_FOUND", "PURCHASES");
            }

            var supplier = await _context.Suppliers
                .FromSqlInterpolated($@"
                    SELECT * FROM suppliers
                    WHERE tenant_id = {tenantId} AND id = {resolvedSupplierId.Value}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (supplier == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_SUPPLIER_NOT_FOUND", "PURCHASES");
            }

            var wholeReturnQty = (int)Math.Round(requestedQty, MidpointRounding.AwayFromZero);
            var stock = await _context.WarehouseStocks
                .FromSqlInterpolated($@"
                    SELECT * FROM warehouse_stock
                    WHERE tenant_id = {tenantId} AND warehouse_id = {batch.WarehouseId} AND product_id = {batch.ProductId}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (stock == null || (stock.Quantity - stock.ReservedQuantity) < wholeReturnQty)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(
                    StatusCodes.Status422UnprocessableEntity,
                    "ERR_INSUFFICIENT_STOCK_FOR_RETURN",
                    "INVENTORY",
                    new Dictionary<string, object>
                    {
                        ["availableStock"] = (stock?.Quantity ?? 0) - (stock?.ReservedQuantity ?? 0),
                        ["requestedReturnQty"] = wholeReturnQty
                    });
            }

            // The lot goes back to the supplier at the cost it was received at, the same amount the
            // supplier is credited below; this moves the product's weighted average.
            try
            {
                await _costService.ApplyOutboundAtCostAsync(tenantId, batch.ProductId, wholeReturnQty, batch.UnitCost, ct);
            }
            catch (InventoryCostException ex)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(ex.StatusCode, ex.ErrorCode, ex.Domain, ex.Metadata);
            }

            stock.Quantity -= wholeReturnQty;
            stock.LastCountedAt = DateTime.UtcNow;

            var now = DateTime.UtcNow;
            var today = GetTenantToday();
            var features = await GetTenantFeaturesAsync(tenantId, ct);
            var (warnDays, critDays) = ResolveThresholds(batch.Product, features);

            batch.RemainingQuantity -= requestedQty;
            var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                batch.ExpiryDate,
                batch.RemainingQuantity,
                batch.Status,
                today,
                warnDays,
                critDays);
            batch.Status = nextStatus;
            batch.AlertLevel = nextAlert;
            batch.UpdatedAt = now;

            var totalAmount = Math.Round(requestedQty * batch.UnitCost, 4, MidpointRounding.AwayFromZero);
            var returnNumber = $"PR-LOT-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

            // Link to PurchaseReturn if source bill exists, otherwise record formal stock movement + supplier ledger/cashbox
            PurchaseBill? linkedBill = null;
            if (batch.SourceId.HasValue)
            {
                if (string.Equals(batch.SourceType, "PURCHASE_BILL", StringComparison.OrdinalIgnoreCase))
                {
                    linkedBill = await _context.PurchaseBills.FirstOrDefaultAsync(pb => pb.Id == batch.SourceId.Value && pb.TenantId == tenantId, ct);
                }
                else if (string.Equals(batch.SourceType, "GOODS_RECEIPT", StringComparison.OrdinalIgnoreCase))
                {
                    var grn = await _context.GoodsReceiptOrders.AsNoTracking().FirstOrDefaultAsync(g => g.Id == batch.SourceId.Value && g.TenantId == tenantId, ct);
                    if (grn?.PurchaseBillId != null)
                    {
                        linkedBill = await _context.PurchaseBills.FirstOrDefaultAsync(pb => pb.Id == grn.PurchaseBillId.Value && pb.TenantId == tenantId, ct);
                    }
                }
            }

            if (linkedBill != null)
            {
                var billItem = await _context.PurchaseBillItems
                    .FirstOrDefaultAsync(pbi => pbi.BillId == linkedBill.Id && pbi.ProductId == batch.ProductId, ct);
                if (billItem != null)
                {
                    var pReturn = new PurchaseReturn
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ReturnNumber = returnNumber,
                        OriginalBillId = linkedBill.Id,
                        OriginalBillNumber = linkedBill.BillNumber,
                        SupplierId = supplier.Id,
                        WarehouseId = batch.WarehouseId,
                        ReturnDate = now,
                        Status = "COMPLETED",
                        Subtotal = totalAmount,
                        TaxAmount = 0m,
                        TotalAmount = totalAmount,
                        Currency = "IQD",
                        ExchangeRate = 1m,
                        RefundMethod = refundMethod,
                        ReturnReason = string.IsNullOrWhiteSpace(request.Reason) ? "BATCH_EXPIRY_SUPPLIER_RETURN" : request.Reason.Trim(),
                        ApprovedBy = actorName,
                        ApprovedAt = now,
                        Notes = request.Notes?.Trim(),
                        CreatedBy = actorName,
                        CreatedAt = now,
                        UpdatedAt = now,
                        Items = new List<PurchaseReturnItem>
                        {
                            new PurchaseReturnItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                PurchaseBillItemId = billItem.Id,
                                ProductId = batch.ProductId,
                                ProductSku = batch.Product?.Sku ?? string.Empty,
                                ProductName = batch.Product?.Name ?? string.Empty,
                                UnitOfMeasure = batch.Product?.UnitOfMeasure ?? "Piece",
                                PurchasedQuantity = batch.InitialQuantity,
                                PreviouslyReturnedQuantity = 0m,
                                ReturnQuantity = requestedQty,
                                UnitCost = batch.UnitCost,
                                LineTotal = totalAmount,
                                Reason = request.Reason?.Trim(),
                                BatchId = batch.Id
                            }
                        }
                    };
                    _context.PurchaseReturns.Add(pReturn);
                }
            }

            if (refundMethod == "CASH_REFUND")
            {
                CashBox? cashBox = request.CashBoxId.HasValue
                    ? await _context.CashBoxes.FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE tenant_id = {tenantId} AND id = {request.CashBoxId.Value} AND is_active = true FOR UPDATE").FirstOrDefaultAsync(ct)
                    : await _context.CashBoxes.FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE tenant_id = {tenantId} AND is_active = true ORDER BY is_default_pos DESC, code ASC LIMIT 1 FOR UPDATE").FirstOrDefaultAsync(ct);

                if (cashBox == null)
                {
                    await tx.RollbackAsync(ct);
                    throw new BatchOperationException(StatusCodes.Status400BadRequest, "ERR_TREASURY_ACCOUNT_NOT_FOUND", "TREASURY");
                }

                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + totalAmount, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = now;

                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = tenantId,
                    BranchId = batch.BranchId,
                    CashBoxId = cashBox.Id,
                    SupplierId = supplier.Id,
                    TransactionType = "RECEIPT",
                    Amount = totalAmount,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = returnNumber,
                    PartyName = supplier.CompanyName,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = $"{returnNumber} | {batch.BatchNumber}",
                    CreatedBy = actorName,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                supplier.CurrentBalance = Math.Round(supplier.CurrentBalance - totalAmount, 4, MidpointRounding.AwayFromZero);
                supplier.UpdatedAt = now;

                _context.SupplierLedgers.Add(new SupplierLedger
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    SupplierId = supplier.Id,
                    TransactionType = "DEBIT_NOTE",
                    ReferenceId = batch.Id,
                    ReferenceNumber = returnNumber,
                    Debit = totalAmount,
                    Credit = 0m,
                    RunningBalance = supplier.CurrentBalance,
                    Notes = $"{returnNumber} | {batch.BatchNumber}",
                    CreatedAt = now
                });
            }

            var movement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = batch.BranchId ?? batch.Warehouse?.BranchId,
                MovementNumber = $"MOV-RET-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                MovementType = "StockOut",
                FromWarehouseId = batch.WarehouseId,
                ToWarehouseId = null,
                ReferenceType = "PURCHASE_RETURN",
                ReferenceNumber = returnNumber,
                Notes = $"{returnNumber} | {batch.BatchNumber} | {supplier.CompanyName}",
                CreatedBy = actorName,
                MovementDate = now,
                Items = new List<StockMovementItem>
                {
                    new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = batch.ProductId,
                        BatchId = batch.Id,
                        Quantity = wholeReturnQty,
                        UnitCost = batch.UnitCost
                    }
                }
            };
            _context.StockMovements.Add(movement);

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionId = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = batch.ProductId,
                WarehouseId = batch.WarehouseId,
                QuantityChange = -wholeReturnQty,
                TransactionType = "PURCHASE_RETURN",
                Reason = $"{returnNumber} ({batch.BatchNumber})",
                ReferenceUserId = actorName,
                Notes = request.Reason?.Trim(),
                CreatedAt = now
            });

            _auditLogService.QueueLog(
                action: "RETURN_BATCH_TO_SUPPLIER",
                entityName: "inventory_batches",
                entityId: batch.Id.ToString(),
                oldValues: new { remainingQuantity = batch.RemainingQuantity + requestedQty },
                newValues: new
                {
                    batchNumber = batch.BatchNumber,
                    supplierId = supplier.Id,
                    supplierName = supplier.CompanyName,
                    returnedQuantity = requestedQty,
                    totalAmount,
                    refundMethod,
                    returnNumber
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateSummaryCacheAsync(tenantId);
            if (_profitabilityCache != null)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
            }
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, batch.Id.ToString(), ct);
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, supplier.Id.ToString(), ct);

            return new
            {
                returnNumber,
                batch = MapToDto(batch, today),
                supplierId = supplier.Id,
                supplierNewBalance = supplier.CurrentBalance,
                totalAmount,
                refundMethod
            };
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<InventoryBatchDto> CreateExpiryClearancePromoAsync(
        Guid tenantId,
        Guid batchId,
        CreateExpiryClearancePromoRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        if (request.ClearanceDiscountPercent <= 0m || request.ClearanceDiscountPercent > 95m)
        {
            throw new BatchOperationException(StatusCodes.Status400BadRequest, "ERR_INVALID_CLEARANCE_DISCOUNT", "INVENTORY");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId} AND id = {batchId}
                    FOR UPDATE")
                .Include(b => b.Product)
                .Include(b => b.Warehouse)
                .Include(b => b.Supplier)
                .FirstOrDefaultAsync(ct);

            if (batch == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_BATCH_NOT_FOUND", "INVENTORY");
            }

            var today = GetTenantToday();
            if (batch.ExpiryDate <= today ||
                string.Equals(batch.Status, InventoryBatchStatuses.Expired, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(batch.Status, InventoryBatchStatuses.WrittenOff, StringComparison.OrdinalIgnoreCase) ||
                batch.RemainingQuantity <= 0m)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status422UnprocessableEntity, "ERR_BATCH_NOT_ELIGIBLE_FOR_CLEARANCE", "INVENTORY");
            }

            var oldDiscount = batch.ClearanceDiscountPercent;
            var oldTag = batch.ClearanceBundleTag;

            batch.ClearanceDiscountPercent = Math.Round(request.ClearanceDiscountPercent, 2, MidpointRounding.AwayFromZero);
            batch.ClearanceBundleTag = string.IsNullOrWhiteSpace(request.ClearanceBundleTag)
                ? "NEAR_EXPIRY_CLEARANCE"
                : request.ClearanceBundleTag.Trim();
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                batch.Notes = $"{batch.Notes} | {request.Notes.Trim()}".Trim(' ', '|');
            }
            batch.UpdatedAt = DateTime.UtcNow;

            _auditLogService.QueueLog(
                action: "BATCH_CLEARANCE_PROMO_SET",
                entityName: "inventory_batches",
                entityId: batch.Id.ToString(),
                oldValues: new { clearanceDiscountPercent = oldDiscount, clearanceBundleTag = oldTag },
                newValues: new
                {
                    batchNumber = batch.BatchNumber,
                    clearanceDiscountPercent = batch.ClearanceDiscountPercent,
                    clearanceBundleTag = batch.ClearanceBundleTag
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateSummaryCacheAsync(tenantId);
            if (_profitabilityCache != null)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
            }
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, batch.Id.ToString(), ct);

            return MapToDto(batch, today);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<InventoryBatchDto> SetBatchQuarantineAsync(
        Guid tenantId,
        Guid batchId,
        QuarantineBatchRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_batches
                    WHERE tenant_id = {tenantId} AND id = {batchId}
                    FOR UPDATE")
                .Include(b => b.Product)
                .Include(b => b.Warehouse)
                .Include(b => b.Supplier)
                .FirstOrDefaultAsync(ct);

            if (batch == null)
            {
                await tx.RollbackAsync(ct);
                throw new BatchOperationException(StatusCodes.Status404NotFound, "ERR_BATCH_NOT_FOUND", "INVENTORY");
            }

            var today = GetTenantToday();
            var features = await GetTenantFeaturesAsync(tenantId, ct);
            var (warnDays, critDays) = ResolveThresholds(batch.Product, features);
            var prevStatus = batch.Status;

            if (request.Quarantined)
            {
                batch.Status = InventoryBatchStatuses.Quarantined;
            }
            else
            {
                var (nextStatus, nextAlert) = EvaluateStatusAndAlert(
                    batch.ExpiryDate,
                    batch.RemainingQuantity,
                    InventoryBatchStatuses.Active,
                    today,
                    warnDays,
                    critDays);
                batch.Status = nextStatus;
                batch.AlertLevel = nextAlert;
            }

            if (!string.IsNullOrWhiteSpace(request.Reason))
            {
                batch.Notes = $"{batch.Notes} | {request.Reason.Trim()}".Trim(' ', '|');
            }
            batch.UpdatedAt = DateTime.UtcNow;

            _auditLogService.QueueLog(
                action: request.Quarantined ? "BATCH_QUARANTINED" : "BATCH_UNQUARANTINED",
                entityName: "inventory_batches",
                entityId: batch.Id.ToString(),
                oldValues: new { status = prevStatus },
                newValues: new { status = batch.Status, reason = request.Reason },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            await InvalidateSummaryCacheAsync(tenantId);
            if (_profitabilityCache != null)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
            }
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, batch.Id.ToString(), ct);

            return MapToDto(batch, today);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task InvalidateSummaryCacheAsync(Guid tenantId)
    {
        if (_redisDb == null) return;
        try
        {
            await _redisDb.KeyDeleteAsync(RadarCacheKey(tenantId, null));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to invalidate Redis expiry summary cache for tenant {TenantId}", tenantId);
        }
    }

    private static InventoryBatchDto MapToDto(InventoryBatch b, DateOnly today)
    {
        var daysRemaining = b.ExpiryDate.DayNumber - today.DayNumber;
        var costValueAtRisk = Math.Round(b.RemainingQuantity * b.UnitCost, 2, MidpointRounding.AwayFromZero);

        return new InventoryBatchDto(
            Id: b.Id,
            WarehouseId: b.WarehouseId,
            WarehouseName: b.Warehouse?.Name ?? string.Empty,
            BranchId: b.BranchId,
            ProductId: b.ProductId,
            ProductSku: b.Product?.Sku ?? string.Empty,
            ProductName: b.Product?.Name ?? string.Empty,
            ProductBarcode: b.Product?.Barcode,
            ProductSellingPrice: b.Product?.SellingPrice ?? 0m,
            BatchNumber: b.BatchNumber,
            Barcode: b.Barcode,
            ProductionDate: b.ProductionDate,
            ExpiryDate: b.ExpiryDate,
            DaysRemaining: daysRemaining,
            InitialQuantity: b.InitialQuantity,
            RemainingQuantity: b.RemainingQuantity,
            ReservedQuantity: b.ReservedQuantity,
            AvailableQuantity: Math.Max(0m, b.RemainingQuantity - b.ReservedQuantity),
            UnitCost: b.UnitCost,
            CostValueAtRisk: costValueAtRisk,
            Status: b.Status,
            AlertLevel: b.AlertLevel,
            ClearanceDiscountPercent: b.ClearanceDiscountPercent,
            ClearanceBundleTag: b.ClearanceBundleTag,
            SourceType: b.SourceType,
            SourceId: b.SourceId,
            SupplierId: b.SupplierId,
            SupplierName: b.Supplier?.CompanyName,
            Notes: b.Notes,
            CreatedAt: b.CreatedAt,
            UpdatedAt: b.UpdatedAt);
    }
}
