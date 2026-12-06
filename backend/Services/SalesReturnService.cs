using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface ISalesReturnService
{
    Task<List<RmaReturnResponseDto>> GetReturnsAsync(string? decision = null, Guid? warehouseId = null);
    Task<SalesReturnOperationResult> CreateInvoiceReturnAsync(string invoiceId, CreateInvoiceReturnRequestDto request, string? actorName);
    Task<SalesReturnOperationResult> ApproveAndRestockReturnAsync(Guid rmaId, ApproveSalesReturnRequestDto? request, string? actorName);
    Task<StructuredReturnOperationResult> CreateStructuredReturnAsync(Guid invoiceId, StructuredInvoiceReturnRequestDto request, string actorName, string actorUserId);
}

public class SalesReturnOperationResult
{
    public bool Success { get; init; }
    public int StatusCode { get; init; } = 200;
    public string? ErrorCode { get; init; }
    public string? Domain { get; init; }
    public string? Message { get; init; }
    public RmaReturnResponseDto? Data { get; init; }
}

public class StructuredReturnResultDto
{
    public Guid InvoiceId { get; init; }
    public string RmaNumber { get; init; } = string.Empty;
    public decimal ReturnedAmount { get; init; }
    public string ReturnStatus { get; init; } = "NONE";
    public decimal LoyaltyClawedBack { get; init; }
    /// <summary>TREASURY, CUSTOMER_ACCOUNT, INSTALLMENT_CONTRACT or NONE (nothing to refund).</summary>
    public string RefundTarget { get; init; } = "NONE";
    public string? RefundAccountName { get; init; }
}

public class StructuredReturnOperationResult
{
    public bool Success { get; init; }
    public int StatusCode { get; init; } = 200;
    public string? ErrorCode { get; init; }
    public string? Domain { get; init; }
    public StructuredReturnResultDto? Data { get; init; }
}

/// <summary>A sales return was refused. Nothing has been written when this is thrown.</summary>
public sealed class SalesReturnException : ApplicationException
{
    public SalesReturnException(string errorCode, int statusCode) : base(errorCode)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }

    public string ErrorCode { get; }
    public int StatusCode { get; }
}

/// <summary>Where the money of a return went.</summary>
public sealed record SalesReturnRefundOutcome(string Target, Guid? AccountId, string? AccountName)
{
    public static readonly SalesReturnRefundOutcome Nothing = new("NONE", null, null);
}

public class SalesReturnService : ISalesReturnService
{
    // Decisions whose stock and money effect has been applied. "RESTOCKED" is the value the old
    // structured return wrote; new rows use "APPROVED_RESTOCKED" on both paths.
    private static readonly string[] AppliedDecisions = { "APPROVED_RESTOCKED", "RESTOCKED" };

    private readonly AppDbContext _context;
    private readonly IConnectionMultiplexer? _redis;
    private readonly IDatabase? _redisDb;
    private readonly ILogger<SalesReturnService> _logger;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IPaymentAccountResolver _paymentAccounts;
    private readonly ILoyaltyService? _loyaltyService;
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IBranchContextService? _branchContext;
    private readonly IInventoryBatchService? _batchService;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;
    private readonly IInventoryCostService _costService;

    public SalesReturnService(
        AppDbContext context,
        ILogger<SalesReturnService> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IPaymentAccountResolver paymentAccounts,
        IInventoryCostService costService,
        IConnectionMultiplexer? redis = null,
        ILoyaltyService? loyaltyService = null,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IBranchContextService? branchContext = null,
        IInventoryBatchService? batchService = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _paymentAccounts = paymentAccounts;
        _costService = costService;
        _redis = redis;
        _redisDb = _redis?.GetDatabase();
        _loyaltyService = loyaltyService;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _branchContext = branchContext;
        _batchService = batchService;
        _profitabilityCache = profitabilityCache;
    }

    public async Task<List<RmaReturnResponseDto>> GetReturnsAsync(string? decision = null, Guid? warehouseId = null)
    {
        var query = _context.RmaReturnRequests
            .Include(r => r.Warehouse)
            .AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .AsQueryable();

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return new List<RmaReturnResponseDto>();
            }

