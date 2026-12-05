using System.Security.Claims;
using System.Text.Json;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

public sealed record GoodsReceiptItemDto(
    Guid Id,
    Guid? PurchaseBillItemId,
    Guid ProductId,
    string Sku,
    string? Barcode,
    string ProductName,
    string UnitOfMeasure,
    decimal OrderedQuantity,
    decimal? ReceivedQuantity,
    decimal DiscrepancyQuantity,
    string? ShelfLocation,
    bool RequiresSerialNumber,
    int WarrantyMonths,
    IReadOnlyList<string> SerialNumbers,
    string? Notes,
    bool HasExpiryDate = false,
    IReadOnlyList<BatchSplitInputDto>? BatchSplits = null);

public sealed record GoodsReceiptOrderDto(
    Guid Id,
    string ReceiptNumber,
    Guid? PurchaseBillId,
    string SourceType,
    string SourceReference,
    string SupplierName,
    Guid WarehouseId,
    string WarehouseName,
    string Status,
    bool HasDiscrepancy,
    string? Notes,
    string CreatedByName,
    string? ReceivedByName,
    DateTime? ReceivedAtUtc,
    DateTime CreatedAtUtc,
    IReadOnlyList<GoodsReceiptItemDto> Items);

public sealed record CreateGoodsReceiptItemRequest(
    Guid ProductId,
    decimal OrderedQuantity,
    string? ShelfLocation = null,
    List<string>? SerialNumbers = null,
    int? WarrantyMonths = null,
    string? Notes = null);

public sealed record CreateGoodsReceiptRequest(
    Guid WarehouseId,
    string SourceReference,
    string SupplierName,
    string SourceType = "PURCHASE_ORDER",
    string? Notes = null,
    List<CreateGoodsReceiptItemRequest>? Items = null);

public sealed record ConfirmGoodsReceiptItemRequest(
    Guid ItemId,
    decimal ReceivedQuantity,
    string? ShelfLocation = null,
    List<string>? SerialNumbers = null,
    string? Notes = null,
    List<BatchSplitInputDto>? BatchSplits = null);

public sealed record ConfirmGoodsReceiptRequest(
    List<ConfirmGoodsReceiptItemRequest> Items,
    string? Notes = null);

public sealed record GoodsReceiptServiceResult<T>(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode = null,
    string? Domain = null,
    T? Data = default,
    Dictionary<string, object>? Metadata = null);

public interface IGoodsReceiptService
{
    Task<GoodsReceiptServiceResult<IReadOnlyList<GoodsReceiptOrderDto>>> GetGoodsReceiptsAsync(
        Guid? warehouseId = null,
        string? status = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default);

    Task<GoodsReceiptServiceResult<GoodsReceiptOrderDto>> CreateGoodsReceiptAsync(
        CreateGoodsReceiptRequest request,
        CancellationToken ct = default);

    Task<GoodsReceiptServiceResult<GoodsReceiptOrderDto>> ConfirmGoodsReceiptAsync(
        Guid receiptOrderId,
        ConfirmGoodsReceiptRequest request,
        CancellationToken ct = default);
}

public sealed class GoodsReceiptService : IGoodsReceiptService
{
    private readonly AppDbContext _context;
    private readonly IBranchContextService _branchContext;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IAuditLogService _auditLogService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IInventoryBatchService _batchService;
    private readonly IInventoryCostService _costService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public GoodsReceiptService(
        AppDbContext context,
        IBranchContextService branchContext,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService auditLogService,
        IHttpContextAccessor httpContextAccessor,
        IInventoryBatchService batchService,
        IInventoryCostService costService,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _branchContext = branchContext;
        _sequenceGenerator = sequenceGenerator;
        _auditLogService = auditLogService;
        _httpContextAccessor = httpContextAccessor;
        _batchService = batchService;
        _costService = costService;
        _realtimePublisher = realtimePublisher;
    }

