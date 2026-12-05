using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IDefectiveItemsService
{
    Task<List<DefectiveItemDto>> GetDefectiveItemsAsync(string? status = null, int limit = 200, CancellationToken ct = default);
    Task<ServiceOperationResult<DefectiveItemDto>> CreateDefectiveItemAsync(CreateDefectiveItemRequest request, string actorName, CancellationToken ct = default);
    Task<ServiceOperationResult<DefectiveItemDto>> UpdateStatusAsync(Guid id, UpdateDefectiveItemStatusRequest request, string actorName, CancellationToken ct = default);
}

public sealed class ServiceOperationResult<T>
{
    public bool Success { get; init; }
    public int StatusCode { get; init; } = 200;
    public string? ErrorCode { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
    public T? Data { get; init; }

    public static ServiceOperationResult<T> Ok(T data) => new() { Success = true, StatusCode = 200, Data = data };
    public static ServiceOperationResult<T> Fail(string errorCode, int statusCode = 400, Dictionary<string, object>? metadata = null) =>
        new() { Success = false, StatusCode = statusCode, ErrorCode = errorCode, Metadata = metadata };
}

public class DefectiveItemsService : IDefectiveItemsService
{
    private readonly AppDbContext _context;
    private readonly ITenantProvider _tenantProvider;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<DefectiveItemsService> _logger;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    public DefectiveItemsService(
        AppDbContext context,
        ITenantProvider tenantProvider,
        IAuditLogService auditLogService,
        ILogger<DefectiveItemsService> logger,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _tenantProvider = tenantProvider;
        _auditLogService = auditLogService;
        _logger = logger;
        _profitabilityCache = profitabilityCache;
    }

    public async Task<List<DefectiveItemDto>> GetDefectiveItemsAsync(
        string? status = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        var cappedLimit = Math.Clamp(limit, 1, 500);
        var query = _context.DefectiveItems
            .Include(d => d.Warehouse)
            .Include(d => d.RmaReturn)
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = status.Trim().ToUpperInvariant();
            query = query.Where(d => d.Status == normalized);
        }

        var items = await query
            .OrderByDescending(d => d.CreatedAt)
            .Take(cappedLimit)
            .ToListAsync(ct);

        return items.Select(MapToDto).ToList();
    }

