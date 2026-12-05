using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services.Delivery;

namespace ERP.Warehouse.Api.Services;

public sealed record DeliveryOperationResult<T>(
    bool Success,
    int StatusCode,
    string? ErrorCode,
    string? Message,
    T? Data)
{
    public static DeliveryOperationResult<T> Ok(T data, int statusCode = 200)
        => new(true, statusCode, null, null, data);

    public static DeliveryOperationResult<T> Fail(string errorCode, string? message = null, int statusCode = 400)
        => new(false, statusCode, errorCode, message, default);
}

public interface IDeliveryService
{
    Task<DeliveryOperationResult<DeliveryOverviewResponseDto>> GetOverviewAsync(
        Guid currentUserId,
        bool canViewAll,
        string? statusFilter = null,
        string? deliveryMode = null,
        Guid? driverUserId = null,
        string? search = null,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<DeliveryShipmentDto>> GetShipmentByIdAsync(
        Guid shipmentId,
        Guid currentUserId,
        bool canViewAll,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<DeliveryShipmentDto>> CreateShipmentAsync(
        CreateDeliveryShipmentRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default);

    Task<DeliveryShipment> CreateShipmentForInvoiceInTransactionAsync(
        SalesInvoice invoice,
        IReadOnlyList<SalesInvoiceItem> invoiceItems,
        CreateDeliveryInfoForInvoiceDto deliveryInfo,
        Guid tenantId,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<DeliveryShipmentDto>> AssignShipmentAsync(
        Guid shipmentId,
        AssignDeliveryRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<DeliveryShipmentDto>> UpdateStatusAsync(
        Guid shipmentId,
        UpdateDeliveryStatusRequestDto request,
        Guid actorUserId,
        string actorName,
        bool canViewAll,
        bool canReturnStock,
        string source = DeliveryStatusSources.Staff,
        string? providerEventId = null,
        string? rawPayloadJson = null,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<DriverCodSettlementDto>> SettleDriverCodAsync(
        SettleDriverCodRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default);

    Task<DeliveryOperationResult<List<DriverSummaryDto>>> GetDriversSummaryAsync(CancellationToken ct = default);
    Task<DeliveryOperationResult<List<DriverCodSettlementDto>>> GetSettlementsAsync(Guid? driverUserId = null, CancellationToken ct = default);
    Task<DeliveryOperationResult<List<DeliveryProviderDto>>> GetProvidersAsync(CancellationToken ct = default);
    Task<DeliveryOperationResult<DeliveryProviderDto>> UpsertProviderAsync(UpsertDeliveryProviderRequestDto request, CancellationToken ct = default);

    Task<DeliveryOperationResult<DeliveryShipmentDto>> ProcessWebhookAsync(
        string providerCode,
        DeliveryWebhookPayloadDto payload,
        string? providedSecretHeader,
        string rawBodyJson,
        CancellationToken ct = default);

    Task DispatchExternalShipmentPostCommitAsync(Guid shipmentId, CancellationToken ct = default);
}

public sealed class DeliveryService : IDeliveryService
{
    private readonly AppDbContext _context;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IDeliveryProviderAdapterFactory _adapterFactory;
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<DeliveryService> _logger;
    private readonly IInventoryCostService _costService;

    private static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedTransitions =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [DeliveryStatuses.PendingPreparation] = new(StringComparer.Ordinal)
            {
                DeliveryStatuses.Dispatched,
                DeliveryStatuses.DeliveredCollected,
                DeliveryStatuses.Postponed,
                DeliveryStatuses.Returned
            },
            [DeliveryStatuses.Dispatched] = new(StringComparer.Ordinal)
            {
                DeliveryStatuses.DeliveredCollected,
                DeliveryStatuses.Postponed,
                DeliveryStatuses.Returned
            },
            [DeliveryStatuses.Postponed] = new(StringComparer.Ordinal)
            {
                DeliveryStatuses.Dispatched,
                DeliveryStatuses.DeliveredCollected,
                DeliveryStatuses.Returned
            }
        };

    public DeliveryService(
        AppDbContext context,
        ITenantSequenceGenerator sequenceGenerator,
        IDeliveryProviderAdapterFactory adapterFactory,
        ILogger<DeliveryService> logger,
        IInventoryCostService costService,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _sequenceGenerator = sequenceGenerator;
        _adapterFactory = adapterFactory;
        _logger = logger;
        _costService = costService;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _redis = redis;
    }

    public async Task<DeliveryOperationResult<DeliveryOverviewResponseDto>> GetOverviewAsync(
        Guid currentUserId,
        bool canViewAll,
        string? statusFilter = null,
        string? deliveryMode = null,
        Guid? driverUserId = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var baseQuery = _context.DeliveryShipments
            .AsNoTracking()
            .Include(s => s.Warehouse)
            .Include(s => s.Provider)
            .Include(s => s.Items)
            .Include(s => s.StatusLogs)
            .AsQueryable();

        if (!canViewAll)
        {
            baseQuery = baseQuery.Where(s => s.DriverUserId == currentUserId);
        }
        else if (driverUserId.HasValue && driverUserId.Value != Guid.Empty)
        {
            baseQuery = baseQuery.Where(s => s.DriverUserId == driverUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(deliveryMode) && !string.Equals(deliveryMode, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var modeNorm = deliveryMode.Trim().ToUpperInvariant();
            baseQuery = baseQuery.Where(s => s.DeliveryMode == modeNorm);
        }

        var allScopedRows = await baseQuery
            .OrderByDescending(s => s.CreatedAtUtc)
            .Take(250)
            .ToListAsync(ct);

        var filtered = allScopedRows.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(statusFilter) && !string.Equals(statusFilter, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var stNorm = statusFilter.Trim().ToLowerInvariant();
            filtered = filtered.Where(s => s.Status == stNorm);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = DigitNormalizer.ToLatinDigits(search).Trim().ToLowerInvariant();
            filtered = filtered.Where(s =>
                s.ShipmentNumber.ToLowerInvariant().Contains(q) ||
                (s.InvoiceNumber != null && s.InvoiceNumber.ToLowerInvariant().Contains(q)) ||
                (s.ExternalTrackingNumber != null && s.ExternalTrackingNumber.ToLowerInvariant().Contains(q)) ||
                s.CustomerName.ToLowerInvariant().Contains(q) ||
                s.PrimaryPhone.ToLowerInvariant().Contains(q) ||
                (s.DriverName != null && s.DriverName.ToLowerInvariant().Contains(q)));
        }

        var pendingCod = allScopedRows
            .Where(s => s.Status is DeliveryStatuses.PendingPreparation or DeliveryStatuses.Dispatched or DeliveryStatuses.Postponed)
            .Sum(s => s.CodAmount);

        var unsettledDriverCod = allScopedRows
            .Where(s => s.Status == DeliveryStatuses.DeliveredCollected && !s.CodSettled)
            .Sum(s => s.CodCollectedAmount > 0m ? s.CodCollectedAmount : s.CodAmount);

        var overview = new DeliveryOverviewResponseDto
        {
            IsDriverView = !canViewAll,
            PendingCount = allScopedRows.Count(s => s.Status == DeliveryStatuses.PendingPreparation),
            DispatchedCount = allScopedRows.Count(s => s.Status == DeliveryStatuses.Dispatched),
            DeliveredCollectedCount = allScopedRows.Count(s => s.Status == DeliveryStatuses.DeliveredCollected),
            PostponedCount = allScopedRows.Count(s => s.Status == DeliveryStatuses.Postponed),
            ReturnedCount = allScopedRows.Count(s => s.Status == DeliveryStatuses.Returned),
            PendingCodTotal = Math.Round(pendingCod, 4, MidpointRounding.AwayFromZero),
            UnsettledDriverCodTotal = Math.Round(unsettledDriverCod, 4, MidpointRounding.AwayFromZero),
            Shipments = filtered.Select(MapToDto).ToList()
        };

        return DeliveryOperationResult<DeliveryOverviewResponseDto>.Ok(overview);
    }

    public async Task<DeliveryOperationResult<DeliveryShipmentDto>> GetShipmentByIdAsync(
        Guid shipmentId,
        Guid currentUserId,
        bool canViewAll,
        CancellationToken ct = default)
    {
        var shipment = await _context.DeliveryShipments
            .AsNoTracking()
            .Include(s => s.Warehouse)
            .Include(s => s.Provider)
            .Include(s => s.Items)
            .Include(s => s.StatusLogs)
            .FirstOrDefaultAsync(s => s.Id == shipmentId, ct);

        if (shipment == null)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_FOUND", null, 404);
        }

        if (!canViewAll && shipment.DriverUserId != currentUserId)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_ASSIGNED_TO_DRIVER", null, 403);
        }

        return DeliveryOperationResult<DeliveryShipmentDto>.Ok(MapToDto(shipment));
    }

    public async Task<DeliveryOperationResult<DeliveryShipmentDto>> CreateShipmentAsync(
        CreateDeliveryShipmentRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var validationErr = ValidateShipmentFields(
            request.CustomerName,
            request.PrimaryPhone,
            request.Governorate,
            request.Address,
            request.DeliveryFee,
            request.FeeBearer,
            request.DeliveryMode);
        if (validationErr != null)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail(validationErr, null, 400);
        }

        SalesInvoice? linkedInvoice = null;
        if (request.SalesInvoiceId.HasValue && request.SalesInvoiceId.Value != Guid.Empty)
        {
            linkedInvoice = await _context.SalesInvoices
                .Include(i => i.Items)
                .ThenInclude(it => it.Product)
                .FirstOrDefaultAsync(i => i.Id == request.SalesInvoiceId.Value && i.TenantId == tenantId.Value, ct);
            if (linkedInvoice == null)
            {
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVOICE_NOT_FOUND", null, 404);
            }

            var existingForInvoice = await _context.DeliveryShipments
                .AnyAsync(s => s.SalesInvoiceId == linkedInvoice.Id && s.TenantId == tenantId.Value, ct);
            if (existingForInvoice)
            {
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_ALREADY_EXISTS_FOR_INVOICE", null, 409);
            }
        }

        var warehouseId = request.WarehouseId ?? linkedInvoice?.WarehouseId ?? Guid.Empty;
        if (warehouseId == Guid.Empty)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", null, 400);
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == warehouseId && w.TenantId == tenantId.Value && w.IsActive, ct);
        if (warehouse == null)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", null, 404);
        }

        var useTx = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
        await using var tx = useTx ? await _context.Database.BeginTransactionAsync(ct) : null;

        try
        {
            var deliveryInfo = new CreateDeliveryInfoForInvoiceDto
            {
                DeliveryMode = request.DeliveryMode,
                DriverUserId = request.DriverUserId,
                ProviderId = request.ProviderId,
                ReturnWarehouseId = request.ReturnWarehouseId,
                CustomerName = request.CustomerName,
                PrimaryPhone = request.PrimaryPhone,
                SecondaryPhone = request.SecondaryPhone,
                Governorate = request.Governorate,
                District = request.District,
                Address = request.Address,
                NearestLandmark = request.NearestLandmark,
                DeliveryNotes = request.DeliveryNotes,
                DeliveryFee = request.DeliveryFee,
                FeeBearer = request.FeeBearer,
                CodAmountOverride = request.CodAmount
            };

            DeliveryShipment shipment;
            if (linkedInvoice != null)
            {
                shipment = await CreateShipmentForInvoiceInTransactionAsync(
                    linkedInvoice,
                    linkedInvoice.Items.ToList(),
                    deliveryInfo,
                    tenantId.Value,
                    actorUserId,
                    actorName,
                    ct);
            }
            else
            {
                shipment = await BuildAndStageStandaloneShipmentAsync(
                    request,
                    warehouse,
                    tenantId.Value,
                    actorUserId,
                    actorName,
                    ct);
            }

            await _context.SaveChangesAsync(ct);
            if (tx != null)
            {
                await tx.CommitAsync(ct);
            }

            if (shipment.DeliveryMode == DeliveryModes.ExternalProvider && shipment.ProviderId.HasValue)
            {
                await DispatchExternalShipmentPostCommitAsync(shipment.Id, ct);
            }

            await PublishDeliveryRealtimeAsync(tenantId.Value, shipment.Id);
            var reloaded = await GetShipmentByIdAsync(shipment.Id, actorUserId, canViewAll: true, ct);
            return reloaded.Success
                ? DeliveryOperationResult<DeliveryShipmentDto>.Ok(reloaded.Data!, 201)
                : DeliveryOperationResult<DeliveryShipmentDto>.Ok(MapToDto(shipment), 201);
        }
        catch (ApplicationException appEx)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail(appEx.Message, null, 400);
        }
        catch (Exception ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed creating delivery shipment");
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_CREATE_FAILED", null, 500);
        }
    }

