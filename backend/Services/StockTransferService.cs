using System.Security.Claims;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ERP.Warehouse.Api.Services;

public sealed record CreateStockTransferItemRequestDto(
    Guid ProductId,
    int Quantity,
    Guid? BatchId = null);

public sealed record CreateStockTransferRequestDto(
    Guid? FromBranchId,
    Guid FromWarehouseId,
    Guid ToBranchId,
    Guid ToWarehouseId,
    List<CreateStockTransferItemRequestDto> Items,
    string? Notes = null);

public sealed record CancelStockTransferRequestDto(string? Reason = null);

public sealed record StockTransferItemDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    string Sku,
    int Quantity,
    decimal? UnitCost);

public sealed record StockTransferDto(
    Guid Id,
    string TransferNumber,
    Guid FromBranchId,
    string FromBranchCode,
    string FromBranchName,
    Guid FromWarehouseId,
    string FromWarehouseName,
    Guid ToBranchId,
    string ToBranchCode,
    string ToBranchName,
    Guid ToWarehouseId,
    string ToWarehouseName,
    string Status,
    string? Notes,
    string DispatchedBy,
    DateTime DispatchedAtUtc,
    string? ReceivedBy,
    DateTime? ReceivedAtUtc,
    string? CancelledBy,
    DateTime? CancelledAtUtc,
    string? CancelReason,
    DateTime CreatedAtUtc,
    IReadOnlyList<StockTransferItemDto> Items);