    public async Task<ServiceOperationResult<DefectiveItemDto>> CreateDefectiveItemAsync(
        CreateDefectiveItemRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        if (request.Quantity <= 0)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_INVALID_QUANTITY", 400);
        }
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_DEFECTIVE_REASON_REQUIRED", 400);
        }

        var sourceType = (request.SourceType ?? DefectiveItemSourceTypes.DirectEntry).Trim().ToUpperInvariant();
        if (sourceType != DefectiveItemSourceTypes.WarehouseDamage && sourceType != DefectiveItemSourceTypes.DirectEntry)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_INVALID_DEFECTIVE_SOURCE", 400);
        }

        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_TENANT_CONTEXT_REQUIRED", 400);
        }

        var product = await _context.Products
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.ProductId && p.IsActive, ct);
        if (product == null)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_PRODUCT_NOT_FOUND", 404);
        }

        if (sourceType == DefectiveItemSourceTypes.WarehouseDamage && product.IsBundle)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_BUNDLE_NO_PHYSICAL_STOCK", 400);
        }

        Models.Warehouse? warehouse = null;
        if (sourceType == DefectiveItemSourceTypes.WarehouseDamage)
        {
            if (!request.WarehouseId.HasValue || request.WarehouseId.Value == Guid.Empty)
            {
                return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", 400);
            }
            warehouse = await _context.Warehouses
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == request.WarehouseId.Value && w.IsActive, ct);
            if (warehouse == null)
            {
                return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", 404);
            }
        }
        else if (request.WarehouseId.HasValue && request.WarehouseId.Value != Guid.Empty)
        {
            warehouse = await _context.Warehouses
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == request.WarehouseId.Value && w.IsActive, ct);
        }

        var now = DateTimeOffset.UtcNow;
        var nowUtc = now.UtcDateTime;

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            if (sourceType == DefectiveItemSourceTypes.WarehouseDamage && warehouse != null)
            {
                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                        WHERE tenant_id = {tenantId.Value} AND warehouse_id = {warehouse.Id} AND product_id = {product.Id}
                        FOR UPDATE")
                    .SingleOrDefaultAsync(ct);

                var available = (stock?.Quantity ?? 0) - (stock?.ReservedQuantity ?? 0);
                if (stock == null || available < request.Quantity)
                {
                    await tx.RollbackAsync(ct);
                    return ServiceOperationResult<DefectiveItemDto>.Fail(
                        "ERR_INSUFFICIENT_STOCK",
                        400,
                        new Dictionary<string, object>
                        {
                            ["productId"] = product.Id,
                            ["requested"] = request.Quantity,
                            ["available"] = Math.Max(0, available)
                        });
                }

                stock.Quantity -= request.Quantity;
                stock.LastCountedAt = nowUtc;

                var movement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    MovementNumber = $"DEF-{nowUtc:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    MovementType = "ADJUSTMENT",
                    FromWarehouseId = warehouse.Id,
                    ReferenceType = "DEFECTIVE_QUARANTINE",
                    Notes = request.Reason.Trim(),
                    CreatedBy = actorName,
                    MovementDate = nowUtc
                };
                movement.Items.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    Quantity = request.Quantity,
                    UnitCost = product.CostPrice
                });
                _context.StockMovements.Add(movement);

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    WarehouseId = warehouse.Id,
                    QuantityChange = -request.Quantity,
                    TransactionType = "DAMAGED_QUARANTINE",
                    Reason = request.Reason.Trim(),
                    ReferenceUserId = actorName,
                    Notes = request.Notes?.Trim(),
                    CreatedAt = nowUtc
                });
            }

            if (!string.IsNullOrWhiteSpace(request.SerialNumber))
            {
                var normSerial = request.SerialNumber.Trim().ToLowerInvariant();
                var serial = await _context.ProductSerials
                    .FirstOrDefaultAsync(ps => ps.SerialNumber.ToLower() == normSerial && ps.ProductId == product.Id, ct);
                if (serial != null)
                {
                    serial.Status = "Defective";
                    serial.WarrantyStartDate = null;
                    serial.WarrantyEndDate = null;
                    serial.UpdatedAt = nowUtc;
                }
            }

            var entity = new DefectiveItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = product.Id,
                WarehouseId = warehouse?.Id,
                Sku = product.Sku,
                ProductName = product.Name,
                SerialNumber = string.IsNullOrWhiteSpace(request.SerialNumber) ? null : request.SerialNumber.Trim(),
                SourceType = sourceType,
                Quantity = request.Quantity,
                Reason = request.Reason.Trim(),
                Status = DefectiveItemStatuses.Defective,
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                CreatedBy = actorName,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.DefectiveItems.Add(entity);

            _auditLogService.QueueLog(
                action: "DEFECTIVE_ITEM_CREATED",
                entityName: "defective_items",
                entityId: entity.Id.ToString(),
                oldValues: null,
                newValues: new
                {
                    productName = entity.ProductName,
                    sku = entity.Sku,
                    quantity = entity.Quantity,
                    sourceType = entity.SourceType,
                    warehouseName = warehouse?.Name,
                    serialNumber = entity.SerialNumber,
                    reason = entity.Reason,
                    notes = entity.Notes
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_profitabilityCache != null && tenantId.HasValue && tenantId.Value != Guid.Empty)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(tenantId.Value, ct);
            }

            entity.Warehouse = warehouse;
            return ServiceOperationResult<DefectiveItemDto>.Ok(MapToDto(entity));
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed to create defective item for product {ProductId}", request.ProductId);
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_DEFECTIVE_CREATE_FAILED", 500);
        }
    }

    public async Task<ServiceOperationResult<DefectiveItemDto>> UpdateStatusAsync(
        Guid id,
        UpdateDefectiveItemStatusRequest request,
        string actorName,
        CancellationToken ct = default)
    {
        var nextStatus = (request.Status ?? string.Empty).Trim().ToUpperInvariant();
        if (nextStatus != DefectiveItemStatuses.Defective &&
            nextStatus != DefectiveItemStatuses.InMaintenance &&
            nextStatus != DefectiveItemStatuses.Scrapped &&
            nextStatus != DefectiveItemStatuses.RepairedRestocked)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_INVALID_DEFECTIVE_STATUS", 400);
        }

        var tenantId = _tenantProvider.CurrentTenantId;
        if (!tenantId.HasValue)
        {
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_TENANT_CONTEXT_REQUIRED", 400);
        }

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var entity = await _context.DefectiveItems
                .FromSqlInterpolated($@"SELECT * FROM defective_items
                    WHERE id = {id} AND tenant_id = {tenantId.Value}
                    FOR UPDATE")
                .SingleOrDefaultAsync(ct);

            if (entity == null)
            {
                await tx.RollbackAsync(ct);
                return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_DEFECTIVE_ITEM_NOT_FOUND", 404);
            }

            if (entity.Status == DefectiveItemStatuses.RepairedRestocked || entity.Status == DefectiveItemStatuses.Scrapped)
            {
                await tx.RollbackAsync(ct);
                return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_DEFECTIVE_ALREADY_FINALIZED", 409);
            }

            var prevStatus = entity.Status;
            var now = DateTimeOffset.UtcNow;
            var nowUtc = now.UtcDateTime;
            Models.Warehouse? restockWarehouse = null;

            if (nextStatus == DefectiveItemStatuses.RepairedRestocked)
            {
                var targetWarehouseId = request.WarehouseId ?? entity.WarehouseId;
                if (!targetWarehouseId.HasValue || targetWarehouseId.Value == Guid.Empty)
                {
                    await tx.RollbackAsync(ct);
                    return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", 400);
                }

                restockWarehouse = await _context.Warehouses
                    .AsNoTracking()
                    .FirstOrDefaultAsync(w => w.Id == targetWarehouseId.Value && w.IsActive, ct);
                if (restockWarehouse == null)
                {
                    await tx.RollbackAsync(ct);
                    return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_WAREHOUSE_NOT_FOUND", 404);
                }

                var product = await _context.Products
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == entity.ProductId, ct);
                if (product == null)
                {
                    await tx.RollbackAsync(ct);
                    return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_PRODUCT_NOT_FOUND", 404);
                }
                if (product.IsBundle)
                {
                    await tx.RollbackAsync(ct);
                    return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_BUNDLE_NO_PHYSICAL_STOCK", 400);
                }

                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                        WHERE tenant_id = {tenantId.Value} AND warehouse_id = {restockWarehouse.Id} AND product_id = {product.Id}
                        FOR UPDATE")
                    .SingleOrDefaultAsync(ct);

                if (stock == null)
                {
                    stock = new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = restockWarehouse.Id,
                        ProductId = product.Id,
                        Quantity = entity.Quantity,
                        ReservedQuantity = 0,
                        ShelfLocation = "A-01",
                        LastCountedAt = nowUtc
                    };
                    _context.WarehouseStocks.Add(stock);
                }
                else
                {
                    stock.Quantity += entity.Quantity;
                    stock.LastCountedAt = nowUtc;
                }

                var movement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    MovementNumber = $"REP-{nowUtc:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    MovementType = "IN",
                    ToWarehouseId = restockWarehouse.Id,
                    ReferenceNumber = entity.Id.ToString(),
                    ReferenceType = "DEFECTIVE_REPAIRED",
                    Notes = string.IsNullOrWhiteSpace(request.Notes) ? entity.Reason : request.Notes.Trim(),
                    CreatedBy = actorName,
                    MovementDate = nowUtc
                };
                movement.Items.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    Quantity = entity.Quantity,
                    UnitCost = product.CostPrice
                });
                _context.StockMovements.Add(movement);

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TenantId = tenantId,
                    ProductId = product.Id,
                    WarehouseId = restockWarehouse.Id,
                    QuantityChange = entity.Quantity,
                    TransactionType = "REPAIRED_RESTOCK",
                    Reason = entity.Reason,
                    ReferenceUserId = actorName,
                    Notes = request.Notes?.Trim(),
                    CreatedAt = nowUtc
                });

                if (!string.IsNullOrWhiteSpace(entity.SerialNumber))
                {
                    var normSerial = entity.SerialNumber.Trim().ToLowerInvariant();
                    var serial = await _context.ProductSerials
                        .FirstOrDefaultAsync(ps => ps.SerialNumber.ToLower() == normSerial && ps.ProductId == entity.ProductId, ct);
                    if (serial != null)
                    {
                        serial.Status = "InStock";
                        serial.WarehouseId = restockWarehouse.Id;
                        serial.UpdatedAt = nowUtc;
                    }
                }

                entity.WarehouseId = restockWarehouse.Id;
            }

            entity.Status = nextStatus;
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                entity.Notes = request.Notes.Trim();
            }
            entity.UpdatedAt = now;

            if (restockWarehouse == null && entity.WarehouseId.HasValue)
            {
                restockWarehouse = await _context.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == entity.WarehouseId.Value, ct);
            }

            _auditLogService.QueueLog(
                action: "DEFECTIVE_ITEM_STATUS_UPDATED",
                entityName: "defective_items",
                entityId: entity.Id.ToString(),
                oldValues: new { status = prevStatus },
                newValues: new
                {
                    status = nextStatus,
                    productName = entity.ProductName,
                    sku = entity.Sku,
                    quantity = entity.Quantity,
                    warehouseName = restockWarehouse?.Name,
                    notes = entity.Notes
                },
                tenantIdOverride: tenantId,
                userIdOverride: actorName,
                usernameOverride: actorName);

            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            entity.Warehouse = restockWarehouse;
            return ServiceOperationResult<DefectiveItemDto>.Ok(MapToDto(entity));
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed to update defective item status {DefectiveId}", id);
            return ServiceOperationResult<DefectiveItemDto>.Fail("ERR_DEFECTIVE_UPDATE_FAILED", 500);
        }
    }

    private static DefectiveItemDto MapToDto(DefectiveItem d) => new(
        Id: d.Id,
        ProductId: d.ProductId,
        Sku: d.Sku,
        ProductName: d.ProductName,
        WarehouseId: d.WarehouseId,
        WarehouseName: d.Warehouse?.Name,
        RmaReturnId: d.RmaReturnId,
        RmaNumber: d.RmaReturn?.RmaNumber,
        SerialNumber: d.SerialNumber,
        SourceType: d.SourceType,
        Quantity: d.Quantity,
        Reason: d.Reason,
        Status: d.Status,
        Notes: d.Notes,
        CreatedBy: d.CreatedBy,
        CreatedAt: d.CreatedAt,
        UpdatedAt: d.UpdatedAt
    );
}