    public async Task<DeliveryShipment> CreateShipmentForInvoiceInTransactionAsync(
        SalesInvoice invoice,
        IReadOnlyList<SalesInvoiceItem> invoiceItems,
        CreateDeliveryInfoForInvoiceDto deliveryInfo,
        Guid tenantId,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default)
    {
        var customerName = string.IsNullOrWhiteSpace(deliveryInfo.CustomerName)
            ? (invoice.CustomerName ?? "عميل توصيل")
            : deliveryInfo.CustomerName.Trim();

        var validationErr = ValidateShipmentFields(
            customerName,
            deliveryInfo.PrimaryPhone,
            deliveryInfo.Governorate,
            deliveryInfo.Address,
            deliveryInfo.DeliveryFee,
            deliveryInfo.FeeBearer,
            deliveryInfo.DeliveryMode);
        if (validationErr != null)
        {
            throw new ApplicationException(validationErr);
        }

        var now = DateTime.UtcNow;
        var modeNorm = deliveryInfo.DeliveryMode.Trim().ToUpperInvariant();
        var bearerNorm = deliveryInfo.FeeBearer.Trim().ToUpperInvariant();
        var cleanFee = Math.Round(deliveryInfo.DeliveryFee, 4, MidpointRounding.AwayFromZero);

        User? assignedDriver = null;
        if (deliveryInfo.DriverUserId.HasValue && deliveryInfo.DriverUserId.Value != Guid.Empty)
        {
            assignedDriver = await _context.Users
                .FirstOrDefaultAsync(u =>
                    u.Id == deliveryInfo.DriverUserId.Value &&
                    u.TenantId == tenantId &&
                    u.IsActive &&
                    u.Role == UserRole.Driver, ct);
            if (assignedDriver == null)
            {
                throw new ApplicationException("ERR_DELIVERY_DRIVER_NOT_FOUND");
            }
        }

        DeliveryProvider? provider = null;
        if (modeNorm == DeliveryModes.ExternalProvider)
        {
            if (!deliveryInfo.ProviderId.HasValue || deliveryInfo.ProviderId.Value == Guid.Empty)
            {
                throw new ApplicationException("ERR_DELIVERY_PROVIDER_REQUIRED");
            }

            provider = await _context.DeliveryProviders
                .FirstOrDefaultAsync(p => p.Id == deliveryInfo.ProviderId.Value && p.TenantId == tenantId && p.IsActive, ct);
            if (provider == null)
            {
                throw new ApplicationException("ERR_DELIVERY_PROVIDER_NOT_FOUND");
            }
        }

        var isUnpaidCod = string.Equals(invoice.PaymentMethod, "COD", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(invoice.PaymentStatus, "UNPAID", StringComparison.OrdinalIgnoreCase);

        decimal expectedCod = CalculateServerCodAmount(
            invoice.TotalAmount,
            isUnpaidCod,
            cleanFee,
            bearerNorm,
            deliveryInfo.CodAmountOverride);

        var shipmentNumber = await NextCodeSafeAsync(tenantId, SequenceEntityType.DeliveryShipment, "DLV-", ct);
        var tenantCurrency = await _context.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Currency)
            .FirstOrDefaultAsync(ct) ?? "IQD";

        var channel = string.Equals(invoice.Source, nameof(InvoiceSource.POS), StringComparison.OrdinalIgnoreCase)
            ? DeliveryChannels.Pos
            : DeliveryChannels.Invoice;

        var shipment = new DeliveryShipment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = invoice.BranchId,
            WarehouseId = invoice.WarehouseId,
            ReturnWarehouseId = deliveryInfo.ReturnWarehouseId ?? invoice.WarehouseId,
            ShipmentNumber = shipmentNumber,
            SalesInvoiceId = invoice.Id,
            InvoiceNumber = invoice.InvoiceNumber,
            SourceChannel = channel,
            SourceOrderReference = invoice.InvoiceNumber,
            DeliveryMode = modeNorm,
            DriverUserId = assignedDriver?.Id,
            DriverName = assignedDriver?.FullName,
            ProviderId = provider?.Id,
            ProviderCode = provider?.Code,
            CustomerId = invoice.CustomerId,
            CustomerName = customerName,
            PrimaryPhone = DigitNormalizer.ToLatinDigits(deliveryInfo.PrimaryPhone).Trim(),
            SecondaryPhone = string.IsNullOrWhiteSpace(deliveryInfo.SecondaryPhone)
                ? null
                : DigitNormalizer.ToLatinDigits(deliveryInfo.SecondaryPhone).Trim(),
            Governorate = deliveryInfo.Governorate.Trim(),
            District = string.IsNullOrWhiteSpace(deliveryInfo.District) ? null : deliveryInfo.District.Trim(),
            Address = deliveryInfo.Address.Trim(),
            NearestLandmark = string.IsNullOrWhiteSpace(deliveryInfo.NearestLandmark) ? null : deliveryInfo.NearestLandmark.Trim(),
            DeliveryNotes = string.IsNullOrWhiteSpace(deliveryInfo.DeliveryNotes) ? null : deliveryInfo.DeliveryNotes.Trim(),
            Currency = string.IsNullOrWhiteSpace(tenantCurrency) ? "IQD" : tenantCurrency,
            ItemsSubtotal = Math.Round(invoice.TotalAmount, 4, MidpointRounding.AwayFromZero),
            DeliveryFee = cleanFee,
            FeeBearer = bearerNorm,
            CodAmount = expectedCod,
            Status = DeliveryStatuses.PendingPreparation,
            CreatedByUserId = actorUserId == Guid.Empty ? null : actorUserId,
            CreatedByName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var productNames = new Dictionary<Guid, (string Name, string Sku)>();
        var productIds = invoiceItems.Select(i => i.ProductId).Distinct().ToList();
        if (productIds.Count > 0)
        {
            productNames = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => (p.Name, p.Sku), ct);
        }