            var explicitWh = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(branchAccess.TenantId);
            if (explicitWh != null)
            {
                var whSet = explicitWh.ToHashSet();
                query = query.Where(r => r.WarehouseId.HasValue && whSet.Contains(r.WarehouseId.Value));
            }
            else if (branchAccess.EffectiveBranchId.HasValue)
            {
                var filterBranchId = branchAccess.EffectiveBranchId.Value;
                query = query.Where(r => r.BranchId == filterBranchId);
            }
            else if (!branchAccess.AllBranchesAllowed)
            {
                var allowedIds = branchAccess.AllowedBranchIds;
                query = query.Where(r => r.BranchId.HasValue && allowedIds.Contains(r.BranchId.Value));
            }
        }

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(r => r.WarehouseId == warehouseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(decision) && !string.Equals(decision.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = decision.Trim().ToUpperInvariant();
            query = query.Where(r => r.Decision == normalized);
        }

        var rows = await query.Take(200).ToListAsync();
        return rows.Select(r => MapToDto(r, 0, r.Warehouse?.Name)).ToList();
    }

    /// <summary>
    /// RMA path (returns and warranty screen): records a request for one product line. It moves
    /// no stock and no money. A PENDING_INSPECTION request reserves its quantity and amount until
    /// it is approved (ApproveAndRestockReturnAsync); a SENT_TO_MAINTENANCE request is a warranty
    /// repair and is never refunded. A return that is refunded at once uses CreateStructuredReturnAsync.
    /// </summary>
    public async Task<SalesReturnOperationResult> CreateInvoiceReturnAsync(
        string invoiceId,
        CreateInvoiceReturnRequestDto request,
        string? actorName)
    {
        if (request.ReturnQuantity <= 0)
        {
            return RmaFailure(400, "ERR_INVALID_RETURN_QUANTITY", "يجب تحديد كمية إرجاع صحيحة (أكبر من صفر).");
        }

        var normalizedDecision = NormalizeReturnRequestDecision(request.Decision);
        if (normalizedDecision == null)
        {
            return RmaFailure(400, "ERR_INVALID_RETURN_DECISION", "طلب الإرجاع يكون للفحص أو للصيانة فقط.");
        }

        var invoiceRef = await FindInvoiceRefAsync(invoiceId);
        if (invoiceRef == null)
        {
            return RmaFailure(404, "ERR_INVOICE_NOT_FOUND", $"الفاتورة ({invoiceId}) غير موجودة.");
        }

        var denied = await CheckBranchAccessAsync(invoiceRef.Value.BranchId);
        if (denied != null)
        {
            return RmaFailure(denied.Value.Status, denied.Value.Code, "غير مصرح لك بالوصول إلى عمليات هذا الفرع.", denied.Value.Domain);
        }

        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // The invoice lock serializes this request with every other return on the invoice.
            var invoice = await LockAndLoadInvoiceAsync(invoiceRef.Value.Id)
                ?? throw new SalesReturnException("ERR_INVOICE_NOT_FOUND", StatusCodes.Status404NotFound);
            EnsureInvoiceReturnable(invoice);

            var lines = OrderedLines(invoice);
            var invoiceItem = ResolveLine(lines, request.InvoiceItemId, request.ProductId, request.Sku);

            var returnedProduct = await LoadProductWithBundleAsync(invoiceItem.ProductId);

            var targetWarehouse = await ResolveTargetWarehouseAsync(request.WarehouseId, invoiceItem.SourceWarehouseId ?? invoice.WarehouseId)
                ?? throw new SalesReturnException("ERR_WAREHOUSE_NOT_FOUND", StatusCodes.Status400BadRequest);

            var existingReturns = await LoadExistingReturnsAsync(invoice, excludeRmaId: null);
            var allocation = AllocateReturnedQuantities(lines, existingReturns);
            var already = allocation.GetValueOrDefault(invoiceItem.Id);
            var remainingReturnable = invoiceItem.Quantity - already.Quantity;
            if (request.ReturnQuantity > remainingReturnable)
            {
                throw new SalesReturnException("ERR_RETURN_QTY_EXCEEDS_SOLD", StatusCodes.Status400BadRequest);
            }

            // Strict Serial / IMEI Return Validation for Serialized Products
            ProductSerial? matchedSoldSerial = null;
            var requestedSerial = (request.SerialNumber ?? string.Empty).Trim();
            if (returnedProduct.RequiresSerialNumber)
            {
                if (string.IsNullOrWhiteSpace(requestedSerial) || string.Equals(requestedSerial, "N/A", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SalesReturnException("ERR_SERIAL_NOT_FOUND_FOR_RETURN", StatusCodes.Status400BadRequest);
                }

                var lowerSerial = requestedSerial.ToLowerInvariant();
                matchedSoldSerial = await _context.ProductSerials.FirstOrDefaultAsync(ps =>
                    ps.SerialNumber.ToLower() == lowerSerial &&
                    ps.ProductId == returnedProduct.Id &&
                    ps.SalesInvoiceId == invoice.Id &&
                    ps.Status == "Sold")
                    ?? throw new SalesReturnException("ERR_SERIAL_NOT_FOUND_FOR_RETURN", StatusCodes.Status400BadRequest);
            }
            else if (!string.IsNullOrWhiteSpace(requestedSerial) && !string.Equals(requestedSerial, "N/A", StringComparison.OrdinalIgnoreCase))
            {
                var lowerSerial = requestedSerial.ToLowerInvariant();
                var anyExistingSerial = await _context.ProductSerials.FirstOrDefaultAsync(ps => ps.SerialNumber.ToLower() == lowerSerial);
                if (anyExistingSerial != null)
                {
                    if (anyExistingSerial.SalesInvoiceId != invoice.Id || anyExistingSerial.ProductId != returnedProduct.Id || anyExistingSerial.Status != "Sold")
                    {
                        throw new SalesReturnException("ERR_SERIAL_NOT_FOUND_FOR_RETURN", StatusCodes.Status400BadRequest);
                    }
                    matchedSoldSerial = anyExistingSerial;
                }
            }

            var tenantId = invoice.TenantId
                ?? throw new SalesReturnException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
            var lineNets = LineNetAmounts(invoice, lines);
            var refund = ComputeLineRefund(lineNets[invoiceItem.Id], invoiceItem.Quantity, already, request.ReturnQuantity);

            var warrantyMonths = matchedSoldSerial?.WarrantyMonths ?? returnedProduct.WarrantyMonths;
            var warrantyExpiresAt = matchedSoldSerial?.WarrantyEndDate
                ?? (warrantyMonths > 0 ? invoice.CreatedAt.AddMonths(warrantyMonths) : invoice.CreatedAt);
            var calculatedWarrantyStatus = (warrantyMonths > 0 && DateTime.UtcNow <= warrantyExpiresAt)
                ? "VALID_UNDER_WARRANTY"
                : "EXPIRED";
            var effectiveActor = !string.IsNullOrWhiteSpace(actorName) ? actorName.Trim() : (invoice.CashierName ?? "System");

            var rmaNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.SalesReturn);

            var rmaRecord = new RmaReturnRequest
            {
                RmaNumber = rmaNumber,
                BranchId = invoice.BranchId ?? targetWarehouse.BranchId,
                InvoiceId = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber,
                InvoiceItemId = invoiceItem.Id,
                ProductId = invoiceItem.ProductId,
                Sku = returnedProduct.Sku,
                ProductName = returnedProduct.Name,
                SerialNumber = request.SerialNumber?.Trim() ?? string.Empty,
                CustomerName = string.IsNullOrWhiteSpace(request.CustomerName)
                    ? (invoice.CustomerName ?? invoice.Customer?.Name ?? string.Empty)
                    : request.CustomerName.Trim(),
                CustomerPhone = request.CustomerPhone?.Trim() ?? invoice.Customer?.Phone ?? string.Empty,
                ReturnQuantity = request.ReturnQuantity,
                RefundAmount = refund,
                Currency = await BaseCurrencyAsync(tenantId),
                WarrantyStatus = calculatedWarrantyStatus,
                Decision = normalizedDecision,
                WarehouseId = targetWarehouse.Id,
                ReturnReason = request.ReturnReason?.Trim() ?? string.Empty,
                CreatedAt = DateTime.UtcNow
            };

            _context.RmaReturnRequests.Add(rmaRecord);

            if (matchedSoldSerial != null)
            {
                matchedSoldSerial.Status = normalizedDecision == "SENT_TO_MAINTENANCE" ? "Defective" : "Returned";
                matchedSoldSerial.WarehouseId = targetWarehouse.Id;
                matchedSoldSerial.WarrantyStartDate = null;
                matchedSoldSerial.WarrantyEndDate = null;
                matchedSoldSerial.UpdatedAt = DateTime.UtcNow;
                matchedSoldSerial.Notes = string.IsNullOrWhiteSpace(matchedSoldSerial.Notes)
                    ? $"RMA {rmaRecord.RmaNumber} ({normalizedDecision})"
                    : $"{matchedSoldSerial.Notes} | RMA {rmaRecord.RmaNumber} ({normalizedDecision})";
            }

            if (normalizedDecision == "SENT_TO_MAINTENANCE")
            {
                var nowOffset = DateTimeOffset.UtcNow;
                _context.DefectiveItems.Add(new DefectiveItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = rmaRecord.ProductId,
                    WarehouseId = targetWarehouse.Id,
                    RmaReturnId = rmaRecord.Id,
                    Sku = rmaRecord.Sku,
                    ProductName = rmaRecord.ProductName,
                    SerialNumber = string.IsNullOrWhiteSpace(rmaRecord.SerialNumber) ? null : rmaRecord.SerialNumber,
                    SourceType = DefectiveItemSourceTypes.ReturnWarranty,
                    Quantity = rmaRecord.ReturnQuantity,
                    Reason = string.IsNullOrWhiteSpace(rmaRecord.ReturnReason) ? rmaRecord.RmaNumber : rmaRecord.ReturnReason,
                    Status = DefectiveItemStatuses.Defective,
                    Notes = $"RMA {rmaRecord.RmaNumber} ({rmaRecord.InvoiceNumber})",
                    CreatedBy = effectiveActor,
                    CreatedAt = nowOffset,
                    UpdatedAt = nowOffset
                });
            }

            _auditLogService?.QueueLog(
                action: "RMA_RETURN_CREATED",
                entityName: "rma_return_requests",
                entityId: rmaRecord.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    rmaNumber = rmaRecord.RmaNumber,
                    invoiceNumber = rmaRecord.InvoiceNumber,
                    invoiceItemId = rmaRecord.InvoiceItemId,
                    productName = rmaRecord.ProductName,
                    sku = rmaRecord.Sku,
                    quantity = rmaRecord.ReturnQuantity,
                    refundAmount = rmaRecord.RefundAmount,
                    currency = rmaRecord.Currency,
                    customerName = rmaRecord.CustomerName,
                    warehouseName = targetWarehouse.Name,
                    decision = rmaRecord.Decision,
                    reason = rmaRecord.ReturnReason,
                    warrantyStatus = rmaRecord.WarrantyStatus
                },
                tenantIdOverride: tenantId,
                userIdOverride: effectiveActor,
                usernameOverride: effectiveActor);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (_realtimePublisher != null)
            {
                var rmaIdStr = rmaRecord.Id.ToString();
                if (string.Equals(rmaRecord.Decision, "PENDING_INSPECTION", StringComparison.OrdinalIgnoreCase))
                {
                    await _realtimePublisher.PublishWarehouseAlertAsync(
                        tenantId,
                        RealtimeEventTypes.ReturnArrived,
                        targetWarehouse.Id,
                        rmaIdStr,
                        rmaRecord.RmaNumber,
                        rmaRecord.ReturnQuantity,
                        rmaRecord.ReturnReason);
                }
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, rmaIdStr);
            }

            return new SalesReturnOperationResult
            {
                Success = true,
                StatusCode = 200,
                Data = MapToDto(rmaRecord, remainingReturnable - request.ReturnQuantity, targetWarehouse.Name)
            };
        }
        catch (SalesReturnException ex)
        {
            return RmaFailure(ex.StatusCode, ex.ErrorCode, ex.ErrorCode);
        }
        catch (PaymentAccountException ex)
        {
            return RmaFailure(ex.StatusCode, ex.ErrorCode, ex.ErrorCode, "PAYMENT");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record sales return request for invoice {InvoiceId}", invoiceId);
            return RmaFailure(500, "ERR_CREATE_RMA_FAILED", "حدث خطأ أثناء تسجيل طلب الإرجاع.");
        }
    }

    public async Task<SalesReturnOperationResult> ApproveAndRestockReturnAsync(
        Guid rmaId,
        ApproveSalesReturnRequestDto? request,
        string? actorName)
    {
        var rmaRef = await _context.RmaReturnRequests
            .AsNoTracking()
            .Where(r => r.Id == rmaId)
            .Select(r => new { r.InvoiceId, r.BranchId })
            .FirstOrDefaultAsync();

        if (rmaRef == null)
        {
            return RmaFailure(404, "ERR_RMA_NOT_FOUND", "طلب الإرجاع المطلوب غير موجود.");
        }

        var denied = await CheckBranchAccessAsync(rmaRef.BranchId);
        if (denied != null)
        {
            return RmaFailure(denied.Value.Status, denied.Value.Code, "غير مصرح لك بالوصول إلى عمليات هذا الفرع.", denied.Value.Domain);
        }

        var grade = string.IsNullOrWhiteSpace(request?.ConditionGrade)
            ? "SELLABLE"
            : request.ConditionGrade.Trim().ToUpperInvariant();
        if (grade != "SELLABLE" && grade != "DAMAGED" && grade != "PARTIAL")
        {
            return RmaFailure(400, "ERR_INVALID_RETURN_CONDITION", "يرجى تصنيف حالة البضاعة المرتجعة (صالحة للبيع / تالفة / تقسيم جزئي).");
        }

        List<(string Key, string Token)>? acquiredLocks = null;
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // The invoice lock serializes this approval with any other return on the same invoice,
            // so the RMA row read below is current and cannot be approved twice.
            var invoice = await LockAndLoadInvoiceAsync(rmaRef.InvoiceId)
                ?? throw new SalesReturnException("ERR_INVOICE_NOT_FOUND", StatusCodes.Status404NotFound);
            var rmaRecord = await _context.RmaReturnRequests.FirstOrDefaultAsync(r => r.Id == rmaId)
                ?? throw new SalesReturnException("ERR_RMA_NOT_FOUND", StatusCodes.Status404NotFound);

            if (AppliedDecisions.Contains(rmaRecord.Decision)
                || rmaRecord.Decision == "SENT_TO_MAINTENANCE"
                || rmaRecord.RestockedAt.HasValue
                || rmaRecord.InspectedAt.HasValue)
            {
                throw new SalesReturnException("ERR_RETURN_ALREADY_RESTOCKED", StatusCodes.Status400BadRequest);
            }
            if (rmaRecord.Decision == "REJECTED")
            {
                throw new SalesReturnException("ERR_RETURN_REJECTED", StatusCodes.Status409Conflict);
            }

            int sellableQty;
            int damagedQty;
            if (grade == "SELLABLE")
            {
                sellableQty = rmaRecord.ReturnQuantity;
                damagedQty = 0;
            }
            else if (grade == "DAMAGED")
            {
                sellableQty = 0;
                damagedQty = rmaRecord.ReturnQuantity;
            }
            else
            {
                sellableQty = request?.SellableQuantity ?? 0;
                damagedQty = request?.DamagedQuantity ?? 0;
                if (sellableQty <= 0 || damagedQty <= 0 || sellableQty + damagedQty != rmaRecord.ReturnQuantity)
                {
                    throw new SalesReturnException("ERR_INVALID_RETURN_QUANTITY", StatusCodes.Status400BadRequest);
                }
            }

            var lines = OrderedLines(invoice);
            var invoiceItem = rmaRecord.InvoiceItemId.HasValue
                ? lines.FirstOrDefault(l => l.Id == rmaRecord.InvoiceItemId.Value)
                : ResolveLine(lines, null, rmaRecord.ProductId, null);
            if (invoiceItem == null)
            {
                throw new SalesReturnException("ERR_INVOICE_ITEM_NOT_FOUND", StatusCodes.Status400BadRequest);
            }

            var returnedProduct = await LoadProductWithBundleAsync(rmaRecord.ProductId);
            var physicalSellablePlan = sellableQty > 0
                ? BuildPhysicalRestockPlan(returnedProduct, sellableQty)
                : new List<(Product Product, int Quantity, bool FromBundle)>();
            acquiredLocks = await AcquireItemLocksAsync(physicalSellablePlan.Select(p => p.Product.Id).Append(returnedProduct.Id).Distinct())
                ?? throw new SalesReturnException("ERR_LOCK_CONFLICT", StatusCodes.Status409Conflict);

            var preferredWarehouseId = request?.WarehouseId ?? rmaRecord.WarehouseId;
            var targetWarehouse = await ResolveTargetWarehouseAsync(preferredWarehouseId, invoiceItem.SourceWarehouseId ?? invoice.WarehouseId)
                ?? throw new SalesReturnException("ERR_WAREHOUSE_NOT_FOUND", StatusCodes.Status400BadRequest);

            if (_branchContext != null && invoice.TenantId.HasValue)
            {
                var explicitWh = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(invoice.TenantId.Value);
                if (explicitWh != null && !explicitWh.Contains(targetWarehouse.Id))
                {
                    throw new SalesReturnException("ERR_WAREHOUSE_ACCESS_DENIED", StatusCodes.Status403Forbidden);
                }
            }

            // Re-validate the sold quantity against the other returns on this line.
            var otherReturns = await LoadExistingReturnsAsync(invoice, excludeRmaId: rmaRecord.Id);
            var allocation = AllocateReturnedQuantities(lines, otherReturns);
            var other = allocation.GetValueOrDefault(invoiceItem.Id);
            if (other.Quantity + rmaRecord.ReturnQuantity > invoiceItem.Quantity)
            {
                throw new SalesReturnException("ERR_RETURN_QTY_EXCEEDS_SOLD", StatusCodes.Status400BadRequest);
            }

            // Rows written before script 60 carry an amount computed from the unit price only;
            // the amount is recomputed from the invoice so tax and discounts are included.
            var lineNets = LineNetAmounts(invoice, lines);
            rmaRecord.RefundAmount = ComputeLineRefund(lineNets[invoiceItem.Id], invoiceItem.Quantity, other, rmaRecord.ReturnQuantity);
            rmaRecord.InvoiceItemId = invoiceItem.Id;

            var effectiveActor = !string.IsNullOrWhiteSpace(actorName) ? actorName.Trim() : "System";
            var now = DateTime.UtcNow;
            var nowOffset = DateTimeOffset.UtcNow;
            var previousDecision = rmaRecord.Decision;
            var inspectionNotes = !string.IsNullOrWhiteSpace(request?.InspectionNotes)
                ? request.InspectionNotes.Trim()
                : request?.Notes?.Trim();

            rmaRecord.Decision = sellableQty > 0 ? "APPROVED_RESTOCKED" : "SENT_TO_MAINTENANCE";
            rmaRecord.ConditionGrade = grade;
            rmaRecord.SellableQuantity = sellableQty;
            rmaRecord.DamagedQuantity = damagedQty;
            rmaRecord.InspectionNotes = inspectionNotes;
            rmaRecord.InspectedAt = now;
            rmaRecord.InspectedBy = effectiveActor;
            rmaRecord.WarehouseId = targetWarehouse.Id;

            var outcome = await ApplyReturnAsync(
                invoice,
                otherReturns,
                new[] { new AppliedReturnLine(rmaRecord, invoiceItem, returnedProduct, targetWarehouse, sellableQty, damagedQty, inspectionNotes) },
                rmaRecord.RmaNumber,
                rmaRecord.CustomerName,
                effectiveActor);
            var refundOutcome = outcome.Refund;
            var reversedPoints = outcome.ReversedPoints;

            _auditLogService?.QueueLog(
                action: "RMA_RETURN_APPROVED",
                entityName: "rma_return_requests",
                entityId: rmaRecord.Id.ToString(),
                oldValues: new { decision = previousDecision },
                newValues: new
                {
                    rmaNumber = rmaRecord.RmaNumber,
                    invoiceNumber = rmaRecord.InvoiceNumber,
                    invoiceItemId = rmaRecord.InvoiceItemId,
                    productName = rmaRecord.ProductName,
                    sku = rmaRecord.Sku,
                    quantity = rmaRecord.ReturnQuantity,
                    conditionGrade = grade,
                    sellableQuantity = sellableQty,
                    damagedQuantity = damagedQty,
                    inspectionNotes,
                    refundAmount = rmaRecord.RefundAmount,
                    refundTarget = refundOutcome.Target,
                    refundAccountId = refundOutcome.AccountId,
                    currency = rmaRecord.Currency,
                    warehouseName = targetWarehouse.Name,
                    decision = rmaRecord.Decision,
                    reversedPoints
                },
                tenantIdOverride: invoice.TenantId,
                userIdOverride: effectiveActor,
                usernameOverride: effectiveActor);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            foreach (var (warehouseId, products) in outcome.TouchedStock)
            {
                await InvalidateRedisStockCacheAsync(warehouseId, products);
            }

            if (invoice.TenantId.HasValue)
            {
                if (_profitabilityCache != null)
                {
                    await _profitabilityCache.InvalidateTenantCacheAsync(invoice.TenantId.Value);
                }
                if (_realtimePublisher != null)
                {
                    var rmaIdStr = rmaRecord.Id.ToString();
                    await _realtimePublisher.PublishTenantEventAsync(invoice.TenantId.Value, RealtimeEventTypes.InventoryUpdated, rmaIdStr);
                    await _realtimePublisher.PublishTenantEventAsync(invoice.TenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, rmaIdStr);
                    if (reversedPoints > 0m)
                    {
                        await _realtimePublisher.PublishTenantEventAsync(invoice.TenantId.Value, RealtimeEventTypes.LoyaltyUpdated, rmaIdStr);
                    }
                }
            }

            return new SalesReturnOperationResult
            {
                Success = true,
                StatusCode = 200,
                Data = MapToDto(rmaRecord, invoiceItem.Quantity - other.Quantity - rmaRecord.ReturnQuantity, targetWarehouse.Name, reversedPoints)
            };
        }
        catch (SalesReturnException ex)
        {
            return RmaFailure(ex.StatusCode, ex.ErrorCode, ex.ErrorCode);
        }
        catch (PaymentAccountException ex)
        {
            return RmaFailure(ex.StatusCode, ex.ErrorCode, ex.ErrorCode, "PAYMENT");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to approve and restock RMA {RmaId}", rmaId);
            return RmaFailure(500, "ERR_APPROVE_RMA_FAILED", "حدث خطأ أثناء اعتماد المرتجع وتحديث رصيد المستودع.");
        }
        finally
        {
            await ReleaseItemLocksAsync(acquiredLocks);
        }
    }

    /// <summary>
    /// Structured path (sales invoices screen): the one return that is refunded at once. Several
    /// lines in one document; serialized products name the serials returned. Stock and money are
    /// applied through ApplyReturnAsync; where the money goes is decided from the invoice, never by the client.
    /// </summary>
    public async Task<StructuredReturnOperationResult> CreateStructuredReturnAsync(
        Guid invoiceId,
        StructuredInvoiceReturnRequestDto request,
        string actorName,
        string actorUserId)
    {
        if (request?.Items == null || request.Items.Count == 0 || request.Items.Any(i => i.Quantity <= 0))
        {
            return StructuredFailure(400, "ERR_INVALID_RETURN_ITEMS");
        }

        var invoiceRef = await _context.SalesInvoices
            .AsNoTracking()
            .Where(i => i.Id == invoiceId)
            .Select(i => new { i.Id, i.BranchId })
            .FirstOrDefaultAsync();
        if (invoiceRef == null)
        {
            return StructuredFailure(404, "ERR_INVOICE_NOT_FOUND");
        }

        var denied = await CheckBranchAccessAsync(invoiceRef.BranchId);
        if (denied != null)
        {
            return StructuredFailure(denied.Value.Status, denied.Value.Code, denied.Value.Domain);
        }

        List<(string Key, string Token)>? acquiredLocks = null;
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var invoice = await LockAndLoadInvoiceAsync(invoiceId)
                ?? throw new SalesReturnException("ERR_INVOICE_NOT_FOUND", StatusCodes.Status404NotFound);
            EnsureInvoiceReturnable(invoice);
            var tenantId = invoice.TenantId
                ?? throw new SalesReturnException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);

            var lines = OrderedLines(invoice);
            var requested = request.Items
                .Select(i => (Line: ResolveLine(lines, i.InvoiceItemId, i.ProductId, null), i.Quantity, Serials: NormalizeSerials(i.SerialNumbers)))
                .GroupBy(x => x.Line.Id)
                .Select(g => (Line: g.First().Line, Quantity: g.Sum(x => x.Quantity), Serials: g.SelectMany(x => x.Serials).ToList()))
                .ToList();

            var existingReturns = await LoadExistingReturnsAsync(invoice, excludeRmaId: null);
            var allocation = AllocateReturnedQuantities(lines, existingReturns);
            foreach (var (line, qty, _) in requested)
            {
                if (qty > line.Quantity - allocation.GetValueOrDefault(line.Id).Quantity)
                {
                    throw new SalesReturnException("ERR_RETURN_QTY_EXCEEDS_SOLD", StatusCodes.Status400BadRequest);
                }
            }

            // A serialized product is returned unit by unit: each serial must be one sold on this
            // invoice and still marked sold, and it gets its own return row so its status is restored.
            var plans = new List<(SalesInvoiceItem Line, Product Product, Models.Warehouse Warehouse, List<(int Quantity, string Serial)> Units)>();
            foreach (var (line, qty, serials) in requested)
            {
                var product = await LoadProductWithBundleAsync(line.ProductId);
                var warehouse = await ResolveTargetWarehouseAsync(null, line.SourceWarehouseId ?? invoice.WarehouseId)
                    ?? throw new SalesReturnException("ERR_WAREHOUSE_NOT_FOUND", StatusCodes.Status400BadRequest);

                List<(int Quantity, string Serial)> units;
                var serialError = CheckReturnSerials(product.RequiresSerialNumber, qty, serials);
                if (serialError != null)
                {
                    throw new SalesReturnException(serialError, StatusCodes.Status400BadRequest);
                }
                if (product.RequiresSerialNumber)
                {
                    foreach (var serial in serials)
                    {
                        var lowerSerial = serial.ToLowerInvariant();
                        var soldOnInvoice = await _context.ProductSerials.AnyAsync(ps =>
                            ps.SerialNumber.ToLower() == lowerSerial &&
                            ps.ProductId == product.Id &&
                            ps.SalesInvoiceId == invoice.Id &&
                            ps.Status == "Sold");
                        if (!soldOnInvoice)
                        {
                            throw new SalesReturnException("ERR_SERIAL_NOT_FOUND_FOR_RETURN", StatusCodes.Status400BadRequest);
                        }
                    }
                    units = serials.Select(serial => (1, serial)).ToList();
                }
                else
                {
                    units = new List<(int Quantity, string Serial)> { (qty, string.Empty) };
                }
                plans.Add((line, product, warehouse, units));
            }

            acquiredLocks = await AcquireItemLocksAsync(plans.SelectMany(p =>
                    BuildPhysicalRestockPlan(p.Product, p.Units.Sum(u => u.Quantity)).Select(x => x.Product.Id)))
                ?? throw new SalesReturnException("ERR_LOCK_CONFLICT", StatusCodes.Status409Conflict);

            var rmaNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.SalesReturn);
            var currency = await BaseCurrencyAsync(tenantId);
            var lineNets = LineNetAmounts(invoice, lines);
            var customerName = invoice.CustomerName ?? invoice.Customer?.Name ?? string.Empty;
            var reason = string.IsNullOrWhiteSpace(request.Notes) ? string.Empty : request.Notes.Trim();
            var now = DateTime.UtcNow;

            var appliedLines = new List<AppliedReturnLine>();
            foreach (var (line, product, warehouse, units) in plans)
            {
                var already = allocation[line.Id];
                foreach (var (unitQuantity, serial) in units)
                {
                    var refund = ComputeLineRefund(lineNets[line.Id], line.Quantity, already, unitQuantity);
                    already = (already.Quantity + unitQuantity, already.Refund + refund, already.AllLinked);
                    var rmaRecord = new RmaReturnRequest
                    {
                        RmaNumber = rmaNumber,
                        BranchId = invoice.BranchId ?? warehouse.BranchId,
                        InvoiceId = invoice.Id,
                        InvoiceNumber = invoice.InvoiceNumber,
                        InvoiceItemId = line.Id,
                        ProductId = line.ProductId,
                        Sku = product.Sku,
                        ProductName = product.Name,
                        SerialNumber = serial,
                        CustomerName = customerName,
                        CustomerPhone = invoice.Customer?.Phone ?? string.Empty,
                        ReturnQuantity = unitQuantity,
                        RefundAmount = refund,
                        Currency = currency,
                        Decision = "APPROVED_RESTOCKED",
                        WarehouseId = warehouse.Id,
                        ReturnReason = reason,
                        CreatedAt = now
                    };
                    _context.RmaReturnRequests.Add(rmaRecord);
                    appliedLines.Add(new AppliedReturnLine(rmaRecord, line, product, warehouse, unitQuantity, 0, null));
                }
            }

            var outcome = await ApplyReturnAsync(invoice, existingReturns, appliedLines, rmaNumber, customerName, actorName);
            var refundOutcome = outcome.Refund;
            var totalRefund = outcome.TotalRefund;
            var loyaltyClawedBack = outcome.ReversedPoints;

            _auditLogService?.QueueLog(
                action: "INVOICE_RETURNED",
                entityName: "SalesInvoice",
                entityId: invoice.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    rmaNumber,
                    totalRefund,
                    refundTarget = refundOutcome.Target,
                    refundAccountId = refundOutcome.AccountId,
                    returnStatus = invoice.ReturnStatus,
                    loyaltyClawedBack,
                    items = requested.Select(r => new { invoiceItemId = r.Line.Id, r.Line.ProductId, r.Quantity, serialNumbers = r.Serials })
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorUserId,
                usernameOverride: actorName);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            foreach (var (warehouseId, products) in outcome.TouchedStock)
            {
                await InvalidateRedisStockCacheAsync(warehouseId, products);
            }

            if (_realtimePublisher != null)
            {
                var invIdStr = invoice.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, invIdStr);
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invIdStr);
                if (loyaltyClawedBack > 0m && invoice.CustomerId.HasValue)
                {
                    await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.LoyaltyUpdated, invoice.CustomerId.Value.ToString());
                    await _realtimePublisher.PublishLoyaltyCustomerEventAsync(tenantId, invoice.CustomerId.Value, invIdStr);
                }
            }

            return new StructuredReturnOperationResult
            {
                Success = true,
                Data = new StructuredReturnResultDto
                {
                    InvoiceId = invoice.Id,
                    RmaNumber = rmaNumber,
                    ReturnedAmount = totalRefund,
                    ReturnStatus = invoice.ReturnStatus,
                    LoyaltyClawedBack = loyaltyClawedBack,
                    RefundTarget = refundOutcome.Target,
                    RefundAccountName = refundOutcome.AccountName
                }
            };
        }
        catch (SalesReturnException ex)
        {
            return StructuredFailure(ex.StatusCode, ex.ErrorCode);
        }
        catch (PaymentAccountException ex)
        {
            return StructuredFailure(ex.StatusCode, ex.ErrorCode, "PAYMENT");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process structured return for invoice {InvoiceId}", invoiceId);
            return StructuredFailure(500, "ERR_RETURN_INVOICE_FAILED");
        }
        finally
        {
            await ReleaseItemLocksAsync(acquiredLocks);
        }
    }

    // ------------------------------------------------------------------ applying a return

    /// <summary>One invoice line of a return whose stock and money effect is applied now.</summary>
    private sealed record AppliedReturnLine(
        RmaReturnRequest Rma,
        SalesInvoiceItem InvoiceItem,
        Product Product,
        Models.Warehouse Warehouse,
        int SellableQuantity,
        int DamagedQuantity,
        string? InspectionNotes);

    private sealed record AppliedReturnOutcome(
        decimal TotalRefund,
        SalesReturnRefundOutcome Refund,
        decimal ReversedPoints,
        List<(Guid WarehouseId, List<Product> Products)> TouchedStock);

    /// <summary>
    /// The one place a sales return changes stock and money. It runs inside the caller's
    /// transaction, after the caller has locked the invoice, checked the quantities against the
    /// other returns and set each row's refund amount. Sellable units go back to stock, damaged
    /// units go to quarantine, loyalty points are reversed, the money of the whole document is
    /// refunded once, and the invoice's return status is updated.
    /// </summary>
    private async Task<AppliedReturnOutcome> ApplyReturnAsync(
        SalesInvoice invoice,
        IReadOnlyCollection<RmaReturnRequest> earlierReturns,
        IReadOnlyList<AppliedReturnLine> lines,
        string rmaNumber,
        string partyName,
        string actorName)
    {
        if (lines.Count == 0)
        {
            throw new SalesReturnException("ERR_INVALID_RETURN_ITEMS", StatusCodes.Status400BadRequest);
        }

        decimal totalRefund = 0m;
        decimal reversedPoints = 0m;
        var touched = new List<(Guid WarehouseId, List<Product> Products)>();
        foreach (var line in lines)
        {
            if (line.SellableQuantity > 0)
            {
                var plan = BuildPhysicalRestockPlan(line.Product, line.SellableQuantity);
                await ApplyAtomicRestockAsync(line.Rma, line.Warehouse, plan, line.InvoiceItem.UnitCostPrice, actorName);
                touched.Add((line.Warehouse.Id, plan.Select(x => x.Product).Append(line.Product).ToList()));
            }

            if (line.DamagedQuantity > 0)
            {
                await QuarantineDamagedReturnAsync(line, actorName);
            }

            if (_loyaltyService != null)
            {
                reversedPoints += await _loyaltyService.ReversePointsForReturnInTransactionAsync(
                    invoice, line.InvoiceItem, line.Rma, CalculateReturnedUnitCost(line.Product, line.InvoiceItem), actorName);
            }

            totalRefund += line.Rma.RefundAmount;
        }

        var refund = await ApplyRefundAsync(invoice, totalRefund, rmaNumber, lines[0].Rma.Id, partyName, actorName);
        UpdateReturnStatus(invoice, earlierReturns, lines.Sum(l => l.Rma.ReturnQuantity));
        return new AppliedReturnOutcome(totalRefund, refund, reversedPoints, touched);
    }

    /// <summary>Puts the damaged units of an inspected return in quarantine. They do not go back to stock.</summary>
    private async Task QuarantineDamagedReturnAsync(AppliedReturnLine line, string actorName)
    {
        var rma = line.Rma;
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var unitCostLoss = CalculateReturnedUnitCost(line.Product, line.InvoiceItem);
        var totalDamagedLoss = Math.Round(unitCostLoss * line.DamagedQuantity, 4, MidpointRounding.AwayFromZero);

        var damagedTenantId = rma.TenantId ?? _context.CurrentTenantId;
        Guid? damagedBatchId = rma.BatchId;
        if (!damagedBatchId.HasValue && line.Product.HasExpiryDate && damagedTenantId.HasValue)
        {
            damagedBatchId = await _context.InventoryBatchAllocations
                .Where(a => a.TenantId == damagedTenantId.Value
                            && a.DocumentId == rma.InvoiceId
                            && a.ProductId == rma.ProductId)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => (Guid?)a.BatchId)
                .FirstOrDefaultAsync();
        }

        if (_batchService != null && line.Product.HasExpiryDate && damagedTenantId.HasValue && line.SellableQuantity == 0)
        {
            await _batchService.HandleSalesReturnBatchInTransactionAsync(
                damagedTenantId.Value,
                line.Warehouse.Id,
                rma.InvoiceId,
                line.Product,
                0,
                line.DamagedQuantity,
                damagedBatchId,
                rma.Id,
                rma.RmaNumber,
                rma.ReturnReason,
                actorName);
        }

        _context.DefectiveItems.Add(new DefectiveItem
        {
            Id = Guid.NewGuid(),
            TenantId = damagedTenantId,
            ProductId = rma.ProductId,
            WarehouseId = line.Warehouse.Id,
            BatchId = damagedBatchId,
            RmaReturnId = rma.Id,
            Sku = rma.Sku,
            ProductName = rma.ProductName,
            SerialNumber = string.IsNullOrWhiteSpace(rma.SerialNumber) ? null : rma.SerialNumber,
            SourceType = DefectiveItemSourceTypes.ReturnWarranty,
            Quantity = line.DamagedQuantity,
            Reason = string.IsNullOrWhiteSpace(line.InspectionNotes)
                ? (string.IsNullOrWhiteSpace(rma.ReturnReason) ? rma.RmaNumber : rma.ReturnReason)
                : line.InspectionNotes,
            Status = DefectiveItemStatuses.Defective,
            Notes = $"مرتجع تالف من الفاتورة {rma.InvoiceNumber} ({rma.RmaNumber}) | كلفة تقديرية: {totalDamagedLoss}",
            CreatedBy = actorName,
            CreatedAt = nowOffset,
            UpdatedAt = nowOffset
        });

        _context.InventoryTransactions.Add(new InventoryTransaction
        {
            ProductId = rma.ProductId,
            WarehouseId = line.Warehouse.Id,
            QuantityChange = 0,
            TransactionType = "RETURN_DAMAGED_QUARANTINE",
            Reason = $"عزل مرتجع تالف بالمستودع ({line.DamagedQuantity} قطعة) — {rma.RmaNumber}",
            ReferenceUserId = actorName,
            Notes = line.InspectionNotes ?? rma.ReturnReason,
            CreatedAt = now
        });

        if (line.SellableQuantity == 0 && !string.IsNullOrWhiteSpace(rma.SerialNumber))
        {
            var normalizedSerial = rma.SerialNumber.Trim().ToLowerInvariant();
            var serialRecord = await _context.ProductSerials.FirstOrDefaultAsync(ps =>
                ps.SerialNumber.ToLower() == normalizedSerial && ps.ProductId == rma.ProductId);
            if (serialRecord != null)
            {
                serialRecord.Status = "Defective";
                serialRecord.WarehouseId = line.Warehouse.Id;
                serialRecord.WarrantyStartDate = null;
                serialRecord.WarrantyEndDate = null;
                serialRecord.UpdatedAt = now;
                serialRecord.Notes = string.IsNullOrWhiteSpace(serialRecord.Notes)
                    ? $"RMA Damaged {rma.RmaNumber}"
                    : $"{serialRecord.Notes} | RMA Damaged {rma.RmaNumber}";
            }
        }
    }

    /// <summary>
    /// A return request (RMA) only records the item for inspection or maintenance; stock and money
    /// move later, when it is approved. Returns the normalized decision, or null when it is not allowed.
    /// </summary>
    public static string? NormalizeReturnRequestDecision(string? decision)
    {
        var normalized = string.IsNullOrWhiteSpace(decision) ? "PENDING_INSPECTION" : decision.Trim().ToUpperInvariant();
        return normalized is "PENDING_INSPECTION" or "SENT_TO_MAINTENANCE" ? normalized : null;
    }

    /// <summary>
    /// A serialized line is returned by serial: exactly one distinct serial per returned unit.
    /// A line without serial tracking must not carry serials. Returns an error code, or null when valid.
    /// </summary>
    public static string? CheckReturnSerials(bool requiresSerialNumber, int quantity, IReadOnlyCollection<string> serials)
    {
        if (requiresSerialNumber)
        {
            return serials.Count == quantity && serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() == quantity
                ? null
                : "ERR_RETURN_SERIALS_REQUIRED";
        }
        return serials.Count > 0 ? "ERR_INVALID_RETURN_ITEMS" : null;
    }

    public static List<string> NormalizeSerials(IEnumerable<string>? serials) =>
        (serials ?? Enumerable.Empty<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToList();

    // ------------------------------------------------------------------ shared core

    /// <summary>
    /// Quantity and amount already returned per invoice line (non-rejected returns, pending ones
    /// included because they reserve their quantity). Rows without an invoice line (written before
    /// script 60) are matched to the lines of their product in line order.
    /// </summary>
    public static Dictionary<Guid, (int Quantity, decimal Refund, bool AllLinked)> AllocateReturnedQuantities(
        IReadOnlyList<SalesInvoiceItem> lines,
        IEnumerable<RmaReturnRequest> returns)
    {
        var result = lines.ToDictionary(l => l.Id, _ => (Quantity: 0, Refund: 0m, AllLinked: true));
        var legacy = new List<RmaReturnRequest>();

        foreach (var r in returns)
        {
            if (r.InvoiceItemId.HasValue && result.TryGetValue(r.InvoiceItemId.Value, out var cur))
            {
                result[r.InvoiceItemId.Value] = (cur.Quantity + r.ReturnQuantity, cur.Refund + r.RefundAmount, cur.AllLinked);
            }
            else
            {
                legacy.Add(r);
            }
        }

        foreach (var r in legacy)
        {
            var left = r.ReturnQuantity;
            foreach (var line in lines.Where(l => l.ProductId == r.ProductId))
            {
                if (left <= 0) break;
                var cur = result[line.Id];
                var take = Math.Min(left, line.Quantity - cur.Quantity);
                if (take <= 0) continue;
                var share = r.ReturnQuantity > 0 ? Math.Round(r.RefundAmount * take / r.ReturnQuantity, 2, MidpointRounding.AwayFromZero) : 0m;
                result[line.Id] = (cur.Quantity + take, cur.Refund + share, false);
                left -= take;
            }

            if (left > 0)
            {
                // More was returned than the lines hold: put the excess on the last line of the
                // product so the remaining quantity shows as zero or below and the return is refused.
                var last = lines.LastOrDefault(l => l.ProductId == r.ProductId);
                if (last != null)
                {
                    var cur = result[last.Id];
                    result[last.Id] = (cur.Quantity + left, cur.Refund, false);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Each line's share of the invoice total (after invoice discount and with tax), by line total.
    /// The last line takes the rounding remainder so the shares add up to the invoice total exactly.
    /// </summary>
    private static Dictionary<Guid, decimal> LineNetAmounts(SalesInvoice invoice, IReadOnlyList<SalesInvoiceItem> lines)
    {
        var result = new Dictionary<Guid, decimal>();
        var linesTotal = lines.Sum(l => l.TotalPrice);
        decimal allocated = 0m;
        for (int i = 0; i < lines.Count; i++)
        {
            decimal share;
            if (linesTotal <= 0m)
            {
                share = 0m;
            }
            else if (i == lines.Count - 1)
            {
                share = invoice.TotalAmount - allocated;
            }
            else
            {
                share = Math.Round(invoice.TotalAmount * lines[i].TotalPrice / linesTotal, 2, MidpointRounding.AwayFromZero);
            }
            allocated += share;
            result[lines[i].Id] = share;
        }
        return result;
    }

    /// <summary>
    /// Amount for returning <paramref name="quantity"/> units of a line. The return that completes a
    /// line takes what is left of the line's share, so all returns of a line add up to it exactly.
    /// </summary>
    private static decimal ComputeLineRefund(decimal lineNet, int lineQuantity, (int Quantity, decimal Refund, bool AllLinked) already, int quantity)
    {
        if (lineQuantity <= 0 || lineNet <= 0m) return 0m;
        if (already.AllLinked && already.Quantity + quantity == lineQuantity)
        {
            return lineNet - already.Refund;
        }
        return Math.Round(lineNet * quantity / lineQuantity, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Moves the money of a return. The method of the original invoice decides where it goes:
    /// paid invoices are refunded from the account that received the money, credit invoices
    /// reduce the customer's balance, installment invoices reduce the unpaid contract first.
    /// Throws when the money cannot be moved; the caller's transaction then writes nothing.
    /// </summary>
    private async Task<SalesReturnRefundOutcome> ApplyRefundAsync(
        SalesInvoice invoice,
        decimal amount,
        string rmaNumber,
        Guid referenceId,
        string partyName,
        string actorName)
    {
        if (amount <= 0m) return SalesReturnRefundOutcome.Nothing;

        if (invoice.ReturnedAmount + amount > invoice.TotalAmount)
        {
            throw new SalesReturnException("ERR_RETURN_AMOUNT_EXCEEDS_INVOICE", StatusCodes.Status409Conflict);
        }

        var tenantId = invoice.TenantId
            ?? throw new SalesReturnException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
        var method = SalePaymentMethods.Normalize(invoice.PaymentMethod)
            ?? throw new SalesReturnException("ERR_RETURN_PAYMENT_METHOD_UNKNOWN", StatusCodes.Status422UnprocessableEntity);

        SalesReturnRefundOutcome outcome;
        if (method == SalePaymentMethods.Credit || method == SalePaymentMethods.Installment)
        {
            outcome = await RefundToCustomerAsync(invoice, tenantId, method, amount, rmaNumber, referenceId);
        }
        else
        {
            outcome = await RefundFromTreasuryAsync(invoice, tenantId, method, amount, rmaNumber, partyName, actorName);
        }

        invoice.ReturnedAmount = invoice.ReturnedAmount + amount;
        return outcome;
    }

    private async Task<SalesReturnRefundOutcome> RefundFromTreasuryAsync(
        SalesInvoice invoice,
        Guid tenantId,
        string method,
        decimal amount,
        string rmaNumber,
        string partyName,
        string actorName)
    {
        if (!string.Equals(invoice.PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase))
        {
            // Money was never received (e.g. COD not yet collected): there is nothing to refund.
            throw new SalesReturnException("ERR_RETURN_INVOICE_UNPAID", StatusCodes.Status409Conflict);
        }

        CashBox account;
        if (invoice.TreasuryAccountId.HasValue && invoice.TreasuryAccountId.Value != Guid.Empty)
        {
            account = await _context.CashBoxes
                .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {invoice.TreasuryAccountId.Value} AND tenant_id = {tenantId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_NOT_FOUND", StatusCodes.Status404NotFound);
            if (!account.IsActive)
            {
                throw new PaymentAccountException("ERR_PAYMENT_ACCOUNT_INACTIVE", StatusCodes.Status422UnprocessableEntity);
            }
        }
        else
        {
            // Invoices written before payment accounts were linked carry no account: use the one
            // the branch has configured for the invoice's method. Never another account.
            if (!invoice.BranchId.HasValue || method == SalePaymentMethods.Cod)
            {
                throw new PaymentAccountException("ERR_PAYMENT_METHOD_ACCOUNT_NOT_CONFIGURED", StatusCodes.Status422UnprocessableEntity);
            }
            account = await _paymentAccounts.ResolveAndLockAsync(tenantId, invoice.BranchId.Value, method);
        }

        if (account.CurrentBalance < amount)
        {
            throw new SalesReturnException("ERR_INSUFFICIENT_TREASURY_BALANCE", StatusCodes.Status422UnprocessableEntity);
        }

        account.CurrentBalance = Math.Round(account.CurrentBalance - amount, 4, MidpointRounding.AwayFromZero);
        account.UpdatedAt = DateTime.UtcNow;

        _context.TreasuryTransactions.Add(new TreasuryTransaction
        {
            TenantId = tenantId,
            BranchId = invoice.BranchId ?? account.BranchId,
            CashBoxId = account.Id,
            CustomerId = invoice.CustomerId,
            TransactionType = "PAYMENT",
            Amount = amount,
            BalanceAfter = account.CurrentBalance,
            ReferenceNumber = rmaNumber,
            PartyName = partyName,
            VoucherDate = DateTimeOffset.UtcNow,
            Notes = $"استرداد مرتجع مبيعات {invoice.InvoiceNumber} ({rmaNumber})",
            CreatedBy = actorName,
            CreatedAt = DateTimeOffset.UtcNow
        });

        return new SalesReturnRefundOutcome("TREASURY", account.Id, account.Name);
    }

    private async Task<SalesReturnRefundOutcome> RefundToCustomerAsync(
        SalesInvoice invoice,
        Guid tenantId,
        string method,
        decimal amount,
        string rmaNumber,
        Guid referenceId)
    {
        if (!invoice.CustomerId.HasValue || invoice.CustomerId.Value == Guid.Empty)
        {
            throw new SalesReturnException("ERR_RETURN_CUSTOMER_MISSING", StatusCodes.Status409Conflict);
        }

        var customer = await _context.Customers
            .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {invoice.CustomerId.Value} AND tenant_id = {tenantId} FOR UPDATE")
            .FirstOrDefaultAsync()
            ?? throw new SalesReturnException("ERR_RETURN_CUSTOMER_MISSING", StatusCodes.Status409Conflict);

        var target = "CUSTOMER_ACCOUNT";
        if (method == SalePaymentMethods.Installment)
        {
            target = "INSTALLMENT_CONTRACT";
            await ReduceInstallmentContractAsync(invoice, tenantId, amount, rmaNumber);
        }

        // The balance may go below zero: that is a credit the shop owes the customer. It is not
        // clamped, and no cash leaves the till for it here.
        customer.CurrentBalance = Math.Round(customer.CurrentBalance - amount, 4, MidpointRounding.AwayFromZero);
        customer.UpdatedAt = DateTime.UtcNow;

        _context.CustomerLedgers.Add(new CustomerLedger
        {
            TenantId = tenantId,
            CustomerId = customer.Id,
            TransactionType = CustomerLedgerTransactionTypes.CreditNote,
            ReferenceId = referenceId,
            ReferenceNumber = rmaNumber,
            Debit = 0m,
            Credit = amount,
            RunningBalance = customer.CurrentBalance,
            Notes = $"مرتجع مبيعات فاتورة {invoice.InvoiceNumber} — {rmaNumber}",
            CreatedAt = DateTime.UtcNow
        });

        return new SalesReturnRefundOutcome(target, null, customer.Name);
    }

    /// <summary>
    /// Takes the returned amount off the unpaid part of the contract, starting with the last
    /// installments. Any amount above what is still unpaid stays as customer credit.
    /// </summary>
    private async Task ReduceInstallmentContractAsync(SalesInvoice invoice, Guid tenantId, decimal amount, string rmaNumber)
    {
        var contract = await _context.InstallmentContracts
            .FromSqlInterpolated($@"SELECT * FROM installment_contracts WHERE invoice_id = {invoice.Id} AND tenant_id = {tenantId} FOR UPDATE")
            .FirstOrDefaultAsync()
            ?? throw new SalesReturnException("ERR_INSTALLMENT_CONTRACT_NOT_FOUND", StatusCodes.Status409Conflict);

        var applied = Math.Min(amount, contract.RemainingAmount);
        if (applied <= 0m) return;

        var schedules = await _context.InstallmentScheduleItems
            .Where(s => s.ContractId == contract.Id)
            .OrderByDescending(s => s.InstallmentNumber)
            .ToListAsync();

        var left = applied;
        foreach (var item in schedules)
        {
            if (left <= 0m) break;
            var unpaid = item.Amount - item.PaidAmount;
            if (unpaid <= 0m) continue;

            var cut = Math.Min(unpaid, left);
            item.Amount = Math.Round(item.Amount - cut, 4, MidpointRounding.AwayFromZero);
            left -= cut;
            item.Notes = string.IsNullOrWhiteSpace(item.Notes)
                ? $"خُفّض بالمرتجع {rmaNumber}"
                : $"{item.Notes} | خُفّض بالمرتجع {rmaNumber}";
            if (item.Amount <= item.PaidAmount)
            {
                item.Status = InstallmentScheduleStatus.Paid;
            }
        }

        if (left > 0m)
        {
            // The schedule holds less than the contract says is unpaid: the two disagree and
            // neither can be trusted to absorb the return.
            throw new SalesReturnException("ERR_INSTALLMENT_SCHEDULE_MISMATCH", StatusCodes.Status409Conflict);
        }

        contract.RemainingAmount = Math.Round(contract.RemainingAmount - applied, 4, MidpointRounding.AwayFromZero);
        contract.UpdatedAt = DateTime.UtcNow;
        if (contract.RemainingAmount == 0m)
        {
            contract.Status = InstallmentContractStatus.Completed;
            invoice.PaymentStatus = "PAID";
        }
    }

    private static void UpdateReturnStatus(SalesInvoice invoice, IEnumerable<RmaReturnRequest> existingReturns, int newlyAppliedQuantity)
    {
        // An inspected return was refunded even when its stock went to quarantine (SENT_TO_MAINTENANCE);
        // a return created directly as SENT_TO_MAINTENANCE is a repair, not a refund, and is not counted.
        var appliedBefore = existingReturns
            .Where(r => AppliedDecisions.Contains(r.Decision) || r.InspectedAt.HasValue)
            .Sum(r => r.ReturnQuantity);
        var totalApplied = appliedBefore + newlyAppliedQuantity;
        var totalSold = invoice.Items.Sum(i => i.Quantity);
        if (totalApplied <= 0) return;
        invoice.ReturnStatus = totalApplied >= totalSold ? "FULL_RETURN" : "PARTIAL_RETURN";
    }

    /// <summary>
    /// Locks the invoice row for the rest of the transaction, then loads it. Every return on an
    /// invoice takes this lock first, so two returns cannot both pass the quantity check.
    /// </summary>
    private async Task<SalesInvoice?> LockAndLoadInvoiceAsync(Guid invoiceId)
    {
        await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_invoices WHERE id = {invoiceId} FOR UPDATE");
        return await _context.SalesInvoices
            .Include(i => i.Items)
                .ThenInclude(it => it.Product)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
    }

    private static void EnsureInvoiceReturnable(SalesInvoice invoice)
    {
        if (string.Equals(invoice.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
        {
            throw new SalesReturnException("ERR_INVOICE_ALREADY_CANCELLED", StatusCodes.Status409Conflict);
        }

        // A warehouse-dispatch invoice is cancelled, not returned, until the warehouse has fulfilled it.
        if (string.Equals(invoice.DispenseMode, "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(invoice.FulfillmentStatus, "FULFILLED", StringComparison.OrdinalIgnoreCase))
        {
            throw new SalesReturnException("ERR_CANNOT_RETURN_UNDISPATCHED_INVOICE", StatusCodes.Status409Conflict);
        }

        // A dispatch order that has not left the warehouse holds reserved stock, not sold stock.
        if (string.Equals(invoice.FulfillmentStatus, "PENDING_DISPATCH", StringComparison.OrdinalIgnoreCase))
        {
            throw new SalesReturnException("ERR_RETURN_INVOICE_NOT_FULFILLED", StatusCodes.Status409Conflict);
        }
    }

    private static List<SalesInvoiceItem> OrderedLines(SalesInvoice invoice) =>
        invoice.Items.OrderBy(i => i.Id).ToList();

    /// <summary>
    /// The invoice line a return refers to: by line id when given, otherwise by product (or SKU)
    /// when the product is on exactly one line.
    /// </summary>
    private static SalesInvoiceItem ResolveLine(IReadOnlyList<SalesInvoiceItem> lines, Guid? invoiceItemId, Guid productId, string? sku)
    {
        if (invoiceItemId.HasValue && invoiceItemId.Value != Guid.Empty)
        {
            return lines.FirstOrDefault(l => l.Id == invoiceItemId.Value)
                ?? throw new SalesReturnException("ERR_INVOICE_ITEM_NOT_FOUND", StatusCodes.Status400BadRequest);
        }

        var matches = lines
            .Where(l => (productId != Guid.Empty && l.ProductId == productId)
                     || (!string.IsNullOrWhiteSpace(sku) && l.Product?.Sku == sku))
            .ToList();

        return matches.Count switch
        {
            0 => throw new SalesReturnException("ERR_PRODUCT_NOT_IN_INVOICE", StatusCodes.Status400BadRequest),
            1 => matches[0],
            _ => throw new SalesReturnException("ERR_RETURN_LINE_AMBIGUOUS", StatusCodes.Status400BadRequest)
        };
    }

    private Task<List<RmaReturnRequest>> LoadExistingReturnsAsync(SalesInvoice invoice, Guid? excludeRmaId) =>
        _context.RmaReturnRequests
            .AsNoTracking()
            .Where(r => (r.InvoiceId == invoice.Id || r.InvoiceNumber == invoice.InvoiceNumber)
                        && r.Decision != "REJECTED"
                        && (!excludeRmaId.HasValue || r.Id != excludeRmaId.Value))
            .ToListAsync();

    private async Task<Product> LoadProductWithBundleAsync(Guid productId) =>
        await _context.Products
            .Include(p => p.BundleComponents)
                .ThenInclude(bc => bc.ComponentProduct)
            .FirstOrDefaultAsync(p => p.Id == productId)
        ?? throw new SalesReturnException("ERR_PRODUCT_NOT_FOUND", StatusCodes.Status404NotFound);

    private async Task<string> BaseCurrencyAsync(Guid tenantId)
    {
        var currency = await _context.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Currency)
            .FirstOrDefaultAsync();
        return string.IsNullOrWhiteSpace(currency)
            ? throw new SalesReturnException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized)
            : currency.Trim().ToUpperInvariant();
    }

    private async Task<(Guid Id, Guid? BranchId)?> FindInvoiceRefAsync(string invoiceId)
    {
        var query = _context.SalesInvoices.AsNoTracking();
        if (Guid.TryParse(invoiceId, out var idGuid))
        {
            var byGuid = await query.Where(i => i.Id == idGuid).Select(i => new { i.Id, i.BranchId }).FirstOrDefaultAsync();
            if (byGuid != null) return (byGuid.Id, byGuid.BranchId);
        }

        var byNumber = await query.Where(i => i.InvoiceNumber == invoiceId).Select(i => new { i.Id, i.BranchId }).FirstOrDefaultAsync();
        return byNumber == null ? null : (byNumber.Id, byNumber.BranchId);
    }

    private async Task<(int Status, string Code, string Domain)?> CheckBranchAccessAsync(Guid? branchId)
    {
        if (_branchContext == null || !branchId.HasValue) return null;
        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false);
        return branchAccess.Success
            ? null
            : (branchAccess.HttpStatusCode, branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH");
    }

    /// <summary>
    /// The warehouse the user chose, else the warehouse the line was sold from. Never another one.
    /// </summary>
    private async Task<Models.Warehouse?> ResolveTargetWarehouseAsync(Guid? requestedWarehouseId, Guid? lineWarehouseId)
    {
        var id = requestedWarehouseId.HasValue && requestedWarehouseId.Value != Guid.Empty
            ? requestedWarehouseId.Value
            : lineWarehouseId ?? Guid.Empty;
        if (id == Guid.Empty) return null;
        return await _context.Warehouses.FirstOrDefaultAsync(w => w.Id == id && w.IsActive);
    }

    private static SalesReturnOperationResult RmaFailure(int status, string code, string message, string domain = "SALES") => new()
    {
        Success = false,
        StatusCode = status,
        ErrorCode = code,
        Domain = domain,
        Message = message
    };

    private static StructuredReturnOperationResult StructuredFailure(int status, string code, string domain = "SALES") => new()
    {
        Success = false,
        StatusCode = status,
        ErrorCode = code,
        Domain = domain
    };

    private async Task ApplyAtomicRestockAsync(
        RmaReturnRequest rmaRecord,
        Models.Warehouse targetWarehouse,
        List<(Product Product, int Quantity, bool FromBundle)> physicalRestockPlan,
        decimal originalUnitCost,
        string actorName)
    {
        var now = DateTime.UtcNow;

        var stockMovement = new StockMovement
        {
            MovementNumber = $"MOV-{rmaRecord.RmaNumber}",
            BranchId = rmaRecord.BranchId ?? targetWarehouse.BranchId,
            MovementType = "SalesReturn",
            FromWarehouseId = null,
            ToWarehouseId = targetWarehouse.Id,
            ReferenceNumber = rmaRecord.RmaNumber,
            Notes = $"إرجاع مبيعات للمستودع ({targetWarehouse.Name}) | ReturnId: {rmaRecord.Id} | Invoice: {rmaRecord.InvoiceNumber}",
            CreatedBy = actorName,
            MovementDate = now,
            Items = new List<StockMovementItem>()
        };

        var effectiveTenantId = rmaRecord.TenantId ?? targetWarehouse.TenantId ?? _context.CurrentTenantId ?? Guid.Empty;

        foreach (var (physProduct, qty, fromBundle) in physicalRestockPlan)
        {
            Guid? restoredBatchId = rmaRecord.BatchId;
            int sellableRestored = qty;

            if (_batchService != null && physProduct.HasExpiryDate && effectiveTenantId != Guid.Empty)
            {
                var batchOutcome = await _batchService.HandleSalesReturnBatchInTransactionAsync(
                    effectiveTenantId,
                    targetWarehouse.Id,
                    rmaRecord.InvoiceId,
                    physProduct,
                    qty,
                    0,
                    rmaRecord.BatchId,
                    rmaRecord.Id,
                    rmaRecord.RmaNumber,
                    rmaRecord.ReturnReason,
                    actorName);
                restoredBatchId = batchOutcome.RestoredBatchId;
                sellableRestored = batchOutcome.SellableRestoredQty;
            }

            if (sellableRestored > 0)
            {
                var warehouseStock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock WHERE warehouse_id = {targetWarehouse.Id} AND product_id = {physProduct.Id} FOR UPDATE")
                    .FirstOrDefaultAsync();

                // Weighted-average costing: a returned item comes back at the cost recorded on the
                // invoice line, which moves the average. Bundle components have no cost of their own
                // on the invoice (and old lines may have none), so they come back at the current
                // average, which leaves it unchanged.
                var restockUnitCost = physProduct.CostPrice;
                if (!fromBundle && originalUnitCost > 0m)
                {
                    if (effectiveTenantId == Guid.Empty)
                    {
                        throw new SalesReturnException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
                    }
                    try
                    {
                        await _costService.ApplyInboundAsync(effectiveTenantId, physProduct.Id, sellableRestored, originalUnitCost);
                    }
                    catch (InventoryCostException ex)
                    {
                        throw new SalesReturnException(ex.ErrorCode, ex.StatusCode);
                    }
                    restockUnitCost = originalUnitCost;
                }

                if (warehouseStock == null)
                {
                    warehouseStock = new WarehouseStock
                    {
                        WarehouseId = targetWarehouse.Id,
                        ProductId = physProduct.Id,
                        Quantity = sellableRestored,
                        ReservedQuantity = 0,
                        ShelfLocation = "A-01",
                        LastCountedAt = now
                    };
                    _context.WarehouseStocks.Add(warehouseStock);
                }
                else
                {
                    warehouseStock.Quantity += sellableRestored;
                    warehouseStock.LastCountedAt = now;
                }

                stockMovement.Items.Add(new StockMovementItem
                {
                    ProductId = physProduct.Id,
                    BatchId = restoredBatchId,
                    Quantity = sellableRestored,
                    UnitCost = restockUnitCost
                });

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = physProduct.Id,
                    WarehouseId = targetWarehouse.Id,
                    QuantityChange = sellableRestored,
                    TransactionType = "SalesReturn",
                    Reason = fromBundle
                        ? $"إرجاع مكون حزمة ({rmaRecord.ProductName}) — RMA {rmaRecord.RmaNumber} (ReturnId: {rmaRecord.Id})"
                        : $"إرجاع مبيعات فاتورة {rmaRecord.InvoiceNumber} — RMA {rmaRecord.RmaNumber} (ReturnId: {rmaRecord.Id})",
                    ReferenceUserId = actorName,
                    Notes = rmaRecord.ReturnReason,
                    CreatedAt = now
                });
            }
        }

        if (stockMovement.Items.Count > 0)
        {
            _context.StockMovements.Add(stockMovement);
        }

        // Restore Serial / IMEI status back from Sold to InStock when present
        if (!string.IsNullOrWhiteSpace(rmaRecord.SerialNumber))
        {
            var normalizedSerial = rmaRecord.SerialNumber.Trim().ToLowerInvariant();
            var serialRecord = await _context.ProductSerials
                .FirstOrDefaultAsync(ps =>
                    ps.SerialNumber.ToLower() == normalizedSerial &&
                    (ps.ProductId == rmaRecord.ProductId || physicalRestockPlan.Select(x => x.Product.Id).Contains(ps.ProductId)));

            if (serialRecord != null)
            {
                serialRecord.Status = "Returned";
                serialRecord.WarehouseId = targetWarehouse.Id;
                serialRecord.WarrantyStartDate = null;
                serialRecord.WarrantyEndDate = null;
                serialRecord.UpdatedAt = now;
                serialRecord.Notes = string.IsNullOrWhiteSpace(serialRecord.Notes)
                    ? $"RMA {rmaRecord.RmaNumber}"
                    : $"{serialRecord.Notes} | RMA {rmaRecord.RmaNumber}";
            }
        }

        rmaRecord.RestockedAt = now;
        rmaRecord.RestockedBy = actorName;
    }

    private static List<(Product Product, int Quantity, bool FromBundle)> BuildPhysicalRestockPlan(
        Product product,
        int returnQuantity)
    {
        var result = new List<(Product Product, int Quantity, bool FromBundle)>();

        if (product.IsBundle && product.BundleComponents.Count > 0)
        {
            foreach (var comp in product.BundleComponents)
            {
                if (comp.ComponentProduct == null) continue;
                var compQty = (int)Math.Ceiling(comp.Quantity * returnQuantity);
                if (compQty > 0)
                {
                    result.Add((comp.ComponentProduct, compQty, true));
                }
            }
        }

        if (result.Count == 0)
        {
            result.Add((product, returnQuantity, false));
        }

        return result
            .GroupBy(x => x.Product.Id)
            .Select(g => (g.First().Product, g.Sum(x => x.Quantity), g.Any(x => x.FromBundle)))
            .ToList();
    }

    private async Task<List<(string Key, string Token)>?> AcquireItemLocksAsync(IEnumerable<Guid> productIds)
    {
        var acquired = new List<(string Key, string Token)>();
        if (_redisDb == null) return acquired;

        foreach (var itemId in productIds.Distinct().OrderBy(id => id))
        {
            var lockKey = $"lock:item:{itemId}";
            var token = Guid.NewGuid().ToString("N");
            bool taken = false;

            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (await _redisDb.LockTakeAsync(lockKey, token, TimeSpan.FromSeconds(15)))
                {
                    taken = true;
                    acquired.Add((lockKey, token));
                    break;
                }
                await Task.Delay(50);
            }

            if (!taken)
            {
                await ReleaseItemLocksAsync(acquired);
                return null;
            }
        }

        return acquired;
    }

    private async Task ReleaseItemLocksAsync(IEnumerable<(string Key, string Token)>? locks)
    {
        if (_redisDb == null || locks == null) return;
        foreach (var (key, token) in locks)
        {
            try
            {
                await _redisDb.LockReleaseAsync(key, token);
            }
            catch
            {
                // Ignore lock expiration cleanup failures
            }
        }
    }

    private async Task InvalidateRedisStockCacheAsync(Guid warehouseId, IEnumerable<Product> touchedProducts)
    {
        if (_redisDb == null) return;

        try
        {
            var keysToDelete = new List<RedisKey>
            {
                $"warehouse:stock:{warehouseId}",
                "pos:products",
                "pos:products:all",
                "inventory:products"
            };

            foreach (var prod in touchedProducts.DistinctBy(p => p.Id))
            {
                keysToDelete.Add($"product:id:{prod.Id}");
                keysToDelete.Add($"warehouse:stock:{warehouseId}:{prod.Id}");
                if (!string.IsNullOrWhiteSpace(prod.Barcode))
                {
                    keysToDelete.Add($"product:barcode:{prod.Barcode}");
                }
                if (!string.IsNullOrWhiteSpace(prod.Sku))
                {
                    keysToDelete.Add($"product:sku:{prod.Sku}");
                }
            }

            await _redisDb.KeyDeleteAsync(keysToDelete.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal Redis cache invalidation failure after RMA restock");
        }
    }

    private static decimal CalculateReturnedUnitCost(Product returnedProduct, SalesInvoiceItem invoiceItem)
    {
        if (returnedProduct.IsBundle && returnedProduct.BundleComponents.Count > 0)
        {
            return returnedProduct.BundleComponents.Sum(bc => (bc.ComponentProduct?.CostPrice ?? 0m) * bc.Quantity);
        }
        return invoiceItem.UnitCostPrice > 0m ? invoiceItem.UnitCostPrice : returnedProduct.CostPrice;
    }

    private static RmaReturnResponseDto MapToDto(RmaReturnRequest r, int remainingQty, string? warehouseName, decimal reversedPoints = 0m)
    {
        return new RmaReturnResponseDto
        {
            RmaId = r.Id,
            RmaNumber = r.RmaNumber,
            InvoiceNumber = r.InvoiceNumber,
            ProductId = r.ProductId,
            ProductName = r.ProductName,
            Sku = r.Sku,
            SerialNumber = r.SerialNumber,
            CustomerName = r.CustomerName,
            CustomerPhone = r.CustomerPhone,
            ReturnQuantity = r.ReturnQuantity,
            RefundAmount = r.RefundAmount,
            Currency = r.Currency,
            WarrantyStatus = r.WarrantyStatus,
            Decision = r.Decision,
            WarehouseId = r.WarehouseId,
            WarehouseName = warehouseName ?? r.Warehouse?.Name,
            IsRestocked = r.Decision == "APPROVED_RESTOCKED" && r.RestockedAt.HasValue,
            RestockedAt = r.RestockedAt,
            RestockedBy = r.RestockedBy,
            ReturnReason = r.ReturnReason,
            ConditionGrade = r.ConditionGrade,
            SellableQuantity = r.SellableQuantity,
            DamagedQuantity = r.DamagedQuantity,
            InspectionNotes = r.InspectionNotes,
            InspectedAt = r.InspectedAt,
            InspectedBy = r.InspectedBy,
            RemainingReturnableQty = Math.Max(0, remainingQty),
            LoyaltyPointsReversed = reversedPoints,
            CreatedAt = r.CreatedAt
        };
    }
}