public sealed record StockTransferListResponseDto(
    IReadOnlyList<StockTransferDto> Transfers,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record TransferServiceResult<T>(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode = null,
    string? Domain = null,
    T? Data = default,
    Dictionary<string, object>? Metadata = null);

public interface IStockTransferService
{
    Task<TransferServiceResult<StockTransferListResponseDto>> GetTransfersAsync(
        string? status = null,
        Guid? branchId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default);

    Task<TransferServiceResult<StockTransferDto>> DispatchTransferAsync(
        CreateStockTransferRequestDto request,
        CancellationToken ct = default);

    Task<TransferServiceResult<StockTransferDto>> ReceiveTransferAsync(
        Guid transferId,
        CancellationToken ct = default);

    Task<TransferServiceResult<StockTransferDto>> CancelTransferAsync(
        Guid transferId,
        string? reason = null,
        CancellationToken ct = default);
}

public sealed class StockTransferService : IStockTransferService
{
    private readonly AppDbContext _context;
    private readonly IBranchContextService _branchContext;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IAuditLogService? _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IInventoryBatchService _batchService;

    public StockTransferService(
        AppDbContext context,
        IBranchContextService branchContext,
        ITenantSequenceGenerator sequenceGenerator,
        IHttpContextAccessor httpContextAccessor,
        IInventoryBatchService batchService,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _branchContext = branchContext;
        _sequenceGenerator = sequenceGenerator;
        _httpContextAccessor = httpContextAccessor;
        _batchService = batchService;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
    }

    public async Task<TransferServiceResult<StockTransferListResponseDto>> GetTransfersAsync(
        string? status = null,
        Guid? branchId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var access = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return Fail<StockTransferListResponseDto>(access.HttpStatusCode, access.ErrorCode!, access.Domain!);
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _context.StockTransfers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(t => t.FromBranch)
            .Include(t => t.ToBranch)
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Items)
                .ThenInclude(i => i.Product)
            .Where(t => t.TenantId == access.TenantId);

        if (access.EffectiveBranchId.HasValue)
        {
            var bid = access.EffectiveBranchId.Value;
            query = query.Where(t => t.FromBranchId == bid || t.ToBranchId == bid);
        }
        else if (!access.AllBranchesAllowed)
        {
            var allowed = access.AllowedBranchIds;
            query = query.Where(t => allowed.Contains(t.FromBranchId) || allowed.Contains(t.ToBranchId));
        }

        var restrictedWhs = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(access.TenantId, ct);
        if (restrictedWhs != null)
        {
            query = query.Where(t => restrictedWhs.Contains(t.FromWarehouseId) || restrictedWhs.Contains(t.ToWarehouseId));
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normStatus = status.Trim();
            query = query.Where(t => t.Status == normStatus);
        }

        var totalCount = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new TransferServiceResult<StockTransferListResponseDto>(
            true,
            StatusCodes.Status200OK,
            Data: new StockTransferListResponseDto(
                rows.Select(MapDto).ToList(),
                totalCount,
                page,
                pageSize));
    }

    public async Task<TransferServiceResult<StockTransferDto>> DispatchTransferAsync(
        CreateStockTransferRequestDto request,
        CancellationToken ct = default)
    {
        if (request == null || request.Items == null || request.Items.Count == 0)
        {
            return Fail<StockTransferDto>(StatusCodes.Status400BadRequest, "ERR_TRANSFER_ITEMS_REQUIRED", "INVENTORY");
        }

        if (request.Items.Any(i => i.ProductId == Guid.Empty || i.Quantity <= 0))
        {
            return Fail<StockTransferDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_QUANTITY", "INVENTORY");
        }

        if (request.Items.Select(i => i.ProductId).Distinct().Count() != request.Items.Count)
        {
            return Fail<StockTransferDto>(StatusCodes.Status400BadRequest, "ERR_DUPLICATE_TRANSFER_ITEM", "INVENTORY");
        }

        if (request.FromWarehouseId == Guid.Empty || request.ToWarehouseId == Guid.Empty || request.ToBranchId == Guid.Empty)
        {
            return Fail<StockTransferDto>(StatusCodes.Status400BadRequest, "ERR_INVALID_TRANSFER_ROUTE", "INVENTORY");
        }

        if (request.FromWarehouseId == request.ToWarehouseId)
        {
            return Fail<StockTransferDto>(StatusCodes.Status400BadRequest, "ERR_SAME_TRANSFER_WAREHOUSE", "INVENTORY");
        }

        var fromAccess = await _branchContext.ResolveBranchContextAsync(request.FromBranchId, requireSingleBranch: true, ct);
        if (!fromAccess.Success)
        {
            return Fail<StockTransferDto>(fromAccess.HttpStatusCode, fromAccess.ErrorCode!, fromAccess.Domain!);
        }

        var tenantId = fromAccess.TenantId;
        var fromBranchId = fromAccess.EffectiveBranchId!.Value;

        var toBranch = await _context.Branches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == request.ToBranchId && b.TenantId == tenantId, ct);
        if (toBranch == null)
        {
            return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_BRANCH_NOT_FOUND", "BRANCH");
        }
        if (!toBranch.IsActive)
        {
            return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_BRANCH_INACTIVE", "BRANCH");
        }

        var fromWarehouse = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.FromWarehouseId && w.TenantId == tenantId && w.IsActive, ct);
        if (fromWarehouse == null)
        {
            return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
        }

        var toWarehouse = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.ToWarehouseId && w.TenantId == tenantId && w.IsActive, ct);
        if (toWarehouse == null)
        {
            return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_WAREHOUSE_NOT_FOUND", "INVENTORY");
        }

        var explicitRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(tenantId, ct);
        if (explicitRestriction != null && !explicitRestriction.Contains(fromWarehouse.Id))
        {
            return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY");
        }

        var fromScope = await _branchContext.ResolveAccessibleWarehousesAsync(tenantId, fromBranchId, applyUserWarehouseRestriction: true, ct);
        if (!fromScope.AccessibleWarehouseIds.Contains(fromWarehouse.Id))
        {
            return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", "BRANCH");
        }

        var toScope = await _branchContext.ResolveAccessibleWarehousesAsync(tenantId, toBranch.Id, applyUserWarehouseRestriction: false, ct);
        if (!toScope.AccessibleWarehouseIds.Contains(toWarehouse.Id))
        {
            return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", "BRANCH");
        }

        var sortedItems = request.Items.OrderBy(i => i.ProductId).ToList();
        var productIds = sortedItems.Select(i => i.ProductId).ToList();
        var productsById = await _context.Products
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && productIds.Contains(p.Id) && p.IsActive)
            .ToDictionaryAsync(p => p.Id, ct);

        if (productsById.Count != productIds.Count)
        {
            return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_PRODUCT_NOT_FOUND", "INVENTORY");
        }

        var actorName = ResolveActorName();
        var nowUtc = DateTime.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var transferId = Guid.NewGuid();
            var transferItems = new List<StockTransferItem>();
            var movementItems = new List<StockMovementItem>();

            foreach (var reqItem in sortedItems)
            {
                var stockRow = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"
                        SELECT * FROM warehouse_stock
                        WHERE tenant_id = {tenantId}
                          AND warehouse_id = {fromWarehouse.Id}
                          AND product_id = {reqItem.ProductId}
                        FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);

                var available = (stockRow?.Quantity ?? 0) - (stockRow?.ReservedQuantity ?? 0);
                var prod = productsById[reqItem.ProductId];

                if (stockRow == null || available < reqItem.Quantity)
                {
                    await tx.RollbackAsync(ct);
                    return new TransferServiceResult<StockTransferDto>(
                        false,
                        StatusCodes.Status422UnprocessableEntity,
                        "ERR_INSUFFICIENT_STOCK",
                        "INVENTORY",
                        Metadata: new Dictionary<string, object>
                        {
                            ["productId"] = reqItem.ProductId,
                            ["sku"] = prod.Sku,
                            ["requested"] = reqItem.Quantity,
                            ["available"] = available
                        });
                }

                stockRow.Quantity -= reqItem.Quantity;

                if (prod.HasExpiryDate)
                {
                    try
                    {
                        var batchPlan = await _batchService.AllocateBatchesInTransactionAsync(
                            tenantId,
                            fromWarehouse.Id,
                            prod,
                            reqItem.Quantity,
                            BatchAllocationDocumentTypes.StockTransfer,
                            transferId,
                            null,
                            reqItem.BatchId,
                            null,
                            reserveOnly: false,
                            requestExpiredOverride: false,
                            userHasExpiredOverridePermission: false,
                            actorName: actorName,
                            ct: ct);

                        foreach (var alloc in batchPlan.Allocations)
                        {
                            var allocQty = (int)Math.Round(alloc.Quantity, MidpointRounding.AwayFromZero);
                            transferItems.Add(new StockTransferItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                ProductId = prod.Id,
                                BatchId = alloc.BatchId,
                                Quantity = allocQty,
                                UnitCost = alloc.UnitCost
                            });
                            movementItems.Add(new StockMovementItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantId,
                                ProductId = prod.Id,
                                BatchId = alloc.BatchId,
                                Quantity = allocQty,
                                UnitCost = alloc.UnitCost
                            });
                        }
                    }
                    catch (BatchOperationException ex)
                    {
                        await tx.RollbackAsync(ct);
                        return new TransferServiceResult<StockTransferDto>(
                            false,
                            ex.StatusCode,
                            ex.ErrorCode,
                            ex.Domain,
                            Metadata: ex.Metadata);
                    }
                }
                else
                {
                    transferItems.Add(new StockTransferItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = prod.Id,
                        Quantity = reqItem.Quantity,
                        UnitCost = prod.CostPrice
                    });
                    movementItems.Add(new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ProductId = prod.Id,
                        Quantity = reqItem.Quantity,
                        UnitCost = prod.CostPrice
                    });
                }
            }

            var transferNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.StockTransfer, ct);
            var transfer = new StockTransfer
            {
                Id = transferId,
                TenantId = tenantId,
                TransferNumber = transferNumber,
                FromBranchId = fromBranchId,
                FromWarehouseId = fromWarehouse.Id,
                ToBranchId = toBranch.Id,
                ToWarehouseId = toWarehouse.Id,
                Status = StockTransferStatuses.InTransit,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                DispatchedByUserId = fromAccess.UserId != Guid.Empty ? fromAccess.UserId : (Guid?)null,
                DispatchedBy = actorName,
                DispatchedAtUtc = nowUtc,
                CreatedAtUtc = nowUtc,
                Items = transferItems
            };

            _context.StockTransfers.Add(transfer);

            _context.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = fromBranchId,
                MovementNumber = $"{transferNumber}-OUT",
                MovementType = "OUT",
                FromWarehouseId = fromWarehouse.Id,
                ToWarehouseId = toWarehouse.Id,
                ReferenceType = "STOCK_TRANSFER_DISPATCH",
                ReferenceNumber = transferNumber,
                Notes = transfer.Notes ?? $"صرف تحويل مخزني {transferNumber}",
                CreatedBy = actorName,
                MovementDate = nowUtc,
                Items = movementItems
            });

            _auditLogService?.QueueLog(
                "STOCK_TRANSFER_DISPATCHED",
                "stock_transfers",
                transfer.Id.ToString(),
                newValues: new
                {
                    transfer.TransferNumber,
                    transfer.FromBranchId,
                    transfer.FromWarehouseId,
                    transfer.ToBranchId,
                    transfer.ToWarehouseId,
                    itemsCount = transferItems.Count
                });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishBranchInventoryUpdatedAsync(
                    tenantId,
                    fromBranchId,
                    toBranch.Id,
                    transfer.Id.ToString(),
                    ct);
            }

            var created = await LoadTransferDtoByIdAsync(tenantId, transfer.Id, ct);
            return new TransferServiceResult<StockTransferDto>(true, StatusCodes.Status201Created, Data: created);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<TransferServiceResult<StockTransferDto>> ReceiveTransferAsync(
        Guid transferId,
        CancellationToken ct = default)
    {
        var baseAccess = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!baseAccess.Success)
        {
            return Fail<StockTransferDto>(baseAccess.HttpStatusCode, baseAccess.ErrorCode!, baseAccess.Domain!);
        }

        var tenantId = baseAccess.TenantId;
        var actorName = ResolveActorName();
        var nowUtc = DateTime.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var transfer = await _context.StockTransfers
                .FromSqlInterpolated($"SELECT * FROM stock_transfers WHERE id = {transferId} AND tenant_id = {tenantId} FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (transfer == null)
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_TRANSFER_NOT_FOUND", "INVENTORY");
            }

            var toAccess = await _branchContext.ResolveBranchContextAsync(transfer.ToBranchId, requireSingleBranch: true, ct);
            if (!toAccess.Success)
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(toAccess.HttpStatusCode, toAccess.ErrorCode!, toAccess.Domain!);
            }

            var receiveWhRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(tenantId, ct);
            if (receiveWhRestriction != null && !receiveWhRestriction.Contains(transfer.ToWarehouseId))
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY");
            }

            if (!string.Equals(transfer.Status, StockTransferStatuses.InTransit, StringComparison.Ordinal))
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status409Conflict, "ERR_TRANSFER_ALREADY_FINALIZED", "INVENTORY");
            }

            var items = await _context.StockTransferItems
                .IgnoreQueryFilters()
                .Include(i => i.Product)
                .Where(i => i.TransferId == transfer.Id)
                .OrderBy(i => i.ProductId)
                .ToListAsync(ct);

            var batchIds = items.Where(i => i.BatchId.HasValue).Select(i => i.BatchId!.Value).Distinct().ToList();
            var sourceBatches = batchIds.Count > 0
                ? await _context.InventoryBatches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(b => b.TenantId == tenantId && batchIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, ct)
                : new Dictionary<Guid, InventoryBatch>();

            var transferBatchesToCreate = new List<(InventoryBatch SourceBatch, Product Product, decimal Quantity)>();
            foreach (var item in items)
            {
                if (item.BatchId.HasValue && item.Product != null && item.Product.HasExpiryDate &&
                    sourceBatches.TryGetValue(item.BatchId.Value, out var srcBatch))
                {
                    transferBatchesToCreate.Add((srcBatch, item.Product, item.Quantity));
                }
            }

            var createdDestBatches = transferBatchesToCreate.Count > 0
                ? await _batchService.TransferBatchesIntoDestinationInTransactionAsync(
                    tenantId,
                    transfer.ToBranchId,
                    transfer.ToWarehouseId,
                    transfer.Id,
                    transferBatchesToCreate,
                    ct)
                : Array.Empty<(InventoryBatch Batch, decimal Quantity)>();
            int destBatchIdx = 0;

            var movementItems = new List<StockMovementItem>();
            foreach (var item in items)
            {
                var destStock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"
                        SELECT * FROM warehouse_stock
                        WHERE tenant_id = {tenantId}
                          AND warehouse_id = {transfer.ToWarehouseId}
                          AND product_id = {item.ProductId}
                        FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);

                if (destStock == null)
                {
                    _context.WarehouseStocks.Add(new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = transfer.ToWarehouseId,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        ReservedQuantity = 0,
                        LastCountedAt = nowUtc
                    });
                }
                else
                {
                    destStock.Quantity += item.Quantity;
                }

                Guid? destBatchId = null;
                if (item.BatchId.HasValue && item.Product != null && item.Product.HasExpiryDate &&
                    destBatchIdx < createdDestBatches.Count)
                {
                    destBatchId = createdDestBatches[destBatchIdx].Batch.Id;
                    destBatchIdx++;
                }

                movementItems.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = item.ProductId,
                    BatchId = destBatchId,
                    Quantity = item.Quantity,
                    UnitCost = item.UnitCost
                });
            }

            transfer.Status = StockTransferStatuses.Completed;
            transfer.ReceivedByUserId = toAccess.UserId != Guid.Empty ? toAccess.UserId : (Guid?)null;
            transfer.ReceivedBy = actorName;
            transfer.ReceivedAtUtc = nowUtc;

            _context.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = transfer.ToBranchId,
                MovementNumber = $"{transfer.TransferNumber}-IN",
                MovementType = "IN",
                FromWarehouseId = transfer.FromWarehouseId,
                ToWarehouseId = transfer.ToWarehouseId,
                ReferenceType = "STOCK_TRANSFER_RECEIVE",
                ReferenceNumber = transfer.TransferNumber,
                Notes = transfer.Notes ?? $"استلام تحويل مخزني {transfer.TransferNumber}",
                CreatedBy = actorName,
                MovementDate = nowUtc,
                Items = movementItems
            });

            _auditLogService?.QueueLog(
                "STOCK_TRANSFER_RECEIVED",
                "stock_transfers",
                transfer.Id.ToString(),
                newValues: new { transfer.TransferNumber, transfer.ToBranchId, transfer.ToWarehouseId });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishBranchInventoryUpdatedAsync(
                    tenantId,
                    transfer.FromBranchId,
                    transfer.ToBranchId,
                    transfer.Id.ToString(),
                    ct);
            }

            var updated = await LoadTransferDtoByIdAsync(tenantId, transfer.Id, ct);
            return new TransferServiceResult<StockTransferDto>(true, StatusCodes.Status200OK, Data: updated);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<TransferServiceResult<StockTransferDto>> CancelTransferAsync(
        Guid transferId,
        string? reason = null,
        CancellationToken ct = default)
    {
        var access = await _branchContext.ResolveBranchContextAsync(null, requireSingleBranch: false, ct, allowAllBranchesMode: true);
        if (!access.Success)
        {
            return Fail<StockTransferDto>(access.HttpStatusCode, access.ErrorCode!, access.Domain!);
        }

        var tenantId = access.TenantId;
        var actorName = ResolveActorName();
        var nowUtc = DateTime.UtcNow;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var transfer = await _context.StockTransfers
                .FromSqlInterpolated($"SELECT * FROM stock_transfers WHERE id = {transferId} AND tenant_id = {tenantId} FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (transfer == null)
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status404NotFound, "ERR_TRANSFER_NOT_FOUND", "INVENTORY");
            }

            if (!access.AllBranchesAllowed &&
                !access.AllowedBranchIds.Contains(transfer.FromBranchId) &&
                !access.AllowedBranchIds.Contains(transfer.ToBranchId))
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_BRANCH_ACCESS_DENIED", "BRANCH");
            }

            var cancelWhRestriction = await _branchContext.GetExplicitUserWarehouseRestrictionAsync(tenantId, ct);
            if (cancelWhRestriction != null &&
                !cancelWhRestriction.Contains(transfer.FromWarehouseId) &&
                !cancelWhRestriction.Contains(transfer.ToWarehouseId))
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status403Forbidden, "ERR_WAREHOUSE_ACCESS_DENIED", "INVENTORY");
            }

            if (!string.Equals(transfer.Status, StockTransferStatuses.InTransit, StringComparison.Ordinal))
            {
                await tx.RollbackAsync(ct);
                return Fail<StockTransferDto>(StatusCodes.Status409Conflict, "ERR_TRANSFER_ALREADY_FINALIZED", "INVENTORY");
            }

            var items = await _context.StockTransferItems
                .IgnoreQueryFilters()
                .Include(i => i.Product)
                .Where(i => i.TransferId == transfer.Id)
                .OrderBy(i => i.ProductId)
                .ToListAsync(ct);

            var cancelBatchIds = items.Where(i => i.BatchId.HasValue).Select(i => i.BatchId!.Value).Distinct().ToList();
            var cancelBatches = cancelBatchIds.Count > 0
                ? await _context.InventoryBatches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(b => b.TenantId == tenantId && cancelBatchIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, ct)
                : new Dictionary<Guid, InventoryBatch>();

            var restoreBatchItems = new List<(InventoryBatch SourceBatch, Product Product, decimal Quantity)>();
            foreach (var item in items)
            {
                if (item.BatchId.HasValue && item.Product != null && item.Product.HasExpiryDate &&
                    cancelBatches.TryGetValue(item.BatchId.Value, out var srcBatch))
                {
                    restoreBatchItems.Add((srcBatch, item.Product, item.Quantity));
                }
            }

            var restoredBatches = restoreBatchItems.Count > 0
                ? await _batchService.TransferBatchesIntoDestinationInTransactionAsync(
                    tenantId,
                    transfer.FromBranchId,
                    transfer.FromWarehouseId,
                    transfer.Id,
                    restoreBatchItems,
                    ct)
                : Array.Empty<(InventoryBatch Batch, decimal Quantity)>();
            int restoreIdx = 0;

            var movementItems = new List<StockMovementItem>();
            foreach (var item in items)
            {
                var sourceStock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"
                        SELECT * FROM warehouse_stock
                        WHERE tenant_id = {tenantId}
                          AND warehouse_id = {transfer.FromWarehouseId}
                          AND product_id = {item.ProductId}
                        FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);

                if (sourceStock == null)
                {
                    _context.WarehouseStocks.Add(new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = transfer.FromWarehouseId,
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        ReservedQuantity = 0,
                        LastCountedAt = nowUtc
                    });
                }
                else
                {
                    sourceStock.Quantity += item.Quantity;
                }

                Guid? restoredBatchId = null;
                if (item.BatchId.HasValue && item.Product != null && item.Product.HasExpiryDate &&
                    restoreIdx < restoredBatches.Count)
                {
                    restoredBatchId = restoredBatches[restoreIdx].Batch.Id;
                    restoreIdx++;
                }

                movementItems.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = item.ProductId,
                    BatchId = restoredBatchId,
                    Quantity = item.Quantity,
                    UnitCost = item.UnitCost
                });
            }

            transfer.Status = StockTransferStatuses.Cancelled;
            transfer.CancelledByUserId = access.UserId != Guid.Empty ? access.UserId : (Guid?)null;
            transfer.CancelledBy = actorName;
            transfer.CancelledAtUtc = nowUtc;
            transfer.CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

            _context.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = transfer.FromBranchId,
                MovementNumber = $"{transfer.TransferNumber}-REV",
                MovementType = "IN",
                FromWarehouseId = transfer.ToWarehouseId,
                ToWarehouseId = transfer.FromWarehouseId,
                ReferenceType = "STOCK_TRANSFER_CANCEL",
                ReferenceNumber = transfer.TransferNumber,
                Notes = transfer.CancelReason ?? $"إلغاء وإرجاع تحويل مخزني {transfer.TransferNumber}",
                CreatedBy = actorName,
                MovementDate = nowUtc,
                Items = movementItems
            });

            _auditLogService?.QueueLog(
                "STOCK_TRANSFER_CANCELLED",
                "stock_transfers",
                transfer.Id.ToString(),
                newValues: new { transfer.TransferNumber, transfer.CancelReason });

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_realtimePublisher != null)
            {
                await _realtimePublisher.PublishBranchInventoryUpdatedAsync(
                    tenantId,
                    transfer.FromBranchId,
                    transfer.ToBranchId,
                    transfer.Id.ToString(),
                    ct);
            }

            var updated = await LoadTransferDtoByIdAsync(tenantId, transfer.Id, ct);
            return new TransferServiceResult<StockTransferDto>(true, StatusCodes.Status200OK, Data: updated);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    private async Task<StockTransferDto?> LoadTransferDtoByIdAsync(Guid tenantId, Guid transferId, CancellationToken ct)
    {
        var row = await _context.StockTransfers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(t => t.FromBranch)
            .Include(t => t.ToBranch)
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Items)
                .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(t => t.Id == transferId && t.TenantId == tenantId, ct);

        return row == null ? null : MapDto(row);
    }

    private StockTransferDto MapDto(StockTransfer t)
    {
        var canViewCost = ERP.Warehouse.Api.Controllers.ProductsController.HasCostPricePermission(_httpContextAccessor.HttpContext?.User);
        return new StockTransferDto(
            Id: t.Id,
            TransferNumber: t.TransferNumber,
            FromBranchId: t.FromBranchId,
            FromBranchCode: t.FromBranch?.Code ?? string.Empty,
            FromBranchName: t.FromBranch?.Name ?? string.Empty,
            FromWarehouseId: t.FromWarehouseId,
            FromWarehouseName: t.FromWarehouse?.Name ?? string.Empty,
            ToBranchId: t.ToBranchId,
            ToBranchCode: t.ToBranch?.Code ?? string.Empty,
            ToBranchName: t.ToBranch?.Name ?? string.Empty,
            ToWarehouseId: t.ToWarehouseId,
            ToWarehouseName: t.ToWarehouse?.Name ?? string.Empty,
            Status: t.Status,
            Notes: t.Notes,
            DispatchedBy: t.DispatchedBy,
            DispatchedAtUtc: t.DispatchedAtUtc,
            ReceivedBy: t.ReceivedBy,
            ReceivedAtUtc: t.ReceivedAtUtc,
            CancelledBy: t.CancelledBy,
            CancelledAtUtc: t.CancelledAtUtc,
            CancelReason: t.CancelReason,
            CreatedAtUtc: t.CreatedAtUtc,
            Items: t.Items.Select(i => new StockTransferItemDto(
                Id: i.Id,
                ProductId: i.ProductId,
                ProductName: i.Product?.Name ?? string.Empty,
                Sku: i.Product?.Sku ?? string.Empty,
                Quantity: i.Quantity,
                UnitCost: canViewCost ? i.UnitCost : null)).ToList());
    }

    private string ResolveActorName()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return user?.FindFirst("full_name")?.Value
            ?? user?.FindFirst(ClaimTypes.Name)?.Value
            ?? user?.FindFirst("username")?.Value
            ?? "System";
    }

    private static TransferServiceResult<T> Fail<T>(int statusCode, string errorCode, string domain) =>
        new(false, statusCode, errorCode, domain);
}