        foreach (var item in invoiceItems)
        {
            var meta = productNames.TryGetValue(item.ProductId, out var m)
                ? m
                : (item.Product?.Name ?? "منتج", item.Product?.Sku ?? string.Empty);

            shipment.Items.Add(new DeliveryShipmentItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ShipmentId = shipment.Id,
                ProductId = item.ProductId,
                ProductName = meta.Item1,
                Sku = string.IsNullOrWhiteSpace(meta.Item2) ? null : meta.Item2,
                Quantity = item.Quantity,
                UnitPrice = Math.Round(item.UnitPrice, 4, MidpointRounding.AwayFromZero),
                LineTotal = Math.Round(item.TotalPrice, 4, MidpointRounding.AwayFromZero)
            });
        }

        shipment.StatusLogs.Add(new DeliveryStatusLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ShipmentId = shipment.Id,
            PreviousStatus = null,
            NewStatus = DeliveryStatuses.PendingPreparation,
            Source = DeliveryStatusSources.Staff,
            ActorUserId = actorUserId == Guid.Empty ? null : actorUserId,
            ActorName = shipment.CreatedByName,
            Notes = modeNorm == DeliveryModes.ExternalProvider
                ? $"إنشاء شحنة عبر شركة التوصيل: {provider?.Name ?? provider?.Code}"
                : (assignedDriver != null ? $"إسناد أولي إلى السائق: {assignedDriver.FullName}" : "شحنة بانتظار التجهيز والتعيين"),
            CreatedAtUtc = now
        });

        invoice.DeliveryStatus = DeliveryStatuses.PendingPreparation;

        _context.DeliveryShipments.Add(shipment);

        if (provider != null)
        {
            _context.DeliverySyncOutboxes.Add(new DeliverySyncOutbox
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ShipmentId = shipment.Id,
                ProviderId = provider.Id,
                OperationType = DeliveryOutboxOperations.DispatchOrder,
                Status = DeliveryOutboxStatuses.Pending,
                NextAttemptAtUtc = now,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    shipmentNumber = shipment.ShipmentNumber,
                    providerCode = provider.Code,
                    codAmount = shipment.CodAmount
                }),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }

        return shipment;
    }

    public async Task<DeliveryOperationResult<DeliveryShipmentDto>> AssignShipmentAsync(
        Guid shipmentId,
        AssignDeliveryRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var modeNorm = (request.DeliveryMode ?? string.Empty).Trim().ToUpperInvariant();
        if (modeNorm != DeliveryModes.InternalDriver && modeNorm != DeliveryModes.ExternalProvider)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVALID_DELIVERY_MODE", null, 400);
        }

        var useTx = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
        await using var tx = useTx ? await _context.Database.BeginTransactionAsync(ct) : null;

        try
        {
            var shipment = await LockShipmentAsync(shipmentId, tenantId.Value, ct);
            if (shipment == null)
            {
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_FOUND", null, 404);
            }

            if (shipment.Status is DeliveryStatuses.DeliveredCollected or DeliveryStatuses.Returned)
            {
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_TERMINAL_STATE", null, 400);
            }

            var now = DateTime.UtcNow;
            shipment.DeliveryMode = modeNorm;

            if (modeNorm == DeliveryModes.InternalDriver)
            {
                if (!request.DriverUserId.HasValue || request.DriverUserId.Value == Guid.Empty)
                {
                    return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_DRIVER_REQUIRED", null, 400);
                }

                var driver = await _context.Users.FirstOrDefaultAsync(u =>
                    u.Id == request.DriverUserId.Value && u.TenantId == tenantId.Value && u.IsActive && u.Role == UserRole.Driver, ct);
                if (driver == null)
                {
                    return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_DRIVER_NOT_FOUND", null, 404);
                }

                shipment.DriverUserId = driver.Id;
                shipment.DriverName = driver.FullName;
                shipment.ProviderId = null;
                shipment.ProviderCode = null;
            }
            else
            {
                if (!request.ProviderId.HasValue || request.ProviderId.Value == Guid.Empty)
                {
                    return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_PROVIDER_REQUIRED", null, 400);
                }

                var provider = await _context.DeliveryProviders.FirstOrDefaultAsync(p =>
                    p.Id == request.ProviderId.Value && p.TenantId == tenantId.Value && p.IsActive, ct);
                if (provider == null)
                {
                    return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_PROVIDER_NOT_FOUND", null, 404);
                }

                shipment.ProviderId = provider.Id;
                shipment.ProviderCode = provider.Code;
                shipment.DriverUserId = null;
                shipment.DriverName = null;

                _context.DeliverySyncOutboxes.Add(new DeliverySyncOutbox
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    ShipmentId = shipment.Id,
                    ProviderId = provider.Id,
                    OperationType = DeliveryOutboxOperations.DispatchOrder,
                    Status = DeliveryOutboxStatuses.Pending,
                    NextAttemptAtUtc = now,
                    PayloadJson = JsonSerializer.Serialize(new { shipmentNumber = shipment.ShipmentNumber, providerCode = provider.Code }),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            }

            var prevStatus = shipment.Status;
            if (request.AutoDispatch && shipment.Status == DeliveryStatuses.PendingPreparation)
            {
                shipment.Status = DeliveryStatuses.Dispatched;
                shipment.DispatchedAtUtc ??= now;
                if (shipment.SalesInvoice != null)
                {
                    shipment.SalesInvoice.DeliveryStatus = DeliveryStatuses.Dispatched;
                }
            }

            shipment.UpdatedAtUtc = now;

            _context.DeliveryStatusLogs.Add(new DeliveryStatusLog
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                ShipmentId = shipment.Id,
                PreviousStatus = prevStatus,
                NewStatus = shipment.Status,
                Source = DeliveryStatusSources.Staff,
                ActorUserId = actorUserId == Guid.Empty ? null : actorUserId,
                ActorName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
                Notes = !string.IsNullOrWhiteSpace(request.Notes)
                    ? request.Notes.Trim()
                    : (modeNorm == DeliveryModes.InternalDriver
                        ? $"تعيين السائق: {shipment.DriverName}"
                        : $"توجيه لشركة التوصيل: {shipment.ProviderCode}"),
                CreatedAtUtc = now
            });

            await _context.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);

            if (modeNorm == DeliveryModes.ExternalProvider && shipment.ProviderId.HasValue)
            {
                await DispatchExternalShipmentPostCommitAsync(shipment.Id, ct);
            }

            await PublishDeliveryRealtimeAsync(tenantId.Value, shipment.Id);
            return await GetShipmentByIdAsync(shipment.Id, actorUserId, canViewAll: true, ct);
        }
        catch (Exception ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed assigning shipment {ShipmentId}", shipmentId);
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_ASSIGN_FAILED", null, 500);
        }
    }

    public async Task<DeliveryOperationResult<DeliveryShipmentDto>> UpdateStatusAsync(
        Guid shipmentId,
        UpdateDeliveryStatusRequestDto request,
        Guid actorUserId,
        string actorName,
        bool canViewAll,
        bool canReturnStock,
        string source = DeliveryStatusSources.Staff,
        string? providerEventId = null,
        string? rawPayloadJson = null,
        CancellationToken ct = default)
    {
        var nextStatus = (request.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (!DeliveryStatuses.All.Contains(nextStatus))
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVALID_DELIVERY_STATUS", null, 400);
        }

        if (request.CollectedAmount.HasValue && request.CollectedAmount.Value < 0m)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVALID_COD_AMOUNT", null, 400);
        }

        var tenantId = _context.CurrentTenantId;
        var useTx = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
        await using var tx = useTx ? await _context.Database.BeginTransactionAsync(ct) : null;

        try
        {
            var shipment = await LockShipmentAsync(shipmentId, tenantId, ct);
            if (shipment == null)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_FOUND", null, 404);
            }

            var resolvedTenantId = shipment.TenantId ?? tenantId ?? Guid.Empty;
            if (resolvedTenantId == Guid.Empty)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_TENANT_REQUIRED", null, 403);
            }

            if (source == DeliveryStatusSources.Driver && !canViewAll && shipment.DriverUserId != actorUserId)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_ASSIGNED_TO_DRIVER", null, 403);
            }

            if (!string.IsNullOrWhiteSpace(providerEventId))
            {
                var duplicateEvent = await _context.DeliveryStatusLogs
                    .IgnoreQueryFilters()
                    .AnyAsync(l =>
                        l.TenantId == resolvedTenantId &&
                        l.ShipmentId == shipment.Id &&
                        l.ProviderEventId == providerEventId.Trim(), ct);
                if (duplicateEvent)
                {
                    if (tx != null) await tx.RollbackAsync(ct);
                    return DeliveryOperationResult<DeliveryShipmentDto>.Ok(MapToDto(shipment));
                }
            }

            if (shipment.Status == nextStatus)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Ok(MapToDto(shipment));
            }

            if (shipment.Status == DeliveryStatuses.DeliveredCollected)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_ALREADY_DELIVERED", null, 400);
            }

            if (shipment.Status == DeliveryStatuses.Returned)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_ALREADY_RETURNED", null, 400);
            }

            if (!AllowedTransitions.TryGetValue(shipment.Status, out var validNext) || !validNext.Contains(nextStatus))
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVALID_STATUS_TRANSITION", null, 400);
            }

            var now = DateTime.UtcNow;
            var prevStatus = shipment.Status;
            shipment.Status = nextStatus;
            shipment.UpdatedAtUtc = now;

            if (nextStatus == DeliveryStatuses.Dispatched)
            {
                shipment.DispatchedAtUtc ??= now;
            }
            else if (nextStatus == DeliveryStatuses.Postponed)
            {
                shipment.PostponedReason = string.IsNullOrWhiteSpace(request.Reason)
                    ? (request.Notes?.Trim() ?? shipment.PostponedReason)
                    : request.Reason.Trim();
            }
            else if (nextStatus == DeliveryStatuses.DeliveredCollected)
            {
                shipment.DeliveredAtUtc ??= now;
                shipment.CodCollectedAmount = request.CollectedAmount.HasValue
                    ? Math.Round(request.CollectedAmount.Value, 4, MidpointRounding.AwayFromZero)
                    : shipment.CodAmount;
                shipment.CodCollectedAtUtc ??= now;
                if (actorUserId != Guid.Empty)
                {
                    shipment.CodCollectedByUserId ??= actorUserId;
                }
            }
            else if (nextStatus == DeliveryStatuses.Returned)
            {
                if (!canReturnStock && source == DeliveryStatusSources.Staff)
                {
                    if (tx != null) await tx.RollbackAsync(ct);
                    return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_FORBIDDEN", null, 403);
                }

                shipment.ReturnedAtUtc ??= now;
                shipment.ReturnReason = string.IsNullOrWhiteSpace(request.Reason)
                    ? (request.Notes?.Trim() ?? shipment.ReturnReason)
                    : request.Reason.Trim();

                if (request.ReturnWarehouseId.HasValue && request.ReturnWarehouseId.Value != Guid.Empty)
                {
                    var retWhExists = await _context.Warehouses
                        .IgnoreQueryFilters()
                        .AnyAsync(w => w.Id == request.ReturnWarehouseId.Value && w.TenantId == resolvedTenantId && w.IsActive, ct);
                    if (!retWhExists)
                    {
                        if (tx != null) await tx.RollbackAsync(ct);
                        return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", null, 404);
                    }
                    shipment.ReturnWarehouseId = request.ReturnWarehouseId.Value;
                }

                await ApplyIdempotentReturnStockInTransactionAsync(shipment, resolvedTenantId, actorName, ct);
            }

            if (shipment.SalesInvoice != null)
            {
                shipment.SalesInvoice.DeliveryStatus = nextStatus;
            }

            _context.DeliveryStatusLogs.Add(new DeliveryStatusLog
            {
                Id = Guid.NewGuid(),
                TenantId = resolvedTenantId,
                ShipmentId = shipment.Id,
                PreviousStatus = prevStatus,
                NewStatus = nextStatus,
                Source = source,
                ProviderEventId = string.IsNullOrWhiteSpace(providerEventId) ? null : providerEventId.Trim(),
                ActorUserId = actorUserId == Guid.Empty ? null : actorUserId,
                ActorName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? request.Reason?.Trim() : request.Notes.Trim(),
                RawPayloadJson = rawPayloadJson,
                CreatedAtUtc = now
            });

            _auditLogService?.QueueLog(
                action: "DELIVERY_STATUS_CHANGED",
                entityName: "delivery_shipments",
                entityId: shipment.Id.ToString(),
                oldValues: new { status = prevStatus },
                newValues: new { shipmentNumber = shipment.ShipmentNumber, status = nextStatus, stockReturned = shipment.StockReturned, codCollected = shipment.CodCollectedAmount },
                tenantIdOverride: resolvedTenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);

            await PublishDeliveryRealtimeAsync(resolvedTenantId, shipment.Id, stockChanged: nextStatus == DeliveryStatuses.Returned);
            var reloaded = await _context.DeliveryShipments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(s => s.Warehouse)
                .Include(s => s.Provider)
                .Include(s => s.Items)
                .Include(s => s.StatusLogs)
                .FirstOrDefaultAsync(s => s.Id == shipment.Id && s.TenantId == resolvedTenantId, ct);

            return DeliveryOperationResult<DeliveryShipmentDto>.Ok(MapToDto(reloaded ?? shipment));
        }
        catch (InventoryCostException ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail(ex.ErrorCode, null, ex.StatusCode);
        }
        catch (Exception ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed updating delivery shipment {ShipmentId} status", shipmentId);
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_STATUS_UPDATE_FAILED", null, 500);
        }
    }

    public async Task<DeliveryOperationResult<DriverCodSettlementDto>> SettleDriverCodAsync(
        SettleDriverCodRequestDto request,
        Guid actorUserId,
        string actorName,
        CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        if (request.CashBoxId == Guid.Empty)
        {
            return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_CASHBOX_REQUIRED", null, 400);
        }

        if (request.DeliveryFeeDeducted < 0m)
        {
            return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_INVALID_FEE_DEDUCTION", null, 400);
        }

        if ((!request.DriverUserId.HasValue || request.DriverUserId.Value == Guid.Empty) &&
            (!request.ProviderId.HasValue || request.ProviderId.Value == Guid.Empty) &&
            (request.ShipmentIds == null || request.ShipmentIds.Count == 0))
        {
            return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_SETTLEMENT_TARGET_REQUIRED", null, 400);
        }

        var useTx = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
        await using var tx = useTx ? await _context.Database.BeginTransactionAsync(ct) : null;

        try
        {
            CashBox? cashBox = _context.Database.IsRelational()
                ? await _context.CashBoxes
                    .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {request.CashBoxId} AND tenant_id = {tenantId.Value} AND is_active = true FOR UPDATE")
                    .FirstOrDefaultAsync(ct)
                : await _context.CashBoxes
                    .FirstOrDefaultAsync(cb => cb.Id == request.CashBoxId && cb.TenantId == tenantId.Value && cb.IsActive, ct);

            if (cashBox == null)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_CASHBOX_NOT_FOUND", null, 404);
            }

            List<DeliveryShipment> shipments;
            if (request.ShipmentIds != null && request.ShipmentIds.Count > 0)
            {
                var ids = request.ShipmentIds.Distinct().ToList();
                shipments = await LoadAndLockShipmentsByIdsAsync(ids, tenantId.Value, ct);
                if (shipments.Count != ids.Count)
                {
                    if (tx != null) await tx.RollbackAsync(ct);
                    return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_DELIVERY_NOT_FOUND", null, 404);
                }
            }
            else if (request.DriverUserId.HasValue && request.DriverUserId.Value != Guid.Empty)
            {
                shipments = await _context.DeliveryShipments
                    .Include(s => s.SalesInvoice)
                    .Where(s => s.TenantId == tenantId.Value &&
                                s.DriverUserId == request.DriverUserId.Value &&
                                s.Status == DeliveryStatuses.DeliveredCollected &&
                                !s.CodSettled)
                    .ToListAsync(ct);
            }
            else
            {
                shipments = await _context.DeliveryShipments
                    .Include(s => s.SalesInvoice)
                    .Where(s => s.TenantId == tenantId.Value &&
                                s.ProviderId == request.ProviderId!.Value &&
                                s.Status == DeliveryStatuses.DeliveredCollected &&
                                !s.CodSettled)
                    .ToListAsync(ct);
            }

            if (shipments.Count == 0)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_NO_UNSETTLED_COD_SHIPMENTS", null, 400);
            }

            if (shipments.Any(s => s.Status != DeliveryStatuses.DeliveredCollected || s.CodSettled))
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_SHIPMENT_NOT_ELIGIBLE_FOR_SETTLEMENT", null, 400);
            }

            var grossCod = Math.Round(
                shipments.Sum(s => s.CodCollectedAmount > 0m ? s.CodCollectedAmount : s.CodAmount),
                4,
                MidpointRounding.AwayFromZero);

            var feeDeducted = Math.Round(request.DeliveryFeeDeducted, 4, MidpointRounding.AwayFromZero);
            if (feeDeducted > grossCod)
            {
                if (tx != null) await tx.RollbackAsync(ct);
                return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_FEE_DEDUCTION_EXCEEDS_COD", null, 400);
            }

            var netSettled = Math.Round(grossCod - feeDeducted, 4, MidpointRounding.AwayFromZero);
            var settlementNumber = await NextCodeSafeAsync(tenantId.Value, SequenceEntityType.DriverSettlement, "STL-", ct);
            var now = DateTime.UtcNow;
            var resolvedDriverId = request.DriverUserId ?? shipments.Select(s => s.DriverUserId).FirstOrDefault(id => id.HasValue);
            var resolvedProviderId = request.ProviderId ?? shipments.Select(s => s.ProviderId).FirstOrDefault(id => id.HasValue);
            var partyName = shipments.Select(s => s.DriverName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                            ?? shipments.Select(s => s.ProviderCode).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                            ?? "Driver Settlement";

            TreasuryTransaction? treasuryTx = null;
            if (netSettled > 0m)
            {
                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + netSettled, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = now;

                treasuryTx = new TreasuryTransaction
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId.Value,
                    BranchId = cashBox.BranchId ?? shipments.Select(s => s.BranchId).FirstOrDefault(b => b.HasValue),
                    CashBoxId = cashBox.Id,
                    TransactionType = "RECEIPT",
                    Amount = netSettled,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = settlementNumber,
                    PartyName = partyName,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = string.IsNullOrWhiteSpace(request.Notes)
                        ? $"تسوية تحصيل توصيل ({settlementNumber}) — {shipments.Count} شحنات"
                        : $"{request.Notes.Trim()} ({settlementNumber})",
                    CreatedBy = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
                    CreatedAt = DateTimeOffset.UtcNow
                };
                _context.TreasuryTransactions.Add(treasuryTx);
            }

            var settlement = new DriverCodSettlement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                BranchId = cashBox.BranchId,
                SettlementNumber = settlementNumber,
                DriverUserId = resolvedDriverId,
                ProviderId = resolvedProviderId,
                CashBoxId = cashBox.Id,
                Currency = string.IsNullOrWhiteSpace(cashBox.Currency) ? "IQD" : cashBox.Currency,
                ShipmentsCount = shipments.Count,
                GrossCodAmount = grossCod,
                DeliveryFeeDeducted = feeDeducted,
                NetSettledAmount = netSettled,
                TreasuryTransactionId = treasuryTx?.Id,
                SettledByUserId = actorUserId == Guid.Empty ? null : actorUserId,
                SettledByName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                SettledAtUtc = now
            };
            _context.DriverCodSettlements.Add(settlement);

            foreach (var shipment in shipments)
            {
                shipment.CodSettled = true;
                shipment.CodSettlementId = settlement.Id;
                shipment.CodSettledAtUtc = now;
                shipment.UpdatedAtUtc = now;

                if (shipment.SalesInvoice != null &&
                    string.Equals(shipment.SalesInvoice.PaymentMethod, "COD", StringComparison.OrdinalIgnoreCase) &&
                    shipment.SalesInvoice.PaymentStatus != "PAID")
                {
                    shipment.SalesInvoice.PaymentStatus = "PAID";
                    shipment.SalesInvoice.TreasuryAccountId = cashBox.Id;
                }
            }

            _auditLogService?.QueueLog(
                action: "DRIVER_COD_SETTLED",
                entityName: "driver_cod_settlements",
                entityId: settlement.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    settlementNumber,
                    shipmentsCount = shipments.Count,
                    grossCod,
                    feeDeducted,
                    netSettled,
                    cashBoxName = cashBox.Name
                },
                tenantIdOverride: tenantId.Value,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);

            await PublishDeliveryRealtimeAsync(tenantId.Value, settlement.Id, stockChanged: false, treasuryChanged: true);

            return DeliveryOperationResult<DriverCodSettlementDto>.Ok(new DriverCodSettlementDto
            {
                Id = settlement.Id,
                SettlementNumber = settlement.SettlementNumber,
                DriverUserId = settlement.DriverUserId,
                DriverName = partyName,
                ProviderId = settlement.ProviderId,
                CashBoxId = settlement.CashBoxId,
                CashBoxName = cashBox.Name,
                Currency = settlement.Currency,
                ShipmentsCount = settlement.ShipmentsCount,
                GrossCodAmount = settlement.GrossCodAmount,
                DeliveryFeeDeducted = settlement.DeliveryFeeDeducted,
                NetSettledAmount = settlement.NetSettledAmount,
                SettledByName = settlement.SettledByName,
                Notes = settlement.Notes,
                SettledAtUtc = settlement.SettledAtUtc
            });
        }
        catch (Exception ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed settling driver COD");
            return DeliveryOperationResult<DriverCodSettlementDto>.Fail("ERR_COD_SETTLEMENT_FAILED", null, 500);
        }
    }

    public async Task<DeliveryOperationResult<List<DriverSummaryDto>>> GetDriversSummaryAsync(CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<List<DriverSummaryDto>>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var drivers = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId.Value && u.IsActive && u.Role == UserRole.Driver)
            .OrderBy(u => u.FullName)
            .ToListAsync(ct);

        var driverShipments = await _context.DeliveryShipments
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId.Value && s.DriverUserId != null)
            .Select(s => new
            {
                s.DriverUserId,
                s.Status,
                s.CodSettled,
                s.CodAmount,
                s.CodCollectedAmount
            })
            .ToListAsync(ct);

        var list = drivers.Select(d =>
        {
            var mine = driverShipments.Where(s => s.DriverUserId == d.Id).ToList();
            var unsettled = mine.Where(s => s.Status == DeliveryStatuses.DeliveredCollected && !s.CodSettled).ToList();
            return new DriverSummaryDto
            {
                UserId = d.Id,
                Username = d.Username,
                FullName = d.FullName,
                Phone = d.Phone,
                ActiveShipmentsCount = mine.Count(s => s.Status is DeliveryStatuses.PendingPreparation or DeliveryStatuses.Dispatched or DeliveryStatuses.Postponed),
                UnsettledCount = unsettled.Count,
                UnsettledCodAmount = Math.Round(unsettled.Sum(s => s.CodCollectedAmount > 0m ? s.CodCollectedAmount : s.CodAmount), 4, MidpointRounding.AwayFromZero)
            };
        }).ToList();

        return DeliveryOperationResult<List<DriverSummaryDto>>.Ok(list);
    }

    public async Task<DeliveryOperationResult<List<DriverCodSettlementDto>>> GetSettlementsAsync(Guid? driverUserId = null, CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<List<DriverCodSettlementDto>>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var query = _context.DriverCodSettlements
            .AsNoTracking()
            .Include(s => s.DriverUser)
            .Include(s => s.Provider)
            .Include(s => s.CashBox)
            .Where(s => s.TenantId == tenantId.Value);

        if (driverUserId.HasValue && driverUserId.Value != Guid.Empty)
        {
            query = query.Where(s => s.DriverUserId == driverUserId.Value);
        }

        var rows = await query.OrderByDescending(s => s.SettledAtUtc).Take(100).ToListAsync(ct);
        var dtos = rows.Select(s => new DriverCodSettlementDto
        {
            Id = s.Id,
            SettlementNumber = s.SettlementNumber,
            DriverUserId = s.DriverUserId,
            DriverName = s.DriverUser?.FullName,
            ProviderId = s.ProviderId,
            ProviderName = s.Provider?.Name,
            CashBoxId = s.CashBoxId,
            CashBoxName = s.CashBox?.Name,
            Currency = s.Currency,
            ShipmentsCount = s.ShipmentsCount,
            GrossCodAmount = s.GrossCodAmount,
            DeliveryFeeDeducted = s.DeliveryFeeDeducted,
            NetSettledAmount = s.NetSettledAmount,
            SettledByName = s.SettledByName,
            Notes = s.Notes,
            SettledAtUtc = s.SettledAtUtc
        }).ToList();

        return DeliveryOperationResult<List<DriverCodSettlementDto>>.Ok(dtos);
    }

    public async Task<DeliveryOperationResult<List<DeliveryProviderDto>>> GetProvidersAsync(CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<List<DeliveryProviderDto>>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var providers = await _context.DeliveryProviders
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId.Value)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        return DeliveryOperationResult<List<DeliveryProviderDto>>.Ok(providers.Select(MapProviderToDto).ToList());
    }

    public async Task<DeliveryOperationResult<DeliveryProviderDto>> UpsertProviderAsync(UpsertDeliveryProviderRequestDto request, CancellationToken ct = default)
    {
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return DeliveryOperationResult<DeliveryProviderDto>.Fail("ERR_TENANT_REQUIRED", null, 403);
        }

        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(request.Name))
        {
            return DeliveryOperationResult<DeliveryProviderDto>.Fail("ERR_DELIVERY_PROVIDER_INVALID", null, 400);
        }

        if (request.DefaultFee < 0m)
        {
            return DeliveryOperationResult<DeliveryProviderDto>.Fail("ERR_INVALID_DELIVERY_FEE", null, 400);
        }

        DeliveryProvider? provider = null;
        if (request.Id.HasValue && request.Id.Value != Guid.Empty)
        {
            provider = await _context.DeliveryProviders.FirstOrDefaultAsync(p => p.Id == request.Id.Value && p.TenantId == tenantId.Value, ct);
        }
        provider ??= await _context.DeliveryProviders.FirstOrDefaultAsync(p => p.TenantId == tenantId.Value && p.Code == code, ct);

        var now = DateTime.UtcNow;
        var regionJson = JsonSerializer.Serialize(request.RegionMapping ?? new Dictionary<string, string>());

        if (provider == null)
        {
            provider = new DeliveryProvider
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId.Value,
                Code = code,
                Name = request.Name.Trim(),
                ProviderType = string.Equals(request.ProviderType, "INTERNAL", StringComparison.OrdinalIgnoreCase) ? "INTERNAL" : "EXTERNAL",
                ApiBaseUrl = string.IsNullOrWhiteSpace(request.ApiBaseUrl) ? null : request.ApiBaseUrl.Trim(),
                ApiKeyEncrypted = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim(),
                MerchantId = string.IsNullOrWhiteSpace(request.MerchantId) ? null : request.MerchantId.Trim(),
                WebhookSecretHash = string.IsNullOrWhiteSpace(request.WebhookSecret)
                    ? null
                    : DeliveryProviderHelpers.HashSecret(request.WebhookSecret.Trim()),
                RegionMappingJson = regionJson,
                DefaultFee = Math.Round(request.DefaultFee, 4, MidpointRounding.AwayFromZero),
                IsSandbox = request.IsSandbox,
                IsActive = request.IsActive,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _context.DeliveryProviders.Add(provider);
        }
        else
        {
            provider.Code = code;
            provider.Name = request.Name.Trim();
            provider.ProviderType = string.Equals(request.ProviderType, "INTERNAL", StringComparison.OrdinalIgnoreCase) ? "INTERNAL" : "EXTERNAL";
            provider.ApiBaseUrl = string.IsNullOrWhiteSpace(request.ApiBaseUrl) ? null : request.ApiBaseUrl.Trim();
            if (!string.IsNullOrWhiteSpace(request.ApiKey))
            {
                provider.ApiKeyEncrypted = request.ApiKey.Trim();
            }
            provider.MerchantId = string.IsNullOrWhiteSpace(request.MerchantId) ? null : request.MerchantId.Trim();
            if (!string.IsNullOrWhiteSpace(request.WebhookSecret))
            {
                provider.WebhookSecretHash = DeliveryProviderHelpers.HashSecret(request.WebhookSecret.Trim());
            }
            provider.RegionMappingJson = regionJson;
            provider.DefaultFee = Math.Round(request.DefaultFee, 4, MidpointRounding.AwayFromZero);
            provider.IsSandbox = request.IsSandbox;
            provider.IsActive = request.IsActive;
            provider.UpdatedAtUtc = now;
        }

        await _context.SaveChangesAsync(ct);
        return DeliveryOperationResult<DeliveryProviderDto>.Ok(MapProviderToDto(provider));
    }

    public async Task<DeliveryOperationResult<DeliveryShipmentDto>> ProcessWebhookAsync(
        string providerCode,
        DeliveryWebhookPayloadDto payload,
        string? providedSecretHeader,
        string rawBodyJson,
        CancellationToken ct = default)
    {
        var codeNorm = (providerCode ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(codeNorm))
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_PROVIDER_INVALID", null, 400);
        }

        DeliveryShipment? shipment = null;
        if (!string.IsNullOrWhiteSpace(payload.TrackingNumber))
        {
            var tracking = payload.TrackingNumber.Trim();
            shipment = await _context.DeliveryShipments
                .IgnoreQueryFilters()
                .Include(s => s.Provider)
                .FirstOrDefaultAsync(s => s.ExternalTrackingNumber == tracking && s.ProviderCode == codeNorm, ct);
        }
        if (shipment == null && !string.IsNullOrWhiteSpace(payload.ExternalOrderId))
        {
            var extId = payload.ExternalOrderId.Trim();
            shipment = await _context.DeliveryShipments
                .IgnoreQueryFilters()
                .Include(s => s.Provider)
                .FirstOrDefaultAsync(s => s.ExternalOrderId == extId && s.ProviderCode == codeNorm, ct);
        }
        if (shipment == null && !string.IsNullOrWhiteSpace(payload.ShipmentNumber))
        {
            var num = payload.ShipmentNumber.Trim();
            shipment = await _context.DeliveryShipments
                .IgnoreQueryFilters()
                .Include(s => s.Provider)
                .FirstOrDefaultAsync(s => s.ShipmentNumber == num && s.ProviderCode == codeNorm, ct);
        }

        if (shipment == null)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_NOT_FOUND", null, 404);
        }

        var provider = shipment.Provider ?? await _context.DeliveryProviders
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == shipment.ProviderId && p.TenantId == shipment.TenantId, ct);

        if (provider == null || !provider.IsActive)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_DELIVERY_PROVIDER_INACTIVE", null, 403);
        }

        if (!string.IsNullOrWhiteSpace(provider.WebhookSecretHash))
        {
            if (string.IsNullOrWhiteSpace(providedSecretHeader) ||
                !DeliveryProviderHelpers.VerifySecretConstantTime(providedSecretHeader, provider.WebhookSecretHash))
            {
                return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_WEBHOOK_SIGNATURE_INVALID", null, 401);
            }
        }
        else if (!provider.IsSandbox)
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_WEBHOOK_SECRET_NOT_CONFIGURED", null, 401);
        }

        var adapter = _adapterFactory.Resolve(codeNorm);
        var unifiedStatus = adapter.NormalizeExternalStatus(payload.Status);
        if (string.IsNullOrWhiteSpace(unifiedStatus))
        {
            return DeliveryOperationResult<DeliveryShipmentDto>.Fail("ERR_INVALID_DELIVERY_STATUS", null, 400);
        }

        var eventId = string.IsNullOrWhiteSpace(payload.EventId)
            ? $"{codeNorm}:{shipment.Id}:{unifiedStatus}:{DeliveryProviderHelpers.HashSecret(rawBodyJson)[..12]}"
            : payload.EventId.Trim();

        return await UpdateStatusAsync(
            shipment.Id,
            new UpdateDeliveryStatusRequestDto
            {
                Status = unifiedStatus,
                Reason = payload.Reason,
                Notes = payload.Notes ?? $"تحديث تلقائي عبر Webhook ({codeNorm})",
                CollectedAmount = payload.CollectedAmount
            },
            actorUserId: Guid.Empty,
            actorName: $"Webhook:{codeNorm}",
            canViewAll: true,
            canReturnStock: true,
            source: DeliveryStatusSources.Webhook,
            providerEventId: eventId,
            rawPayloadJson: rawBodyJson,
            ct: ct);
    }

    public async Task DispatchExternalShipmentPostCommitAsync(Guid shipmentId, CancellationToken ct = default)
    {
        var shipment = await _context.DeliveryShipments
            .IgnoreQueryFilters()
            .Include(s => s.Items)
            .Include(s => s.Provider)
            .Include(s => s.SalesInvoice)
            .FirstOrDefaultAsync(s => s.Id == shipmentId, ct);

        if (shipment == null || shipment.Provider == null || !shipment.Provider.IsActive)
        {
            return;
        }

        var outbox = await _context.DeliverySyncOutboxes
            .IgnoreQueryFilters()
            .Where(o => o.ShipmentId == shipment.Id &&
                        o.OperationType == DeliveryOutboxOperations.DispatchOrder &&
                        o.Status == DeliveryOutboxStatuses.Pending)
            .OrderByDescending(o => o.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        var adapter = _adapterFactory.Resolve(shipment.Provider.Code);
        var dispatchResult = await adapter.DispatchOrderAsync(shipment.Provider, shipment, ct);
        var now = DateTime.UtcNow;

        if (dispatchResult.Success)
        {
            shipment.ExternalTrackingNumber = dispatchResult.TrackingNumber;
            shipment.ExternalOrderId = dispatchResult.ExternalOrderId;
            var prev = shipment.Status;
            if (shipment.Status == DeliveryStatuses.PendingPreparation)
            {
                shipment.Status = DeliveryStatuses.Dispatched;
                shipment.DispatchedAtUtc ??= now;
                if (shipment.SalesInvoice != null)
                {
                    shipment.SalesInvoice.DeliveryStatus = DeliveryStatuses.Dispatched;
                }
            }
            shipment.UpdatedAtUtc = now;

            if (outbox != null)
            {
                outbox.Status = DeliveryOutboxStatuses.Succeeded;
                outbox.AttemptCount += 1;
                outbox.LastError = null;
                outbox.UpdatedAtUtc = now;
            }

            _context.DeliveryStatusLogs.Add(new DeliveryStatusLog
            {
                Id = Guid.NewGuid(),
                TenantId = shipment.TenantId,
                ShipmentId = shipment.Id,
                PreviousStatus = prev,
                NewStatus = shipment.Status,
                Source = DeliveryStatusSources.System,
                ActorName = shipment.Provider.Name,
                Notes = $"تم الإرسال لشركة التوصيل برقم تتبع: {dispatchResult.TrackingNumber}",
                RawPayloadJson = dispatchResult.RawResponseJson,
                CreatedAtUtc = now
            });
        }
        else if (outbox != null)
        {
            outbox.AttemptCount += 1;
            outbox.LastError = dispatchResult.ErrorMessage ?? "External dispatch failed";
            outbox.UpdatedAtUtc = now;
            if (outbox.AttemptCount >= outbox.MaxAttempts)
            {
                outbox.Status = DeliveryOutboxStatuses.FailedPermanent;
            }
            else
            {
                outbox.NextAttemptAtUtc = now.AddMinutes(Math.Pow(2, outbox.AttemptCount));
            }
        }

        await _context.SaveChangesAsync(ct);
    }

    private async Task ApplyIdempotentReturnStockInTransactionAsync(
        DeliveryShipment shipment,
        Guid tenantId,
        string actorName,
        CancellationToken ct)
    {
        if (shipment.StockReturned)
        {
            return;
        }

        var now = DateTime.UtcNow;

        // If invoice was marked PENDING_DISPATCH and warehouse dispatch is still PENDING, stock was never deducted yet.
        if (shipment.SalesInvoiceId.HasValue)
        {
            var pendingDispatches = await _context.WarehouseDispatchOrders
                .IgnoreQueryFilters()
                .Where(d => d.TenantId == tenantId && d.InvoiceId == shipment.SalesInvoiceId.Value && d.Status == "PENDING")
                .ToListAsync(ct);

            var invoice = shipment.SalesInvoice ?? await _context.SalesInvoices
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(si => si.Id == shipment.SalesInvoiceId.Value && si.TenantId == tenantId, ct);

            if (invoice != null && string.Equals(invoice.FulfillmentStatus, "PENDING_DISPATCH", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var dispatch in pendingDispatches)
                {
                    dispatch.Status = "CANCELLED";
                    dispatch.Notes = string.IsNullOrWhiteSpace(dispatch.Notes)
                        ? $"ملغى بسبب إرجاع شحنة التوصيل {shipment.ShipmentNumber}"
                        : $"{dispatch.Notes} | ملغى بسبب إرجاع شحنة التوصيل {shipment.ShipmentNumber}";
                }

                shipment.StockReturned = true;
                shipment.StockReturnedAtUtc = now;
                shipment.StockReturnedBy = actorName;

                if (string.Equals(invoice.PaymentMethod, "COD", StringComparison.OrdinalIgnoreCase) &&
                    invoice.PaymentStatus != "PAID")
                {
                    invoice.PaymentStatus = "VOID";
                    invoice.ReturnStatus = "FULL";
                    invoice.ReturnedAmount = invoice.TotalAmount;
                }
                return;
            }
        }

        var targetWhId = shipment.ReturnWarehouseId ?? shipment.WarehouseId;
        var targetWh = await _context.Warehouses
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(w => w.Id == targetWhId && w.TenantId == tenantId, ct);
        var effectiveWhId = targetWh?.Id ?? shipment.WarehouseId;
        var effectiveWhName = targetWh?.Name ?? "المستودع";

        var itemsToRestock = shipment.Items.Where(i => i.ProductId.HasValue && i.ProductId.Value != Guid.Empty && i.Quantity > 0).ToList();
        if (itemsToRestock.Count == 0 && shipment.SalesInvoiceId.HasValue)
        {
            var invItems = await _context.SalesInvoiceItems
                .IgnoreQueryFilters()
                .Include(ii => ii.Product)
                .Where(ii => ii.InvoiceId == shipment.SalesInvoiceId.Value)
                .ToListAsync(ct);
            foreach (var ii in invItems)
            {
                itemsToRestock.Add(new DeliveryShipmentItem
                {
                    ProductId = ii.ProductId,
                    ProductName = ii.Product?.Name ?? "منتج",
                    Quantity = ii.Quantity,
                    UnitPrice = ii.UnitPrice
                });
            }
        }

        var physicalPlan = new List<(Product Product, int Quantity)>();
        var productIds = itemsToRestock.Select(i => i.ProductId!.Value).Distinct().ToList();
        var productsMap = await _context.Products
            .IgnoreQueryFilters()
            .Include(p => p.BundleComponents)
            .ThenInclude(bc => bc.ComponentProduct)
            .Where(p => p.TenantId == tenantId && productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        foreach (var item in itemsToRestock)
        {
            if (!productsMap.TryGetValue(item.ProductId!.Value, out var product)) continue;

            if (product.IsBundle && product.BundleComponents.Count > 0)
            {
                foreach (var comp in product.BundleComponents)
                {
                    if (comp.ComponentProduct == null) continue;
                    var qty = (int)Math.Ceiling(comp.Quantity * item.Quantity);
                    if (qty > 0) physicalPlan.Add((comp.ComponentProduct, qty));
                }
            }
            else
            {
                physicalPlan.Add((product, item.Quantity));
            }
        }

        var groupedPlan = physicalPlan
            .GroupBy(x => x.Product.Id)
            .Select(g => (Product: g.First().Product, Quantity: g.Sum(x => x.Quantity)))
            .ToList();

        // Weighted-average costing: returned units come back at the cost recorded on the invoice
        // lines (quantity-weighted). Bundle components, and shipments without an invoice, have no
        // recorded cost, so they come back at the current average, which leaves it unchanged.
        var originalCostByProduct = new Dictionary<Guid, decimal>();
        if (shipment.SalesInvoiceId.HasValue)
        {
            var invoiceCostLines = await _context.SalesInvoiceItems
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(ii => ii.InvoiceId == shipment.SalesInvoiceId.Value
                    && ii.TenantId == tenantId
                    && ii.Quantity > 0 && ii.UnitCostPrice > 0m
                    && !(ii.Product != null && ii.Product.IsBundle && ii.Product.BundleComponents.Any()))
                .Select(ii => new { ii.ProductId, ii.Quantity, ii.UnitCostPrice })
                .ToListAsync(ct);
            originalCostByProduct = invoiceCostLines
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => WeightedAverageCost.Round(g.Sum(l => l.Quantity * l.UnitCostPrice) / g.Sum(l => (decimal)l.Quantity)));
        }

        if (groupedPlan.Count > 0)
        {
            var stockMovement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = targetWh?.BranchId ?? shipment.BranchId,
                MovementNumber = $"MOV-RET-{shipment.ShipmentNumber}",
                MovementType = "DeliveryReturn",
                FromWarehouseId = null,
                ToWarehouseId = effectiveWhId,
                ReferenceType = "DELIVERY_RETURN",
                ReferenceNumber = shipment.ShipmentNumber,
                Notes = $"إرجاع شحنة توصيل راجعة ({shipment.ShipmentNumber}) إلى {effectiveWhName}",
                CreatedBy = actorName,
                MovementDate = now,
                Items = new List<StockMovementItem>()
            };

            foreach (var (physProduct, qty) in groupedPlan)
            {
                var ws = _context.Database.IsRelational()
                    ? await _context.WarehouseStocks
                        .FromSqlInterpolated($@"SELECT * FROM warehouse_stock WHERE tenant_id = {tenantId} AND warehouse_id = {effectiveWhId} AND product_id = {physProduct.Id} FOR UPDATE")
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(ct)
                    : await _context.WarehouseStocks
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(w => w.WarehouseId == effectiveWhId && w.ProductId == physProduct.Id, ct);

                var restockUnitCost = physProduct.CostPrice;
                if (originalCostByProduct.TryGetValue(physProduct.Id, out var originalCost))
                {
                    await _costService.ApplyInboundAsync(tenantId, physProduct.Id, qty, originalCost, ct);
                    restockUnitCost = originalCost;
                }

                if (ws == null)
                {
                    ws = new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = effectiveWhId,
                        ProductId = physProduct.Id,
                        Quantity = qty,
                        ReservedQuantity = 0,
                        ShelfLocation = "A-01",
                        LastCountedAt = now
                    };
                    _context.WarehouseStocks.Add(ws);
                }
                else
                {
                    ws.Quantity += qty;
                    ws.LastCountedAt = now;
                }

                stockMovement.Items.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    MovementId = stockMovement.Id,
                    ProductId = physProduct.Id,
                    Quantity = qty,
                    UnitCost = restockUnitCost
                });

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = physProduct.Id,
                    WarehouseId = effectiveWhId,
                    QuantityChange = qty,
                    TransactionType = "DeliveryReturn",
                    Reason = $"إرجاع شحنة راجعة {shipment.ShipmentNumber} ({shipment.ReturnReason ?? "فشل التوصيل"})",
                    ReferenceUserId = actorName,
                    CreatedAt = now
                });
            }

            _context.StockMovements.Add(stockMovement);
            shipment.ReturnStockMovementId = stockMovement.Id;
        }

        if (shipment.SalesInvoiceId.HasValue)
        {
            var soldSerials = await _context.ProductSerials
                .IgnoreQueryFilters()
                .Where(ps => ps.TenantId == tenantId && ps.SalesInvoiceId == shipment.SalesInvoiceId.Value && ps.Status == "Sold")
                .ToListAsync(ct);

            foreach (var serial in soldSerials)
            {
                serial.Status = "InStock";
                serial.WarehouseId = effectiveWhId;
                serial.SalesInvoiceId = null;
                serial.SalesInvoiceItemId = null;
                serial.WarrantyStartDate = null;
                serial.WarrantyEndDate = null;
                serial.UpdatedAt = now;
                serial.Notes = string.IsNullOrWhiteSpace(serial.Notes)
                    ? $"Returned via delivery {shipment.ShipmentNumber}"
                    : $"{serial.Notes} | Returned via delivery {shipment.ShipmentNumber}";
            }

            var linkedInvoice = shipment.SalesInvoice ?? await _context.SalesInvoices
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(si => si.Id == shipment.SalesInvoiceId.Value && si.TenantId == tenantId, ct);

            if (linkedInvoice != null &&
                string.Equals(linkedInvoice.PaymentMethod, "COD", StringComparison.OrdinalIgnoreCase) &&
                linkedInvoice.PaymentStatus != "PAID")
            {
                linkedInvoice.PaymentStatus = "VOID";
                linkedInvoice.ReturnStatus = "FULL";
                linkedInvoice.ReturnedAmount = linkedInvoice.TotalAmount;
            }
        }

        shipment.StockReturned = true;
        shipment.StockReturnedAtUtc = now;
        shipment.StockReturnedBy = actorName;
    }

    private async Task<DeliveryShipment> BuildAndStageStandaloneShipmentAsync(
        CreateDeliveryShipmentRequestDto request,
        Models.Warehouse warehouse,
        Guid tenantId,
        Guid actorUserId,
        string actorName,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var modeNorm = request.DeliveryMode.Trim().ToUpperInvariant();
        var bearerNorm = request.FeeBearer.Trim().ToUpperInvariant();
        var cleanFee = Math.Round(request.DeliveryFee, 4, MidpointRounding.AwayFromZero);

        User? driver = null;
        if (request.DriverUserId.HasValue && request.DriverUserId.Value != Guid.Empty)
        {
            driver = await _context.Users.FirstOrDefaultAsync(u =>
                u.Id == request.DriverUserId.Value && u.TenantId == tenantId && u.IsActive && u.Role == UserRole.Driver, ct)
                ?? throw new ApplicationException("ERR_DELIVERY_DRIVER_NOT_FOUND");
        }

        DeliveryProvider? provider = null;
        if (modeNorm == DeliveryModes.ExternalProvider)
        {
            if (!request.ProviderId.HasValue || request.ProviderId.Value == Guid.Empty)
            {
                throw new ApplicationException("ERR_DELIVERY_PROVIDER_REQUIRED");
            }
            provider = await _context.DeliveryProviders.FirstOrDefaultAsync(p =>
                p.Id == request.ProviderId.Value && p.TenantId == tenantId && p.IsActive, ct)
                ?? throw new ApplicationException("ERR_DELIVERY_PROVIDER_NOT_FOUND");
        }

        var itemsSubtotal = request.Items.Sum(i => Math.Round(i.UnitPrice * Math.Max(1, i.Quantity), 4, MidpointRounding.AwayFromZero));
        if (request.CodAmount < 0m)
        {
            throw new ApplicationException("ERR_INVALID_COD_AMOUNT");
        }

        var shipmentNumber = await NextCodeSafeAsync(tenantId, SequenceEntityType.DeliveryShipment, "DLV-", ct);
        var channelNorm = (request.SourceChannel ?? DeliveryChannels.OnlineStore).Trim().ToUpperInvariant();
        if (channelNorm is not (DeliveryChannels.Pos or DeliveryChannels.Invoice or DeliveryChannels.OnlineStore))
        {
            channelNorm = DeliveryChannels.OnlineStore;
        }

        var shipment = new DeliveryShipment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = warehouse.BranchId,
            WarehouseId = warehouse.Id,
            ReturnWarehouseId = request.ReturnWarehouseId ?? warehouse.Id,
            ShipmentNumber = shipmentNumber,
            SourceChannel = channelNorm,
            SourceOrderReference = string.IsNullOrWhiteSpace(request.SourceOrderReference) ? shipmentNumber : request.SourceOrderReference.Trim(),
            DeliveryMode = modeNorm,
            DriverUserId = driver?.Id,
            DriverName = driver?.FullName,
            ProviderId = provider?.Id,
            ProviderCode = provider?.Code,
            CustomerId = request.CustomerId,
            CustomerName = request.CustomerName.Trim(),
            PrimaryPhone = DigitNormalizer.ToLatinDigits(request.PrimaryPhone).Trim(),
            SecondaryPhone = string.IsNullOrWhiteSpace(request.SecondaryPhone) ? null : DigitNormalizer.ToLatinDigits(request.SecondaryPhone).Trim(),
            Governorate = request.Governorate.Trim(),
            District = string.IsNullOrWhiteSpace(request.District) ? null : request.District.Trim(),
            Address = request.Address.Trim(),
            NearestLandmark = string.IsNullOrWhiteSpace(request.NearestLandmark) ? null : request.NearestLandmark.Trim(),
            DeliveryNotes = string.IsNullOrWhiteSpace(request.DeliveryNotes) ? null : request.DeliveryNotes.Trim(),
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpperInvariant(),
            ItemsSubtotal = itemsSubtotal,
            DeliveryFee = cleanFee,
            FeeBearer = bearerNorm,
            CodAmount = Math.Round(request.CodAmount, 4, MidpointRounding.AwayFromZero),
            Status = DeliveryStatuses.PendingPreparation,
            CreatedByUserId = actorUserId == Guid.Empty ? null : actorUserId,
            CreatedByName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        foreach (var item in request.Items)
        {
            if (item.Quantity <= 0)
            {
                throw new ApplicationException("ERR_INVALID_QUANTITY");
            }
            var unitPrice = Math.Round(Math.Max(0m, item.UnitPrice), 4, MidpointRounding.AwayFromZero);
            shipment.Items.Add(new DeliveryShipmentItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ShipmentId = shipment.Id,
                ProductId = item.ProductId,
                ProductName = item.ProductName.Trim(),
                Sku = string.IsNullOrWhiteSpace(item.Sku) ? null : item.Sku.Trim(),
                Quantity = item.Quantity,
                UnitPrice = unitPrice,
                LineTotal = Math.Round(unitPrice * item.Quantity, 4, MidpointRounding.AwayFromZero)
            });
        }

        shipment.StatusLogs.Add(new DeliveryStatusLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ShipmentId = shipment.Id,
            PreviousStatus = null,
            NewStatus = DeliveryStatuses.PendingPreparation,
            Source = DeliveryStatusSources.Staff,
            ActorUserId = actorUserId == Guid.Empty ? null : actorUserId,
            ActorName = shipment.CreatedByName,
            Notes = "إنشاء شحنة توصيل جديدة",
            CreatedAtUtc = now
        });

        _context.DeliveryShipments.Add(shipment);

        if (provider != null)
        {
            _context.DeliverySyncOutboxes.Add(new DeliverySyncOutbox
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ShipmentId = shipment.Id,
                ProviderId = provider.Id,
                OperationType = DeliveryOutboxOperations.DispatchOrder,
                Status = DeliveryOutboxStatuses.Pending,
                NextAttemptAtUtc = now,
                PayloadJson = JsonSerializer.Serialize(new { shipmentNumber = shipment.ShipmentNumber, providerCode = provider.Code }),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }

        return shipment;
    }

    private async Task<DeliveryShipment?> LockShipmentAsync(Guid shipmentId, Guid? tenantId, CancellationToken ct)
    {
        if (_context.Database.IsRelational())
        {
            if (tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                await _context.DeliveryShipments
                    .FromSqlInterpolated($@"SELECT * FROM delivery_shipments WHERE id = {shipmentId} AND tenant_id = {tenantId.Value} FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);
            }
            else
            {
                await _context.DeliveryShipments
                    .FromSqlInterpolated($@"SELECT * FROM delivery_shipments WHERE id = {shipmentId} FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);
            }
        }

        return await _context.DeliveryShipments
            .IgnoreQueryFilters()
            .Include(s => s.Items)
            .Include(s => s.SalesInvoice)
            .Include(s => s.Warehouse)
            .Include(s => s.Provider)
            .FirstOrDefaultAsync(s => s.Id == shipmentId && (!tenantId.HasValue || s.TenantId == tenantId.Value), ct);
    }

    private async Task<List<DeliveryShipment>> LoadAndLockShipmentsByIdsAsync(List<Guid> ids, Guid tenantId, CancellationToken ct)
    {
        if (_context.Database.IsRelational())
        {
            var idArray = ids.ToArray();
            await _context.DeliveryShipments
                .FromSqlInterpolated($@"SELECT * FROM delivery_shipments WHERE tenant_id = {tenantId} AND id = ANY({idArray}) FOR UPDATE")
                .ToListAsync(ct);
        }

        return await _context.DeliveryShipments
            .Include(s => s.SalesInvoice)
            .Where(s => s.TenantId == tenantId && ids.Contains(s.Id))
            .ToListAsync(ct);
    }

    private async Task<string> NextCodeSafeAsync(Guid tenantId, SequenceEntityType type, string fallbackPrefix, CancellationToken ct)
    {
        if (_context.Database.IsRelational())
        {
            return await _sequenceGenerator.NextCodeAsync(tenantId, type, ct);
        }
        return $"{fallbackPrefix}{Random.Shared.Next(1001, 99999)}";
    }

    private async Task PublishDeliveryRealtimeAsync(Guid tenantId, Guid entityId, bool stockChanged = false, bool treasuryChanged = false)
    {
        if (_realtimePublisher == null || tenantId == Guid.Empty) return;

        var idStr = entityId.ToString();
        await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, idStr);
        if (stockChanged)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, idStr);
        }
        if (treasuryChanged && _redis != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, idStr);
        }
    }

    public static decimal CalculateServerCodAmount(
        decimal invoiceTotal,
        bool isUnpaidCodOrCredit,
        decimal deliveryFee,
        string feeBearer,
        decimal? codOverride = null)
    {
        if (codOverride.HasValue && codOverride.Value >= 0m)
        {
            return Math.Round(codOverride.Value, 4, MidpointRounding.AwayFromZero);
        }

        var bearerNorm = (feeBearer ?? DeliveryFeeBearers.Customer).Trim().ToUpperInvariant();
        var baseAmount = isUnpaidCodOrCredit ? Math.Max(0m, invoiceTotal) : 0m;
        var feeAddOn = bearerNorm == DeliveryFeeBearers.Customer ? Math.Max(0m, deliveryFee) : 0m;
        return Math.Round(baseAmount + feeAddOn, 4, MidpointRounding.AwayFromZero);
    }

    public static bool IsValidStatusTransition(string currentStatus, string nextStatus)
    {
        if (string.Equals(currentStatus, nextStatus, StringComparison.Ordinal)) return true;
        return AllowedTransitions.TryGetValue(currentStatus, out var validNext) && validNext.Contains(nextStatus);
    }

    private static string? ValidateShipmentFields(
        string? customerName,
        string? primaryPhone,
        string? governorate,
        string? address,
        decimal deliveryFee,
        string? feeBearer,
        string? deliveryMode)
    {
        if (string.IsNullOrWhiteSpace(customerName)) return "ERR_DELIVERY_CUSTOMER_REQUIRED";
        if (string.IsNullOrWhiteSpace(primaryPhone)) return "ERR_DELIVERY_PHONE_REQUIRED";
        if (string.IsNullOrWhiteSpace(governorate)) return "ERR_DELIVERY_GOVERNORATE_REQUIRED";
        if (string.IsNullOrWhiteSpace(address)) return "ERR_DELIVERY_ADDRESS_REQUIRED";
        if (deliveryFee < 0m) return "ERR_INVALID_DELIVERY_FEE";

        var bearerNorm = (feeBearer ?? string.Empty).Trim().ToUpperInvariant();
        if (bearerNorm is not (DeliveryFeeBearers.Customer or DeliveryFeeBearers.Free or DeliveryFeeBearers.Merchant))
        {
            return "ERR_INVALID_FEE_BEARER";
        }

        var modeNorm = (deliveryMode ?? string.Empty).Trim().ToUpperInvariant();
        if (modeNorm is not (DeliveryModes.InternalDriver or DeliveryModes.ExternalProvider))
        {
            return "ERR_INVALID_DELIVERY_MODE";
        }

        return null;
    }

    private static DeliveryShipmentDto MapToDto(DeliveryShipment s)
    {
        return new DeliveryShipmentDto
        {
            Id = s.Id,
            ShipmentNumber = s.ShipmentNumber,
            BranchId = s.BranchId,
            WarehouseId = s.WarehouseId,
            WarehouseName = s.Warehouse?.Name,
            ReturnWarehouseId = s.ReturnWarehouseId,
            SalesInvoiceId = s.SalesInvoiceId,
            InvoiceNumber = s.InvoiceNumber,
            SourceChannel = s.SourceChannel,
            SourceOrderReference = s.SourceOrderReference,
            DeliveryMode = s.DeliveryMode,
            DriverUserId = s.DriverUserId,
            DriverName = s.DriverName,
            ProviderId = s.ProviderId,
            ProviderCode = s.ProviderCode,
            ProviderName = s.Provider?.Name,
            ExternalTrackingNumber = s.ExternalTrackingNumber,
            ExternalOrderId = s.ExternalOrderId,
            CustomerId = s.CustomerId,
            CustomerName = s.CustomerName,
            PrimaryPhone = s.PrimaryPhone,
            SecondaryPhone = s.SecondaryPhone,
            Governorate = s.Governorate,
            District = s.District,
            Address = s.Address,
            NearestLandmark = s.NearestLandmark,
            DeliveryNotes = s.DeliveryNotes,
            Currency = s.Currency,
            ItemsSubtotal = s.ItemsSubtotal,
            DeliveryFee = s.DeliveryFee,
            FeeBearer = s.FeeBearer,
            CodAmount = s.CodAmount,
            CodCollectedAmount = s.CodCollectedAmount,
            Status = s.Status,
            PostponedReason = s.PostponedReason,
            ReturnReason = s.ReturnReason,
            StockReturned = s.StockReturned,
            ReturnStockMovementId = s.ReturnStockMovementId,
            StockReturnedAtUtc = s.StockReturnedAtUtc,
            CodSettled = s.CodSettled,
            CodSettlementId = s.CodSettlementId,
            CodSettledAtUtc = s.CodSettledAtUtc,
            DispatchedAtUtc = s.DispatchedAtUtc,
            DeliveredAtUtc = s.DeliveredAtUtc,
            ReturnedAtUtc = s.ReturnedAtUtc,
            CreatedAtUtc = s.CreatedAtUtc,
            UpdatedAtUtc = s.UpdatedAtUtc,
            Items = s.Items.Select(i => new DeliveryShipmentItemDto
            {
                Id = i.Id,
                ProductId = i.ProductId,
                ProductName = i.ProductName,
                Sku = i.Sku,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                LineTotal = i.LineTotal
            }).ToList(),
            StatusLogs = s.StatusLogs
                .OrderByDescending(l => l.CreatedAtUtc)
                .Select(l => new DeliveryStatusLogDto
                {
                    Id = l.Id,
                    PreviousStatus = l.PreviousStatus,
                    NewStatus = l.NewStatus,
                    Source = l.Source,
                    ActorName = l.ActorName,
                    Notes = l.Notes,
                    CreatedAtUtc = l.CreatedAtUtc
                }).ToList()
        };
    }

    private static DeliveryProviderDto MapProviderToDto(DeliveryProvider p)
    {
        Dictionary<string, string> mapping;
        try
        {
            mapping = string.IsNullOrWhiteSpace(p.RegionMappingJson)
                ? new Dictionary<string, string>()
                : JsonSerializer.Deserialize<Dictionary<string, string>>(p.RegionMappingJson) ?? new();
        }
        catch
        {
            mapping = new Dictionary<string, string>();
        }

        return new DeliveryProviderDto
        {
            Id = p.Id,
            Code = p.Code,
            Name = p.Name,
            ProviderType = p.ProviderType,
            ApiBaseUrl = p.ApiBaseUrl,
            MerchantId = p.MerchantId,
            HasApiKey = !string.IsNullOrWhiteSpace(p.ApiKeyEncrypted),
            HasWebhookSecret = !string.IsNullOrWhiteSpace(p.WebhookSecretHash),
            RegionMapping = mapping,
            DefaultFee = p.DefaultFee,
            IsSandbox = p.IsSandbox,
            IsActive = p.IsActive,
            UpdatedAtUtc = p.UpdatedAtUtc
        };
    }
}
