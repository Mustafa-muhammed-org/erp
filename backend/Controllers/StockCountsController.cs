using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public sealed record CreateStockCountItemRequestDto(
    Guid ProductId,
    int CountedQuantity,
    string? Notes = null);

public sealed record CreateStockCountDraftRequestDto(
    Guid WarehouseId,
    List<CreateStockCountItemRequestDto> Items,
    string? Notes = null,
    bool SubmitForApproval = true);

public sealed record ReviewStockCountRequestDto(string? Reason = null);

[Authorize]
[ApiController]
[Route("api/stock-counts")]
[Route("api/v1/stock-counts")]
public sealed class StockCountsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IBranchContextService _branchContext;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IAuditLogService _auditLogService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    public StockCountsController(
        AppDbContext context,
        IBranchContextService branchContext,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService auditLogService,
        IRealtimeEventPublisher? realtimePublisher = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _branchContext = branchContext;
        _sequenceGenerator = sequenceGenerator;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _profitabilityCache = profitabilityCache;
    }

    private string CurrentActorName =>
        User.FindFirst("full_name")?.Value
        ?? User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? "System";

    private Guid? CurrentActorUserId =>
        Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value, out var uid)
            ? uid
            : null;

    [HttpGet]
    [HasPermission(Permissions.Inventory.StockCountsManage)]
    public async Task<IActionResult> GetStockCounts(
        [FromQuery] Guid? warehouseId = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var isRestrictedStorekeeper = !branchAccess.AllBranchesAllowed && User.IsInRole(nameof(UserRole.Storekeeper));
        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            branchAccess.TenantId,
            branchAccess.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper,
            ct: ct);

        var accessibleWhIds = scope.AccessibleWarehouseIds;
        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty && !accessibleWhIds.Contains(warehouseId.Value))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                domain = "INVENTORY"
            });
        }

        var query = _context.StockCounts
            .AsNoTracking()
            .Include(sc => sc.Warehouse)
            .Include(sc => sc.Items)
                .ThenInclude(i => i.Product)
            .Where(sc => sc.TenantId == branchAccess.TenantId && accessibleWhIds.Contains(sc.WarehouseId));

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(sc => sc.WarehouseId == warehouseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToUpperInvariant();
            query = query.Where(sc => sc.Status == normalizedStatus);
        }

        var cappedSize = Math.Clamp(pageSize, 1, 100);
        var normalizedPage = Math.Max(1, page);
        var rows = await query
            .OrderByDescending(sc => sc.CreatedAtUtc)
            .Skip((normalizedPage - 1) * cappedSize)
            .Take(cappedSize)
            .ToListAsync(ct);

        var canViewCost = ProductsController.HasCostPricePermission(User);
        return Ok(rows.Select(sc => MapDto(sc, canViewCost)).ToList());
    }

    [HttpPost("drafts")]
    [HasPermission(Permissions.Inventory.StockCountsManage)]
    public async Task<IActionResult> SubmitDraft(
        [FromBody] CreateStockCountDraftRequestDto? request,
        CancellationToken ct = default)
    {
        if (request == null || request.WarehouseId == Guid.Empty || request.Items == null || request.Items.Count == 0)
        {
            return BadRequest(new { success = false, errorCode = "ERR_STOCK_COUNT_ITEMS_REQUIRED", domain = "INVENTORY" });
        }

        if (request.Items.Any(i => i.ProductId == Guid.Empty || i.CountedQuantity < 0))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_QUANTITY", domain = "INVENTORY" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var isRestrictedStorekeeper = !branchAccess.AllBranchesAllowed && User.IsInRole(nameof(UserRole.Storekeeper));
        var scope = await _branchContext.ResolveAccessibleWarehousesAsync(
            branchAccess.TenantId,
            branchAccess.EffectiveBranchId,
            applyUserWarehouseRestriction: true,
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper,
            ct: ct);

        if (!scope.AccessibleWarehouseIds.Contains(request.WarehouseId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_ACCESS_DENIED",
                domain = "INVENTORY"
            });
        }

        var tenantId = branchAccess.TenantId;
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == request.WarehouseId && w.IsActive, ct);
        if (warehouse == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_WAREHOUSE_NOT_FOUND", domain = "INVENTORY" });
        }

        var distinctProductIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var productsById = await _context.Products
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && distinctProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        if (productsById.Count != distinctProductIds.Count)
        {
            return NotFound(new { success = false, errorCode = "ERR_PRODUCT_NOT_FOUND", domain = "INVENTORY" });
        }

        if (productsById.Values.Any(p => p.IsBundle))
        {
            return BadRequest(new { success = false, errorCode = "ERR_BUNDLE_NO_PHYSICAL_STOCK", domain = "INVENTORY" });
        }

        var stockMap = await _context.WarehouseStocks
            .AsNoTracking()
            .Where(ws => ws.TenantId == tenantId && ws.WarehouseId == warehouse.Id && distinctProductIds.Contains(ws.ProductId))
            .ToDictionaryAsync(ws => ws.ProductId, ws => ws.Quantity, ct);

        var deduplicatedItems = request.Items
            .GroupBy(i => i.ProductId)
            .Select(g => g.Last())
            .ToList();

        var nowUtc = DateTime.UtcNow;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var countNumber = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.StockCount, ct);
        var countId = Guid.NewGuid();
        var stockCount = new StockCount
        {
            Id = countId,
            TenantId = tenantId,
            BranchId = warehouse.OwnerBranchId ?? warehouse.BranchId ?? branchAccess.EffectiveBranchId,
            WarehouseId = warehouse.Id,
            CountNumber = countNumber,
            Status = request.SubmitForApproval ? StockCountStatuses.PendingApproval : StockCountStatuses.Draft,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            SubmittedByUserId = CurrentActorUserId,
            SubmittedByName = CurrentActorName,
            SubmittedAtUtc = nowUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        foreach (var line in deduplicatedItems)
        {
            var prod = productsById[line.ProductId];
            var bookQty = stockMap.GetValueOrDefault(line.ProductId, 0);
            var variance = line.CountedQuantity - bookQty;
            var varianceValue = Math.Round(variance * prod.CostPrice, 4, MidpointRounding.AwayFromZero);

            stockCount.Items.Add(new StockCountItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StockCountId = countId,
                ProductId = prod.Id,
                BookQuantity = bookQty,
                CountedQuantity = line.CountedQuantity,
                Variance = variance,
                UnitCost = prod.CostPrice,
                VarianceValue = varianceValue,
                Notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim()
            });
        }

        _context.StockCounts.Add(stockCount);
        _auditLogService.QueueLog(
            action: "STOCK_COUNT_SUBMITTED",
            entityName: "stock_counts",
            entityId: countNumber,
            oldValues: null,
            newValues: new
            {
                warehouseId = warehouse.Id,
                warehouseName = warehouse.Name,
                status = stockCount.Status,
                itemsCount = stockCount.Items.Count,
                shortageCount = stockCount.Items.Count(i => i.Variance < 0),
                surplusCount = stockCount.Items.Count(i => i.Variance > 0)
            },
            tenantIdOverride: tenantId);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        stockCount.Warehouse = warehouse;
        foreach (var item in stockCount.Items)
        {
            item.Product = productsById[item.ProductId];
        }

        var canViewCost = ProductsController.HasCostPricePermission(User);
        return StatusCode(StatusCodes.Status201Created, new
        {
            success = true,
            data = MapDto(stockCount, canViewCost)
        });
    }

    [HttpPost("{id:guid}/approve")]
    [HasPermission(Permissions.Inventory.ApproveAdjustment)]
    public async Task<IActionResult> ApproveStockCount(Guid id, CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var tenantId = branchAccess.TenantId;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var stockCount = await _context.StockCounts
            .FromSqlInterpolated($@"
                SELECT * FROM stock_counts
                WHERE id = {id} AND tenant_id = {tenantId}
                FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        if (stockCount == null)
        {
            await tx.RollbackAsync(ct);
            return NotFound(new { success = false, errorCode = "ERR_STOCK_COUNT_NOT_FOUND", domain = "INVENTORY" });
        }

        if (stockCount.Status == StockCountStatuses.Approved)
        {
            await tx.RollbackAsync(ct);
            return Conflict(new { success = false, errorCode = "ERR_ALREADY_APPROVED", domain = "INVENTORY" });
        }

        if (stockCount.Status == StockCountStatuses.Rejected)
        {
            await tx.RollbackAsync(ct);
            return Conflict(new { success = false, errorCode = "ERR_STOCK_COUNT_ALREADY_REJECTED", domain = "INVENTORY" });
        }

        var items = await _context.StockCountItems
            .Include(i => i.Product)
            .Where(i => i.TenantId == tenantId && i.StockCountId == stockCount.Id)
            .OrderBy(i => i.ProductId)
            .ToListAsync(ct);

        var nowUtc = DateTime.UtcNow;
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == stockCount.WarehouseId, ct);

        if (warehouse == null)
        {
            await tx.RollbackAsync(ct);
            return NotFound(new { success = false, errorCode = "ERR_WAREHOUSE_NOT_FOUND", domain = "INVENTORY" });
        }

        var movementBranchId = stockCount.BranchId ?? warehouse.OwnerBranchId ?? warehouse.BranchId ?? Guid.Empty;
        var surplusMovementItems = new List<StockMovementItem>();
        var deficitMovementItems = new List<StockMovementItem>();

        foreach (var item in items)
        {
            if (item.Variance == 0) continue;

            var stockRow = await _context.WarehouseStocks
                .FromSqlInterpolated($@"
                    SELECT * FROM warehouse_stock
                    WHERE tenant_id = {tenantId} AND warehouse_id = {stockCount.WarehouseId} AND product_id = {item.ProductId}
                    FOR UPDATE")
                .SingleOrDefaultAsync(ct);

            var currentQty = stockRow?.Quantity ?? 0;
            var nextQty = currentQty + item.Variance;
            if (nextQty < 0)
            {
                await tx.RollbackAsync(ct);
                return UnprocessableEntity(new
                {
                    success = false,
                    errorCode = "ERR_INSUFFICIENT_STOCK",
                    domain = "INVENTORY",
                    metadata = new
                    {
                        productId = item.ProductId,
                        available = currentQty,
                        requestedDelta = item.Variance
                    }
                });
            }

            if (stockRow == null)
            {
                stockRow = new WarehouseStock
                {
                    TenantId = tenantId,
                    WarehouseId = stockCount.WarehouseId,
                    ProductId = item.ProductId,
                    Quantity = nextQty,
                    ReservedQuantity = 0,
                    LastCountedAt = nowUtc
                };
                _context.WarehouseStocks.Add(stockRow);
            }
            else
            {
                stockRow.Quantity = nextQty;
                stockRow.LastCountedAt = nowUtc;
            }

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionId = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = item.ProductId,
                WarehouseId = stockCount.WarehouseId,
                QuantityChange = item.Variance,
                TransactionType = "STOCK_ADJUSTMENT",
                Reason = $"Stocktake Approval ({stockCount.CountNumber})",
                ReferenceUserId = CurrentActorName,
                Notes = $"Submitted by {stockCount.SubmittedByName}; Approved by {CurrentActorName}; Book={item.BookQuantity}, Counted={item.CountedQuantity}",
                CreatedAt = nowUtc
            });

            var moveItem = new StockMovementItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = item.ProductId,
                Quantity = Math.Abs(item.Variance),
                UnitCost = item.UnitCost
            };

            if (item.Variance > 0)
            {
                surplusMovementItems.Add(moveItem);
            }
            else
            {
                deficitMovementItems.Add(moveItem);
            }
        }

        if (surplusMovementItems.Count > 0)
        {
            _context.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = movementBranchId,
                MovementNumber = $"{stockCount.CountNumber}-IN",
                MovementType = "Stock Adjustment (Surplus)",
                ToWarehouseId = stockCount.WarehouseId,
                ReferenceType = "STOCK_COUNT",
                ReferenceNumber = stockCount.CountNumber,
                Notes = $"تسوية جرد مخزني (زيادة) — {stockCount.CountNumber}",
                CreatedBy = CurrentActorName,
                MovementDate = nowUtc,
                Items = surplusMovementItems
            });
        }

        if (deficitMovementItems.Count > 0)
        {
            _context.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = movementBranchId,
                MovementNumber = $"{stockCount.CountNumber}-OUT",
                MovementType = "Stock Adjustment (Deficit)",
                FromWarehouseId = stockCount.WarehouseId,
                ReferenceType = "STOCK_COUNT",
                ReferenceNumber = stockCount.CountNumber,
                Notes = $"تسوية جرد مخزني (عجز) — {stockCount.CountNumber}",
                CreatedBy = CurrentActorName,
                MovementDate = nowUtc,
                Items = deficitMovementItems
            });
        }

        stockCount.Status = StockCountStatuses.Approved;
        stockCount.ReviewedByUserId = CurrentActorUserId;
        stockCount.ReviewedByName = CurrentActorName;
        stockCount.ReviewedAtUtc = nowUtc;
        stockCount.UpdatedAtUtc = nowUtc;

        _auditLogService.QueueLog(
            action: "STOCK_COUNT_APPROVED",
            entityName: "stock_counts",
            entityId: stockCount.CountNumber,
            oldValues: new { status = StockCountStatuses.PendingApproval },
            newValues: new
            {
                status = StockCountStatuses.Approved,
                reviewedBy = CurrentActorName,
                adjustedItems = items.Count(i => i.Variance != 0)
            },
            tenantIdOverride: tenantId);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (_profitabilityCache != null)
        {
            await _profitabilityCache.InvalidateTenantCacheAsync(tenantId, ct);
        }

        if (_realtimePublisher != null)
        {
            await _realtimePublisher.PublishTenantEventAsync(tenantId, RealtimeEventTypes.InventoryUpdated, stockCount.Id.ToString(), ct);
        }

        stockCount.Warehouse = warehouse;
        stockCount.Items = items;
        return Ok(new { success = true, data = MapDto(stockCount, ProductsController.HasCostPricePermission(User)) });
    }

    [HttpPost("{id:guid}/reject")]
    [HasPermission(Permissions.Inventory.ApproveAdjustment)]
    public async Task<IActionResult> RejectStockCount(
        Guid id,
        [FromBody] ReviewStockCountRequestDto? request = null,
        CancellationToken ct = default)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct, allowAllBranchesMode: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var tenantId = branchAccess.TenantId;
        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        var stockCount = await _context.StockCounts
            .FromSqlInterpolated($@"
                SELECT * FROM stock_counts
                WHERE id = {id} AND tenant_id = {tenantId}
                FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        if (stockCount == null)
        {
            await tx.RollbackAsync(ct);
            return NotFound(new { success = false, errorCode = "ERR_STOCK_COUNT_NOT_FOUND", domain = "INVENTORY" });
        }

        if (stockCount.Status == StockCountStatuses.Approved)
        {
            await tx.RollbackAsync(ct);
            return Conflict(new { success = false, errorCode = "ERR_ALREADY_APPROVED", domain = "INVENTORY" });
        }

        if (stockCount.Status == StockCountStatuses.Rejected)
        {
            await tx.RollbackAsync(ct);
            return Conflict(new { success = false, errorCode = "ERR_STOCK_COUNT_ALREADY_REJECTED", domain = "INVENTORY" });
        }

        var nowUtc = DateTime.UtcNow;
        stockCount.Status = StockCountStatuses.Rejected;
        stockCount.ReviewedByUserId = CurrentActorUserId;
        stockCount.ReviewedByName = CurrentActorName;
        stockCount.ReviewedAtUtc = nowUtc;
        stockCount.RejectionReason = string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim();
        stockCount.UpdatedAtUtc = nowUtc;

        _auditLogService.QueueLog(
            action: "STOCK_COUNT_REJECTED",
            entityName: "stock_counts",
            entityId: stockCount.CountNumber,
            oldValues: new { status = StockCountStatuses.PendingApproval },
            newValues: new { status = StockCountStatuses.Rejected, reason = stockCount.RejectionReason },
            tenantIdOverride: tenantId);

        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(new { success = true, id = stockCount.Id, status = stockCount.Status });
    }

    private static object MapDto(StockCount sc, bool canViewCost) => new
    {
        id = sc.Id,
        countNumber = sc.CountNumber,
        warehouseId = sc.WarehouseId,
        warehouseName = sc.Warehouse?.Name ?? string.Empty,
        status = sc.Status,
        notes = sc.Notes,
        submittedByName = sc.SubmittedByName,
        submittedAtUtc = sc.SubmittedAtUtc,
        reviewedByName = sc.ReviewedByName,
        reviewedAtUtc = sc.ReviewedAtUtc,
        rejectionReason = sc.RejectionReason,
        totalItems = sc.Items.Count,
        matchedCount = sc.Items.Count(i => i.Variance == 0),
        shortageCount = sc.Items.Count(i => i.Variance < 0),
        surplusCount = sc.Items.Count(i => i.Variance > 0),
        totalVarianceValue = canViewCost ? sc.Items.Sum(i => i.VarianceValue) : (decimal?)null,
        items = sc.Items.Select(i => new
        {
            id = i.Id,
            productId = i.ProductId,
            sku = i.Product?.Sku ?? string.Empty,
            barcode = i.Product?.Barcode ?? string.Empty,
            productName = i.Product?.Name ?? string.Empty,
            bookQuantity = i.BookQuantity,
            countedQuantity = i.CountedQuantity,
            variance = i.Variance,
            unitCost = canViewCost ? i.UnitCost : (decimal?)null,
            varianceValue = canViewCost ? i.VarianceValue : (decimal?)null,
            notes = i.Notes
        }).ToList()
    };
}