    private (Guid? UserId, string ActorName) ResolveActorFromClaims()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        var rawUid = user?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user?.FindFirst("sub")?.Value;
        Guid? uid = Guid.TryParse(rawUid, out var parsed) && parsed != Guid.Empty ? parsed : null;
        var fullName = user?.FindFirst("full_name")?.Value?.Trim();
        var name = !string.IsNullOrWhiteSpace(fullName)
            ? fullName
            : (user?.FindFirst(ClaimTypes.Name)?.Value
                ?? user?.FindFirst("username")?.Value
                ?? "System");
        return (uid, name);
    }

    private async Task<(Guid? UserId, string ActorName)> ResolveActorAsync(CancellationToken ct)
    {
        var (uid, claimName) = ResolveActorFromClaims();
        var fullNameClaim = _httpContextAccessor.HttpContext?.User?.FindFirst("full_name")?.Value?.Trim();
        if (!string.IsNullOrWhiteSpace(fullNameClaim))
        {
            return (uid, fullNameClaim);
        }

        if (uid.HasValue)
        {
            var dbFullName = await _context.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.Id == uid.Value)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(ct);

            if (!string.IsNullOrWhiteSpace(dbFullName))
            {
                return (uid, dbFullName.Trim());
            }
        }

        return (uid, claimName);
    }

    private async Task<HashSet<Guid>> ResolveUserAccessibleWarehouseIdsAsync(
        BranchAccessResolution branchAccess,
        CancellationToken ct)
    {
        var explicitRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(branchAccess.TenantId, ct);
        if (explicitRestriction != null)
        {
            return explicitRestriction.ToHashSet();
        }

        var isRestrictedStorekeeper = !branchAccess.AllBranchesAllowed
            && (_httpContextAccessor.HttpContext?.User?.IsInRole(nameof(UserRole.Storekeeper)) == true);

        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            branchAccess.TenantId,
            branchAccess.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper,
            ct: ct);

        return scope.AccessibleWarehouseIds;
    }

    public async Task<GoodsReceiptServiceResult<IReadOnlyList<GoodsReceiptOrderDto>>> GetGoodsReceiptsAsync(
        Guid? warehouseId = null,
        string? status = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return Fail<IReadOnlyList<GoodsReceiptOrderDto>>(
                branchAccess.HttpStatusCode,
                branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                branchAccess.Domain ?? "BRANCH");
        }

        var accessibleWhIds = await ResolveUserAccessibleWarehouseIdsAsync(branchAccess, ct);
        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty && !accessibleWhIds.Contains(warehouseId.Value))
        {
            return Fail<IReadOnlyList<GoodsReceiptOrderDto>>(
                StatusCodes.Status403Forbidden,
                "ERR_WAREHOUSE_ACCESS_DENIED",
                "INVENTORY");
        }

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var query = _context.GoodsReceiptOrders
            .AsNoTracking()
            .Include(gr => gr.Warehouse)
            .Include(gr => gr.Items)
                .ThenInclude(it => it.Product)
            .Where(gr => gr.TenantId == branchAccess.TenantId && accessibleWhIds.Contains(gr.WarehouseId));

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(gr => gr.WarehouseId == warehouseId.Value);
        }

        var statusNorm = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(statusNorm) && statusNorm != "ALL")
        {
            query = query.Where(gr => gr.Status == statusNorm);
        }

        var rows = await query
            .OrderBy(gr => gr.Status == GoodsReceiptStatuses.PendingReceipt ? 0 : 1)
            .ThenByDescending(gr => gr.CreatedAtUtc)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(ct);

        var tenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == branchAccess.TenantId)
            .Select(u => new { u.Id, u.Username, u.FullName })
            .ToListAsync(ct);

        var nameByUserId = tenantUsers
            .Where(u => !string.IsNullOrWhiteSpace(u.FullName))
            .ToDictionary(u => u.Id, u => u.FullName.Trim());
        var nameByUsername = tenantUsers
            .Where(u => !string.IsNullOrWhiteSpace(u.Username) && !string.IsNullOrWhiteSpace(u.FullName))
            .GroupBy(u => u.Username.Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First().FullName.Trim(), StringComparer.OrdinalIgnoreCase);

        string? ResolveDisplayName(Guid? userId, string? storedName)
        {
            if (userId.HasValue && nameByUserId.TryGetValue(userId.Value, out var byId))
            {
                return byId;
            }
            if (!string.IsNullOrWhiteSpace(storedName) &&
                nameByUsername.TryGetValue(storedName.Trim().ToLowerInvariant(), out var byUsername))
            {
                return byUsername;
            }
            return storedName;
        }

        var dtos = rows
            .Select(row => MapBlindDto(
                row,
                ResolveDisplayName(null, row.CreatedByName) ?? row.CreatedByName,
                ResolveDisplayName(row.ReceivedByUserId, row.ReceivedByName)))
            .ToList();
        return Ok<IReadOnlyList<GoodsReceiptOrderDto>>(dtos);
    }

    public async Task<GoodsReceiptServiceResult<GoodsReceiptOrderDto>> CreateGoodsReceiptAsync(
        CreateGoodsReceiptRequest request,
        CancellationToken ct = default)
    {
        if (request == null || request.WarehouseId == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.SourceReference) ||
            string.IsNullOrWhiteSpace(request.SupplierName) ||
            request.Items == null || request.Items.Count == 0)
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_PURCHASE_ITEMS_REQUIRED", "PURCHASES");
        }

        if (request.Items.Any(i => i.ProductId == Guid.Empty || i.OrderedQuantity <= 0m))
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY", "INVENTORY");
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return Fail<GoodsReceiptOrderDto>(
                branchAccess.HttpStatusCode,
                branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                branchAccess.Domain ?? "BRANCH");
        }

        var accessibleWhIds = await ResolveUserAccessibleWarehouseIdsAsync(branchAccess, ct);
        if (!accessibleWhIds.Contains(request.WarehouseId))
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY");
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId && w.TenantId == branchAccess.TenantId && w.IsActive, ct);
        if (warehouse == null)
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status404NotFound, "INVALID_WAREHOUSE", "INVENTORY");
        }

        var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _context.Products
            .Where(p => p.TenantId == branchAccess.TenantId && productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        if (products.Count != productIds.Count)
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status404NotFound, "ERR_PRODUCT_NOT_FOUND", "INVENTORY");
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var (_, actorName) = await ResolveActorAsync(ct);
            var nowUtc = DateTime.UtcNow;
            var receiptNumber = await _sequenceGenerator.NextCodeAsync(branchAccess.TenantId, SequenceEntityType.GoodsReceipt, ct);

            var order = new GoodsReceiptOrder
            {
                Id = Guid.NewGuid(),
                TenantId = branchAccess.TenantId,
                BranchId = warehouse.OwnerBranchId ?? warehouse.BranchId ?? branchAccess.EffectiveBranchId,
                WarehouseId = warehouse.Id,
                ReceiptNumber = receiptNumber,
                SourceType = string.IsNullOrWhiteSpace(request.SourceType) ? "PURCHASE_ORDER" : request.SourceType.Trim().ToUpperInvariant(),
                SourceReference = request.SourceReference.Trim(),
                SupplierName = request.SupplierName.Trim(),
                Status = GoodsReceiptStatuses.PendingReceipt,
                HasDiscrepancy = false,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedByName = actorName,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            foreach (var line in request.Items)
            {
                var prod = products[line.ProductId];
                var serials = NormalizeSerialList(line.SerialNumbers);

                order.Items.Add(new GoodsReceiptOrderItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = branchAccess.TenantId,
                    GoodsReceiptOrderId = order.Id,
                    ProductId = prod.Id,
                    OrderedQuantity = Math.Round(line.OrderedQuantity, 4, MidpointRounding.AwayFromZero),
                    UnitCost = prod.CostPrice,
                    ShelfLocation = string.IsNullOrWhiteSpace(line.ShelfLocation) ? null : line.ShelfLocation.Trim(),
                    SerialNumbersJson = serials.Count > 0 ? JsonSerializer.Serialize(serials) : null,
                    RequiresSerialNumber = prod.RequiresSerialNumber,
                    WarrantyMonths = Math.Max(0, line.WarrantyMonths ?? prod.WarrantyMonths),
                    Notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim()
                });
            }

            _context.GoodsReceiptOrders.Add(order);
            _auditLogService.QueueLog(
                action: "GOODS_RECEIPT_CREATED",
                entityName: "goods_receipt_orders",
                entityId: order.ReceiptNumber,
                oldValues: null,
                newValues: new
                {
                    warehouseId = order.WarehouseId,
                    sourceType = order.SourceType,
                    sourceReference = order.SourceReference,
                    supplierName = order.SupplierName,
                    itemsCount = order.Items.Count
                },
                tenantIdOverride: branchAccess.TenantId);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishTenantEventAsync(branchAccess.TenantId, RealtimeEventTypes.InventoryUpdated, order.Id.ToString());
            }

            order.Warehouse = warehouse;
            foreach (var it in order.Items)
            {
                it.Product = products[it.ProductId];
            }

            return new GoodsReceiptServiceResult<GoodsReceiptOrderDto>(true, StatusCodes.Status201Created, Data: MapBlindDto(order));
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<GoodsReceiptServiceResult<GoodsReceiptOrderDto>> ConfirmGoodsReceiptAsync(
        Guid receiptOrderId,
        ConfirmGoodsReceiptRequest request,
        CancellationToken ct = default)
    {
        if (request == null || request.Items == null || request.Items.Count == 0)
        {
            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_PURCHASE_ITEMS_REQUIRED", "INVENTORY");
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return Fail<GoodsReceiptOrderDto>(
                branchAccess.HttpStatusCode,
                branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                branchAccess.Domain ?? "BRANCH");
        }

        var accessibleWhIds = await ResolveUserAccessibleWarehouseIdsAsync(branchAccess, ct);
        var (actorUserId, actorName) = await ResolveActorAsync(ct);
        var actorReference = actorUserId?.ToString() ?? actorName;
        var tenantId = branchAccess.TenantId;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var order = await _context.GoodsReceiptOrders
                .FromSqlInterpolated($@"
                    SELECT * FROM goods_receipt_orders
                    WHERE id = {receiptOrderId} AND tenant_id = {tenantId}
                    FOR UPDATE")
                .Include(gr => gr.Warehouse)
                .Include(gr => gr.Items)
                    .ThenInclude(it => it.Product)
                .FirstOrDefaultAsync(ct);

            if (order == null)
            {
                await tx.RollbackAsync(ct);
                return Fail<GoodsReceiptOrderDto>(StatusCodes.Status404NotFound, "ERR_GOODS_RECEIPT_NOT_FOUND", "INVENTORY");
            }

            if (!accessibleWhIds.Contains(order.WarehouseId))
            {
                await tx.RollbackAsync(ct);
                return Fail<GoodsReceiptOrderDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY");
            }

            if (string.Equals(order.Status, GoodsReceiptStatuses.Received, StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync(ct);
                return Fail<GoodsReceiptOrderDto>(StatusCodes.Status409Conflict, "ERR_ALREADY_APPROVED", "INVENTORY");
            }

            if (string.Equals(order.Status, GoodsReceiptStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync(ct);
                return Fail<GoodsReceiptOrderDto>(StatusCodes.Status422UnprocessableEntity, "ERR_GOODS_RECEIPT_CANCELLED", "INVENTORY");
            }

            var itemsById = order.Items.ToDictionary(i => i.Id);
            var submittedById = new Dictionary<Guid, ConfirmGoodsReceiptItemRequest>();
            foreach (var reqItem in request.Items)
            {
                if (!itemsById.ContainsKey(reqItem.ItemId) || submittedById.ContainsKey(reqItem.ItemId))
                {
                    await tx.RollbackAsync(ct);
                    return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_PRODUCT_DATA", "INVENTORY");
                }
                if (reqItem.ReceivedQuantity < 0m)
                {
                    await tx.RollbackAsync(ct);
                    return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY", "INVENTORY");
                }
                submittedById[reqItem.ItemId] = reqItem;
            }

            var nowUtc = DateTime.UtcNow;
            var movementId = Guid.NewGuid();
            var movementNumber = $"MOV-GRN-{nowUtc:yyyyMMdd}-{order.ReceiptNumber}";
            var movement = new StockMovement
            {
                Id = movementId,
                TenantId = tenantId,
                BranchId = order.BranchId ?? order.Warehouse?.OwnerBranchId ?? order.Warehouse?.BranchId,
                MovementNumber = movementNumber,
                MovementType = "Inbound_Purchase_Receipt",
                FromWarehouseId = null,
                ToWarehouseId = order.WarehouseId,
                ReferenceType = "GOODS_RECEIPT",
                ReferenceNumber = order.ReceiptNumber,
                Notes = $"{order.ReceiptNumber} | {order.SourceReference} | {order.SupplierName}",
                CreatedBy = actorName,
                MovementDate = nowUtc,
                Items = new List<StockMovementItem>()
            };

            var shelvesInWarehouse = await _context.WarehouseShelves
                .AsNoTracking()
                .Where(s => s.TenantId == tenantId && s.WarehouseId == order.WarehouseId)
                .ToListAsync(ct);
            var shelfByCode = shelvesInWarehouse
                .Where(s => !string.IsNullOrWhiteSpace(s.Code))
                .GroupBy(s => s.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            var allProvidedSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasAnyDiscrepancy = false;
            var discrepancyDetails = new List<object>();

            foreach (var orderItem in order.Items.OrderBy(i => i.ProductId))
            {
                if (!submittedById.TryGetValue(orderItem.Id, out var reqItem))
                {
                    await tx.RollbackAsync(ct);
                    return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_GOODS_RECEIPT_MISSING_ITEMS", "INVENTORY");
                }

                var wholeReceivedQty = (int)Math.Round(reqItem.ReceivedQuantity, MidpointRounding.AwayFromZero);
                if (Math.Abs(reqItem.ReceivedQuantity - wholeReceivedQty) > 0.0001m)
                {
                    await tx.RollbackAsync(ct);
                    return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY", "INVENTORY");
                }

                var shelfCode = !string.IsNullOrWhiteSpace(reqItem.ShelfLocation)
                    ? reqItem.ShelfLocation.Trim()
                    : orderItem.ShelfLocation?.Trim();

                var serials = NormalizeSerialList(reqItem.SerialNumbers);
                if (serials.Count == 0 && !string.IsNullOrWhiteSpace(orderItem.SerialNumbersJson))
                {
                    serials = DeserializeSerialList(orderItem.SerialNumbersJson);
                }

                if (orderItem.RequiresSerialNumber && wholeReceivedQty > 0 && serials.Count != wholeReceivedQty)
                {
                    await tx.RollbackAsync(ct);
                    return Fail<GoodsReceiptOrderDto>(
                        StatusCodes.Status400BadRequest,
                        "ERR_SERIAL_COUNT_MISMATCH",
                        "INVENTORY",
                        new Dictionary<string, object>
                        {
                            ["expected"] = wholeReceivedQty,
                            ["provided"] = serials.Count
                        });
                }

                if (serials.Count > 0)
                {
                    foreach (var sn in serials)
                    {
                        if (!allProvidedSerials.Add(sn))
                        {
                            await tx.RollbackAsync(ct);
                            return Fail<GoodsReceiptOrderDto>(StatusCodes.Status400BadRequest, "ERR_SERIAL_ALREADY_EXISTS", "INVENTORY");
                        }
                    }

                    var lowerSerials = serials.Select(s => s.ToLowerInvariant()).ToList();
                    var duplicates = await _context.ProductSerials
                        .Where(ps => ps.TenantId == tenantId && lowerSerials.Contains(ps.SerialNumber.ToLower()))
                        .Select(ps => ps.SerialNumber)
                        .ToListAsync(ct);

                    if (duplicates.Count > 0)
                    {
                        await tx.RollbackAsync(ct);
                        return Fail<GoodsReceiptOrderDto>(
                            StatusCodes.Status400BadRequest,
                            "ERR_SERIAL_ALREADY_EXISTS",
                            "INVENTORY",
                            new Dictionary<string, object> { ["conflictingSerials"] = duplicates });
                    }
                }

                orderItem.ReceivedQuantity = wholeReceivedQty;
                orderItem.DiscrepancyQuantity = wholeReceivedQty - orderItem.OrderedQuantity;
                orderItem.ShelfLocation = shelfCode;
                orderItem.SerialNumbersJson = serials.Count > 0 ? JsonSerializer.Serialize(serials) : null;
                orderItem.Notes = string.IsNullOrWhiteSpace(reqItem.Notes) ? orderItem.Notes : reqItem.Notes.Trim();

                if (orderItem.DiscrepancyQuantity != 0m)
                {
                    hasAnyDiscrepancy = true;
                    discrepancyDetails.Add(new
                    {
                        productId = orderItem.ProductId,
                        sku = orderItem.Product?.Sku ?? string.Empty,
                        productName = orderItem.Product?.Name ?? string.Empty,
                        orderedQuantity = orderItem.OrderedQuantity,
                        receivedQuantity = wholeReceivedQty,
                        discrepancyQuantity = orderItem.DiscrepancyQuantity
                    });
                }

                if (wholeReceivedQty > 0)
                {
                    var stock = await _context.WarehouseStocks
                        .FromSqlInterpolated($@"
                            SELECT * FROM warehouse_stock
                            WHERE tenant_id = {tenantId}
                              AND warehouse_id = {order.WarehouseId}
                              AND product_id = {orderItem.ProductId}
                            FOR UPDATE")
                        .FirstOrDefaultAsync(ct);

                    // Weighted-average cost: the received units come in at the line's landed cost.
                    // Applied before the quantity is added, under the product row lock.
                    try
                    {
                        await _costService.ApplyInboundAsync(tenantId, orderItem.ProductId, wholeReceivedQty, orderItem.UnitCost, ct);
                    }
                    catch (InventoryCostException ex)
                    {
                        await tx.RollbackAsync(ct);
                        return Fail<GoodsReceiptOrderDto>(ex.StatusCode, ex.ErrorCode, ex.Domain, ex.Metadata);
                    }

                    Guid? matchedShelfId = (!string.IsNullOrWhiteSpace(shelfCode) && shelfByCode.TryGetValue(shelfCode, out var sid))
                        ? sid
                        : null;

                    if (stock == null)
                    {
                        stock = new WarehouseStock
                        {
                            TenantId = tenantId,
                            WarehouseId = order.WarehouseId,
                            ProductId = orderItem.ProductId,
                            Quantity = wholeReceivedQty,
                            ShelfLocation = string.IsNullOrWhiteSpace(shelfCode) ? "A-01-01" : shelfCode,
                            ShelfId = matchedShelfId,
                            LastCountedAt = nowUtc
                        };
                        _context.WarehouseStocks.Add(stock);
                    }
                    else
                    {
                        stock.Quantity += wholeReceivedQty;
                        if (!string.IsNullOrWhiteSpace(shelfCode))
                        {
                            stock.ShelfLocation = shelfCode;
                            if (matchedShelfId.HasValue)
                            {
                                stock.ShelfId = matchedShelfId.Value;
                            }
                        }
                        stock.LastCountedAt = nowUtc;
                    }

                    if (orderItem.Product != null && orderItem.Product.HasExpiryDate)
                    {
                        var splits = (reqItem.BatchSplits != null && reqItem.BatchSplits.Count > 0)
                            ? reqItem.BatchSplits
                            : DeserializeBatchSplits(orderItem.BatchSplitsJson);

                        Guid? supplierIdForBatch = null;
                        if (order.PurchaseBillId.HasValue && order.PurchaseBillId.Value != Guid.Empty)
                        {
                            supplierIdForBatch = await _context.PurchaseBills
                                .AsNoTracking()
                                .Where(pb => pb.Id == order.PurchaseBillId.Value && pb.TenantId == tenantId)
                                .Select(pb => (Guid?)pb.SupplierId)
                                .FirstOrDefaultAsync(ct);
                        }

                        var canOverrideExpired = ERP.Warehouse.Api.Controllers.ProductsController.HasApproveAdjustmentPermission(
                            _httpContextAccessor.HttpContext?.User);

                        try
                        {
                            var receivedBatches = await _batchService.ReceiveBatchesInTransactionAsync(
                                tenantId,
                                order.BranchId ?? order.Warehouse?.OwnerBranchId ?? order.Warehouse?.BranchId,
                                order.WarehouseId,
                                orderItem.Product,
                                wholeReceivedQty,
                                orderItem.UnitCost,
                                splits,
                                "GOODS_RECEIPT",
                                order.Id,
                                supplierIdForBatch,
                                actorName,
                                canOverrideExpired,
                                ct);

                            foreach (var (batch, batchQty) in receivedBatches)
                            {
                                movement.Items.Add(new StockMovementItem
                                {
                                    Id = Guid.NewGuid(),
                                    TenantId = tenantId,
                                    MovementId = movementId,
                                    ProductId = orderItem.ProductId,
                                    BatchId = batch.Id,
                                    Quantity = (int)Math.Round(batchQty, MidpointRounding.AwayFromZero),
                                    UnitCost = orderItem.UnitCost
                                });
                            }
                        }
                        catch (BatchOperationException ex)
                        {
                            await tx.RollbackAsync(ct);
                            return Fail<GoodsReceiptOrderDto>(ex.StatusCode, ex.ErrorCode, ex.Domain, ex.Metadata);
                        }
                    }
                    else
                    {
                        movement.Items.Add(new StockMovementItem
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            MovementId = movementId,
                            ProductId = orderItem.ProductId,
                            Quantity = wholeReceivedQty,
                            UnitCost = orderItem.UnitCost
                        });
                    }

                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionId = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = orderItem.ProductId,
                        WarehouseId = order.WarehouseId,
                        QuantityChange = wholeReceivedQty,
                        TransactionType = "PURCHASE_RECEIPT",
                        Reason = $"استلام مخزني فعلي - {order.ReceiptNumber} ({order.SourceReference})",
                        ReferenceUserId = actorReference,
                        Notes = !string.IsNullOrWhiteSpace(reqItem.Notes) ? reqItem.Notes.Trim() : order.SupplierName,
                        CreatedAt = nowUtc
                    });

                    foreach (var sn in serials.Take(wholeReceivedQty))
                    {
                        _context.ProductSerials.Add(new ProductSerial
                        {
                            TenantId = tenantId,
                            SerialNumber = sn,
                            ProductId = orderItem.ProductId,
                            WarehouseId = order.WarehouseId,
                            Status = "InStock",
                            PurchaseBillId = order.PurchaseBillId,
                            PurchaseBillItemId = orderItem.PurchaseBillItemId,
                            SupplierName = order.SupplierName,
                            PurchaseDate = nowUtc,
                            UnitCost = orderItem.UnitCost,
                            WarrantyMonths = Math.Max(0, orderItem.WarrantyMonths),
                            CreatedAt = nowUtc,
                            UpdatedAt = nowUtc
                        });
                    }
                }
            }

            if (movement.Items.Count > 0)
            {
                _context.StockMovements.Add(movement);
            }

            order.Status = GoodsReceiptStatuses.Received;
            order.HasDiscrepancy = hasAnyDiscrepancy;
            order.ReceivedByUserId = actorUserId;
            order.ReceivedByName = actorName;
            order.ReceivedAtUtc = nowUtc;
            order.UpdatedAtUtc = nowUtc;
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                order.Notes = request.Notes.Trim();
            }

            if (order.PurchaseBillId.HasValue && order.PurchaseBillId.Value != Guid.Empty)
            {
                var linkedBill = await _context.PurchaseBills
                    .FirstOrDefaultAsync(b => b.Id == order.PurchaseBillId.Value && b.TenantId == tenantId, ct);
                if (linkedBill != null)
                {
                    linkedBill.ReceivingStatus = hasAnyDiscrepancy
                        ? PurchaseReceivingStatuses.ReceivedWithDiscrepancy
                        : PurchaseReceivingStatuses.Received;
                    linkedBill.HasReceivingDiscrepancy = hasAnyDiscrepancy;
                }
            }

            _auditLogService.QueueLog(
                action: "GOODS_RECEIPT_CONFIRMED",
                entityName: "goods_receipt_orders",
                entityId: order.ReceiptNumber,
                oldValues: new { status = GoodsReceiptStatuses.PendingReceipt },
                newValues: new
                {
                    status = order.Status,
                    warehouseId = order.WarehouseId,
                    sourceReference = order.SourceReference,
                    hasDiscrepancy = hasAnyDiscrepancy,
                    receivedBy = actorName,
                    receivedByUserId = actorUserId
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorReference,
                usernameOverride: actorName);

            if (hasAnyDiscrepancy)
            {
                _auditLogService.QueueLog(
                    action: "PURCHASE_RECEIVING_DISCREPANCY",
                    entityName: "purchase_bills",
                    entityId: order.SourceReference,
                    oldValues: null,
                    newValues: new
                    {
                        receiptNumber = order.ReceiptNumber,
                        warehouseId = order.WarehouseId,
                        discrepancies = discrepancyDetails,
                        reportedBy = actorName
                    },
                    tenantIdOverride: tenantId,
                    userIdOverride: actorReference,
                    usernameOverride: actorName);
            }

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, order.Id.ToString());
                if (order.PurchaseBillId.HasValue)
                {
                    await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, order.PurchaseBillId.Value.ToString());
                }
            }

            return Ok(MapBlindDto(order));
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public static GoodsReceiptOrderDto MapBlindDto(
        GoodsReceiptOrder order,
        string? createdByDisplayName = null,
        string? receivedByDisplayName = null) => new(
        Id: order.Id,
        ReceiptNumber: order.ReceiptNumber,
        PurchaseBillId: order.PurchaseBillId,
        SourceType: order.SourceType,
        SourceReference: order.SourceReference,
        SupplierName: order.SupplierName,
        WarehouseId: order.WarehouseId,
        WarehouseName: order.Warehouse?.Name ?? string.Empty,
        Status: order.Status,
        HasDiscrepancy: order.HasDiscrepancy,
        Notes: order.Notes,
        CreatedByName: !string.IsNullOrWhiteSpace(createdByDisplayName) ? createdByDisplayName : order.CreatedByName,
        ReceivedByName: receivedByDisplayName ?? order.ReceivedByName,
        ReceivedAtUtc: order.ReceivedAtUtc,
        CreatedAtUtc: order.CreatedAtUtc,
        Items: order.Items
            .OrderBy(i => i.Product?.Sku ?? string.Empty)
            .Select(i => new GoodsReceiptItemDto(
                Id: i.Id,
                PurchaseBillItemId: i.PurchaseBillItemId,
                ProductId: i.ProductId,
                Sku: i.Product?.Sku ?? string.Empty,
                Barcode: i.Product?.Barcode,
                ProductName: i.Product?.Name ?? string.Empty,
                UnitOfMeasure: i.Product?.UnitOfMeasure ?? "قطعة",
                OrderedQuantity: i.OrderedQuantity,
                ReceivedQuantity: i.ReceivedQuantity,
                DiscrepancyQuantity: i.DiscrepancyQuantity,
                ShelfLocation: i.ShelfLocation,
                RequiresSerialNumber: i.RequiresSerialNumber,
                WarrantyMonths: i.WarrantyMonths,
                SerialNumbers: DeserializeSerialList(i.SerialNumbersJson),
                Notes: i.Notes,
                HasExpiryDate: i.Product?.HasExpiryDate ?? false,
                BatchSplits: DeserializeBatchSplits(i.BatchSplitsJson)))
            .ToList());

    private static List<string> NormalizeSerialList(IEnumerable<string>? raw)
    {
        if (raw == null) return new List<string>();
        return raw
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> DeserializeSerialList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<string>();
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static List<BatchSplitInputDto> DeserializeBatchSplits(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<BatchSplitInputDto>();
        try
        {
            return JsonSerializer.Deserialize<List<BatchSplitInputDto>>(json) ?? new List<BatchSplitInputDto>();
        }
        catch
        {
            return new List<BatchSplitInputDto>();
        }
    }

    private static GoodsReceiptServiceResult<T> Ok<T>(T data) =>
        new(true, StatusCodes.Status200OK, Data: data);

    private static GoodsReceiptServiceResult<T> Fail<T>(
        int statusCode,
        string errorCode,
        string domain,
        Dictionary<string, object>? metadata = null) =>
        new(false, statusCode, errorCode, domain, Metadata: metadata);
}
