using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

public class StockAdjustmentRequest
{
    public Guid ProductId { get; set; }
    public Guid WarehouseId { get; set; }
    public string AdjustmentType { get; set; } = "SURPLUS"; // SURPLUS, DEFICIT, DAMAGED
    public int Quantity { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Guid? BatchId { get; set; }
    public string? BatchNumber { get; set; }
    public DateOnly? ProductionDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public bool AllowExpiredQuarantineOverride { get; set; }
    public List<BatchSplitInputDto>? BatchSplits { get; set; }
}

public class StockTransferRequest
{
    public Guid SourceWarehouseId { get; set; }
    public Guid DestinationWarehouseId { get; set; }
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    public string? DriverOrResponsibleName { get; set; }
    public string? Notes { get; set; }
    public List<Guid>? SerialIds { get; set; }
}

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class InventoryController : ControllerBase
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> InMemoryItemLocks = new();
    private readonly AppDbContext _context;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ITenantFeatureService _tenantFeatureService;
    private readonly IAuditLogService _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IInventoryBatchService _batchService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public InventoryController(
        AppDbContext context,
        IServiceProvider serviceProvider,
        ITenantFeatureService tenantFeatureService,
        IAuditLogService auditLogService,
        IBranchContextService branchContext)
    {
        _context = context;
        _redis = serviceProvider.GetService<IConnectionMultiplexer>();
        _tenantFeatureService = tenantFeatureService;
        _auditLogService = auditLogService;
        _branchContext = branchContext;
        _sequenceGenerator = serviceProvider.GetRequiredService<ITenantSequenceGenerator>();
        _batchService = serviceProvider.GetRequiredService<IInventoryBatchService>();
        _realtimePublisher = serviceProvider.GetService<IRealtimeEventPublisher>();
    }

    /// <summary>
    /// POST /api/inventory/adjustments
    /// Executes a controlled stock adjustment (Surplus, Deficit, Damaged)
    /// Creates an immutable audit transaction and safely updates warehouse stock.
    /// </summary>
    [HttpPost("adjustments")]
    [HasPermission(Permissions.Inventory.StockAdjust)]
    public async Task<ActionResult> CreateStockAdjustment([FromBody] StockAdjustmentRequest request)
    {
        if (request == null)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PAYLOAD", message = "بيانات الطلب غير صالحة" });
        }

        if (!ProductsController.HasApproveAdjustmentPermission(User))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_STOCK_ADJUSTMENT_REQUIRES_APPROVAL",
                domain = "INVENTORY"
            });
        }

        if (request.Quantity <= 0)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_QUANTITY", message = "يجب أن تكون كمية التسوية رقماً موجباً أكبر من صفر" });
        }

        var normalizedType = (request.AdjustmentType ?? "SURPLUS").Trim().ToUpperInvariant();
        if (normalizedType != "SURPLUS" && normalizedType != "DEFICIT" && normalizedType != "DAMAGED")
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_TYPE", message = "نوع التسوية غير صالح. الخيارات المتاحة: SURPLUS أو DEFICIT أو DAMAGED" });
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { success = false, errorCode = "ERR_REASON_REQUIRED", message = "سبب التسوية المخزنية إجباري ومطلوب لأغراض التدقيق المحاسبي" });
        }

        // Verify Product & Warehouse exist
        var product = await _context.Products.FindAsync(request.ProductId);
        if (product == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_PRODUCT_NOT_FOUND", message = "الصنف المحدد غير موجود في قاعدة البيانات" });
        }

        if (product.IsBundle)
        {
            return BadRequest(new
            {
                success = false,
                errorCode = "ERR_BUNDLE_NO_PHYSICAL_STOCK",
                message = "لا يمكن إجراء تسوية مخزنية مباشرة لحزمة منتجات مركبة؛ يتم احتساب رصيدها تلقائياً من مكوناتها."
            });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
        if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var branchScope = await _branchContext.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, branchAccess.EffectiveBranchId.Value);
        if (!branchScope.AccessibleWarehouseIds.Contains(request.WarehouseId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                domain = "BRANCH"
            });
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId && w.IsActive);
        if (warehouse == null)
        {
            return BadRequest(new 
            { 
                success = false, 
                errorCode = "INVALID_WAREHOUSE", 
                message = "المستودع المحدد غير موجود أو تم تعطيله. يرجى اختيار مستودع نشط." 
            });
        }

        // Resolve Tenant and User from JWT claims only
        var tenantIdClaim = User.FindFirst("tenant_id")?.Value 
                         ?? User.FindFirst("TenantId")?.Value;
        Guid? tenantGuid = null;
        if (!string.IsNullOrEmpty(tenantIdClaim) && Guid.TryParse(tenantIdClaim, out var parsedGuid))
        {
            tenantGuid = parsedGuid;
        }

        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value 
                  ?? User.FindFirst("sub")?.Value 
                  ?? User.Identity?.Name 
                  ?? "OPERATOR";

        // Check current warehouse stock
        var stock = await _context.WarehouseStocks
            .FirstOrDefaultAsync(ws => ws.WarehouseId == request.WarehouseId && ws.ProductId == request.ProductId);

        int previousStock = stock?.Quantity ?? 0;

        // If Deficit or Damaged, ensure stock is sufficient
        if (normalizedType == "DEFICIT" || normalizedType == "DAMAGED")
        {
            if (previousStock < request.Quantity)
            {
                return BadRequest(new 
                { 
                    success = false, 
                    errorCode = "ERR_INSUFFICIENT_STOCK", 
                    message = $"رصيد الصنف المتوفر حالياً ({previousStock}) غير كافٍ لتسجيل عجز أو تلف بمقدار ({request.Quantity}).",
                    currentStock = previousStock,
                    requestedAdjustment = request.Quantity
                });
            }
        }

        int quantityChange = normalizedType == "SURPLUS" ? request.Quantity : -request.Quantity;

        // Atomic Transaction for Database Mutation
        using var dbTransaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // 1. Update or initialize WarehouseStock
            if (stock == null)
            {
                stock = new WarehouseStock
                {
                    TenantId = tenantGuid,
                    WarehouseId = request.WarehouseId,
                    ProductId = request.ProductId,
                    Quantity = quantityChange,
                    LastCountedAt = DateTime.UtcNow
                };
                _context.WarehouseStocks.Add(stock);
            }
            else
            {
                stock.Quantity += quantityChange;
                stock.LastCountedAt = DateTime.UtcNow;
            }

            // 2. Insert into inventory_transactions (Audit Ledger)
            var invTx = new InventoryTransaction
            {
                TransactionId = Guid.NewGuid(),
                TenantId = tenantGuid,
                ProductId = request.ProductId,
                WarehouseId = request.WarehouseId,
                QuantityChange = quantityChange,
                TransactionType = "STOCK_ADJUSTMENT",
                Reason = request.Reason.Trim(),
                ReferenceUserId = userId,
                Notes = request.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _context.InventoryTransactions.Add(invTx);

            // 3. Insert into stock_movements for complete historical ledger compliance
            var stockMovement = new StockMovement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantGuid,
                BranchId = branchAccess.EffectiveBranchId.Value,
                MovementNumber = $"ADJ-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString()[..6].ToUpper()}",
                MovementType = normalizedType == "SURPLUS" ? "ADJUSTMENT_IN" : "ADJUSTMENT_OUT",
                FromWarehouseId = normalizedType != "SURPLUS" ? request.WarehouseId : null,
                ToWarehouseId = normalizedType == "SURPLUS" ? request.WarehouseId : null,
                ReferenceNumber = invTx.TransactionId.ToString(),
                Notes = $"[{normalizedType}] {request.Reason} {(string.IsNullOrWhiteSpace(request.Notes) ? "" : " - " + request.Notes)}",
                CreatedBy = userId,
                MovementDate = DateTime.UtcNow,
                Items = new List<StockMovementItem>()
            };

            if (product.HasExpiryDate)
            {
                var adjTenant = tenantGuid ?? branchAccess.TenantId;
                try
                {
                    if (normalizedType == "SURPLUS")
                    {
                        var splits = request.BatchSplits;
                        if ((splits == null || splits.Count == 0) && request.ExpiryDate.HasValue)
                        {
                            splits = new List<BatchSplitInputDto>
                            {
                                new BatchSplitInputDto
                                {
                                    BatchNumber = request.BatchNumber,
                                    ProductionDate = request.ProductionDate,
                                    ExpiryDate = request.ExpiryDate,
                                    Quantity = request.Quantity,
                                    AllowExpiredQuarantineOverride = request.AllowExpiredQuarantineOverride
                                }
                            };
                        }

                        var receivedBatches = await _batchService.ReceiveBatchesInTransactionAsync(
                            adjTenant,
                            branchAccess.EffectiveBranchId.Value,
                            request.WarehouseId,
                            product,
                            request.Quantity,
                            product.CostPrice,
                            splits,
                            "STOCK_ADJUSTMENT",
                            invTx.TransactionId,
                            null,
                            userId,
                            ProductsController.HasApproveAdjustmentPermission(User));

                        foreach (var (batch, batchQty) in receivedBatches)
                        {
                            stockMovement.Items.Add(new StockMovementItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantGuid,
                                ProductId = request.ProductId,
                                BatchId = batch.Id,
                                Quantity = (int)Math.Round(batchQty, MidpointRounding.AwayFromZero),
                                UnitCost = product.CostPrice
                            });
                        }
                    }
                    else
                    {
                        var deductedBatches = await _batchService.DeductBatchesForAdjustmentInTransactionAsync(
                            adjTenant,
                            request.WarehouseId,
                            product,
                            request.Quantity,
                            request.BatchId);

                        foreach (var (batch, batchQty) in deductedBatches)
                        {
                            stockMovement.Items.Add(new StockMovementItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = tenantGuid,
                                ProductId = request.ProductId,
                                BatchId = batch.Id,
                                Quantity = (int)Math.Round(batchQty, MidpointRounding.AwayFromZero),
                                UnitCost = product.CostPrice
                            });
                        }
                    }
                }
                catch (BatchOperationException ex)
                {
                    await dbTransaction.RollbackAsync();
                    return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
                }
            }
            else
            {
                stockMovement.Items.Add(new StockMovementItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantGuid,
                    ProductId = request.ProductId,
                    Quantity = Math.Abs(quantityChange),
                    UnitCost = product.CostPrice
                });
            }
            _context.StockMovements.Add(stockMovement);

            _auditLogService.QueueLog(
                action: "STOCK_ADJUSTMENT",
                entityName: "warehouse_stock",
                entityId: $"{product.Sku}@{warehouse.Code}",
                oldValues: new
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    WarehouseId = warehouse.Id,
                    WarehouseName = warehouse.Name,
                    PreviousStock = previousStock
                },
                newValues: new
                {
                    AdjustmentType = normalizedType,
                    QuantityChange = quantityChange,
                    NewStock = stock.Quantity,
                    Reason = request.Reason.Trim(),
                    Notes = request.Notes?.Trim()
                },
                tenantIdOverride: tenantGuid,
                userIdOverride: userId);

            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            var adjTenantId = tenantGuid ?? warehouse.TenantId ?? product.TenantId;
            if (_realtimePublisher != null && adjTenantId.HasValue && adjTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(adjTenantId.Value, RealtimeEventTypes.InventoryUpdated, invTx.TransactionId.ToString());
            }

            return Ok(new
            {
                success = true,
                message = normalizedType == "SURPLUS"
                    ? $"تم تسجيل زيادة مخزنية بمقدار +{request.Quantity} بنجاح"
                    : $"تم تسجيل خصم/إتلاف مخزني بمقدار -{request.Quantity} بنجاح",
                transactionId = invTx.TransactionId,
                productId = request.ProductId,
                productName = product.Name,
                sku = product.Sku,
                warehouseId = request.WarehouseId,
                warehouseName = warehouse.Name,
                adjustmentType = normalizedType,
                quantityChange = quantityChange,
                previousStock = previousStock,
                newStock = stock.Quantity,
                reason = request.Reason,
                notes = request.Notes,
                operatorId = userId,
                createdAt = invTx.CreatedAt
            });
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            return StatusCode(500, new 
            { 
                success = false, 
                errorCode = "ERR_TRANSACTION_FAILED", 
                message = "حدث خطأ أثناء قيد التسوية المخزنية: " + ex.Message 
            });
        }
    }

    /// <summary>
    /// GET /api/inventory/adjustments
    /// Retrieves recent stock adjustments with full audit details
    /// </summary>
    [HttpGet("adjustments")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult> GetAdjustments(
        [FromQuery] Guid? productId, 
        [FromQuery] Guid? warehouseId,
        [FromQuery] int limit = 50)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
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
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);
        var accessibleWhIds = scope.AccessibleWarehouseIds;

        var query = _context.InventoryTransactions
            .Include(t => t.Product)
            .Include(t => t.Warehouse)
            .Where(t => t.TransactionType == "STOCK_ADJUSTMENT" && accessibleWhIds.Contains(t.WarehouseId))
            .AsQueryable();

        if (productId.HasValue)
        {
            query = query.Where(t => t.ProductId == productId.Value);
        }

        if (warehouseId.HasValue)
        {
            if (!accessibleWhIds.Contains(warehouseId.Value))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                    domain = "BRANCH"
                });
            }
            query = query.Where(t => t.WarehouseId == warehouseId.Value);
        }

        var results = await query
            .OrderByDescending(t => t.CreatedAt)
            .Take(Math.Min(limit, 200))
            .Select(t => new
            {
                t.TransactionId,
                t.ProductId,
                ProductName = t.Product != null ? t.Product.Name : string.Empty,
                ProductSku = t.Product != null ? t.Product.Sku : string.Empty,
                t.WarehouseId,
                WarehouseName = t.Warehouse != null ? t.Warehouse.Name : string.Empty,
                t.QuantityChange,
                t.TransactionType,
                t.Reason,
                t.ReferenceUserId,
                t.Notes,
                t.CreatedAt
            })
            .ToListAsync();

        return Ok(results);
    }

    /// <summary>
    /// GET /api/inventory/movements
    /// Queries genuine persisted StockMovements sorted strictly newest-first (ORDER BY MovementDate DESC).
    /// Stamps UTC DateTimeKind so clients accurately convert timestamps to local timezone.
    /// </summary>
    [HttpGet("movements")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult> GetStockMovements(
        [FromQuery] Guid? warehouseId,
        [FromQuery] int limit = 100)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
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
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);
        var accessibleWhIds = scope.AccessibleWarehouseIds;

        var cappedLimit = Math.Clamp(limit, 1, 500);

        var query = _context.StockMovements
            .Include(m => m.Items)
                .ThenInclude(i => i.Product)
            .AsNoTracking()
            .AsQueryable();

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var effBranch = branchAccess.EffectiveBranchId.Value;
            query = query.Where(m =>
                m.BranchId == effBranch ||
                (m.FromWarehouseId.HasValue && accessibleWhIds.Contains(m.FromWarehouseId.Value)) ||
                (m.ToWarehouseId.HasValue && accessibleWhIds.Contains(m.ToWarehouseId.Value)));
        }

        if (warehouseId.HasValue)
        {
            if (!accessibleWhIds.Contains(warehouseId.Value))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                    domain = "BRANCH"
                });
            }
            query = query.Where(m => m.FromWarehouseId == warehouseId.Value || m.ToWarehouseId == warehouseId.Value);
        }

        var movements = await query
            .OrderByDescending(m => m.MovementDate)
            .Take(cappedLimit)
            .ToListAsync();

        var canViewCost = ProductsController.HasCostPricePermission(User);
        var warehouseNames = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.TenantId == branchAccess.TenantId)
            .ToDictionaryAsync(w => w.Id, w => w.Name);

        var tenantUsers = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == branchAccess.TenantId)
            .Select(u => new { u.Id, u.Username, u.Email, u.FullName })
            .ToListAsync();

        var userFullNameLookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in tenantUsers)
        {
            var displayName = !string.IsNullOrWhiteSpace(u.FullName) ? u.FullName.Trim() : null;
            if (string.IsNullOrWhiteSpace(displayName)) continue;

            userFullNameLookup[u.Id.ToString()] = displayName;
            if (!string.IsNullOrWhiteSpace(u.Username))
                userFullNameLookup[u.Username.Trim()] = displayName;
            if (!string.IsNullOrWhiteSpace(u.Email))
                userFullNameLookup[u.Email.Trim()] = displayName;
        }

        var rows = new List<object>();

        foreach (var m in movements)
        {
            var utcDate = DateTime.SpecifyKind(m.MovementDate, DateTimeKind.Utc);
            var fromName = m.FromWarehouseId.HasValue && warehouseNames.TryGetValue(m.FromWarehouseId.Value, out var fName)
                ? fName
                : null;
            var toName = m.ToWarehouseId.HasValue && warehouseNames.TryGetValue(m.ToWarehouseId.Value, out var tName)
                ? tName
                : null;

            var normalizedType = NormalizeDashboardMovementType(m.MovementType);
            var isOpeningBalance = string.Equals(m.MovementType, "OpeningBalance", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.MovementType, "OPENING_BALANCE", StringComparison.OrdinalIgnoreCase);
            var (resolvedFrom, resolvedTo) = ResolveMovementRoute(m.MovementType, normalizedType, fromName, toName);
            var resolvedOperator = ResolveMovementOperatorDisplayName(m.CreatedBy, userFullNameLookup);

            if (m.Items.Count == 0)
            {
                rows.Add(new
                {
                    id = string.IsNullOrWhiteSpace(m.MovementNumber) ? m.Id.ToString() : m.MovementNumber,
                    movementId = m.Id,
                    movementNumber = m.MovementNumber,
                    sku = m.ReferenceNumber ?? string.Empty,
                    productName = m.Notes ?? m.MovementType,
                    type = normalizedType,
                    rawType = m.MovementType,
                    qty = 0,
                    unit = "قطعة",
                    unitCost = canViewCost ? (decimal?)0m : null,
                    location = toName ?? fromName ?? string.Empty,
                    fromLocation = resolvedFrom,
                    toLocation = resolvedTo,
                    status = isOpeningBalance ? "OpeningBalance" : (normalizedType == "Outbound" ? "Dispatched" : "Received"),
                    movementDate = utcDate,
                    createdAt = utcDate,
                    timestamp = utcDate,
                    operatorName = resolvedOperator,
                    referenceNo = m.ReferenceNumber,
                    notes = m.Notes
                });
                continue;
            }

            foreach (var item in m.Items)
            {
                var signedQty = normalizedType == "Outbound" ? -Math.Abs(item.Quantity) : Math.Abs(item.Quantity);
                rows.Add(new
                {
                    id = m.Items.Count > 1
                        ? $"{(string.IsNullOrWhiteSpace(m.MovementNumber) ? m.Id.ToString("N")[..8] : m.MovementNumber)}-{item.Id.ToString("N")[..4]}"
                        : (string.IsNullOrWhiteSpace(m.MovementNumber) ? m.Id.ToString() : m.MovementNumber),
                    movementId = m.Id,
                    movementNumber = m.MovementNumber,
                    sku = item.Product?.Sku ?? m.ReferenceNumber ?? string.Empty,
                    productName = item.Product?.Name ?? m.Notes ?? string.Empty,
                    type = normalizedType,
                    rawType = m.MovementType,
                    qty = signedQty,
                    unit = item.Product?.UnitOfMeasure ?? "قطعة",
                    unitCost = canViewCost ? (decimal?)item.UnitCost : null,
                    location = toName ?? fromName ?? string.Empty,
                    fromLocation = resolvedFrom,
                    toLocation = resolvedTo,
                    status = isOpeningBalance ? "OpeningBalance" : (normalizedType == "Outbound" ? "Dispatched" : "Received"),
                    movementDate = utcDate,
                    createdAt = utcDate,
                    timestamp = utcDate,
                    operatorName = resolvedOperator,
                    referenceNo = m.ReferenceNumber,
                    notes = m.Notes
                });
            }
        }

        return Ok(rows);
    }

    /// <summary>
    /// GET /api/inventory/movements/weekly-summary
    /// Groups genuine persisted StockMovements into the 7 rolling local days using client UTC offset (e.g. tzOffsetMinutes=180 for UTC+3).
    /// </summary>
    [HttpGet("movements/weekly-summary")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult> GetWeeklyMovementsSummary([FromQuery] int tzOffsetMinutes = 180)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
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
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);
        var accessibleWhIds = scope.AccessibleWarehouseIds;

        var offset = TimeSpan.FromMinutes(Math.Clamp(tzOffsetMinutes, -720, 840));
        var localToday = DateTime.UtcNow.Add(offset).Date;
        var localWindowStart = localToday.AddDays(-6);
        var utcWindowStart = localWindowStart.Subtract(offset);
        var utcWindowEnd = localToday.AddDays(1).Subtract(offset);

        var movQuery = _context.StockMovements
            .Include(m => m.Items)
            .AsNoTracking()
            .Where(m => m.MovementDate >= utcWindowStart && m.MovementDate < utcWindowEnd);

        if (branchAccess.EffectiveBranchId.HasValue)
        {
            var effBranch = branchAccess.EffectiveBranchId.Value;
            movQuery = movQuery.Where(m =>
                m.BranchId == effBranch ||
                (m.FromWarehouseId.HasValue && accessibleWhIds.Contains(m.FromWarehouseId.Value)) ||
                (m.ToWarehouseId.HasValue && accessibleWhIds.Contains(m.ToWarehouseId.Value)));
        }

        var movements = await movQuery
            .OrderByDescending(m => m.MovementDate)
            .ToListAsync();

        var dailyBuckets = Enumerable.Range(0, 7)
            .Select(i => localWindowStart.AddDays(i))
            .ToDictionary(d => d, _ => (Inbound: 0, Outbound: 0));

        foreach (var m in movements)
        {
            var utcStamp = DateTime.SpecifyKind(m.MovementDate, DateTimeKind.Utc);
            var localDate = utcStamp.Add(offset).Date;
            if (!dailyBuckets.ContainsKey(localDate)) continue;

            var qty = m.Items.Sum(i => Math.Abs(i.Quantity));
            if (qty <= 0) continue;

            var normType = NormalizeDashboardMovementType(m.MovementType);
            var current = dailyBuckets[localDate];
            if (normType == "Inbound")
            {
                dailyBuckets[localDate] = (current.Inbound + qty, current.Outbound);
            }
            else if (normType == "Outbound")
            {
                dailyBuckets[localDate] = (current.Inbound, current.Outbound + qty);
            }
        }

        var result = dailyBuckets
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new
            {
                date = kvp.Key.ToString("yyyy-MM-dd"),
                inbound = kvp.Value.Inbound,
                outbound = kvp.Value.Outbound
            })
            .ToList();

        return Ok(result);
    }

    /// <summary>
    /// GET /api/inventory/warehouse-stock?warehouseId=...
    /// Returns tenant-scoped available stock per product inside a specific warehouse.
    /// </summary>
    [HttpGet("warehouse-stock")]
    [HasPermission(Permissions.Inventory.ItemsView)]
    public async Task<ActionResult> GetWarehouseStock([FromQuery] Guid warehouseId)
    {
        if (warehouseId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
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
            includeUnlinkedRealWarehouses: !isRestrictedStorekeeper);
        if (!scope.AccessibleWarehouseIds.Contains(warehouseId))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                domain = "BRANCH"
            });
        }

        var tenantId = branchAccess.TenantId;
        var canViewCost = ProductsController.HasCostPricePermission(User);
        var canViewPrices = ProductsController.HasPriceViewPermission(User);

        var rows = await _context.WarehouseStocks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(ws => ws.Product)
                .ThenInclude(p => p!.Category)
            .Include(ws => ws.Warehouse)
            .Where(ws => ws.WarehouseId == warehouseId
                      && ws.Warehouse != null
                      && ws.Warehouse.TenantId == tenantId
                      && ws.Warehouse.IsActive
                      && (ws.TenantId == tenantId || ws.TenantId == null)
                      && ws.Product != null
                      && ws.Product.TenantId == tenantId
                      && ws.Product.IsActive)
            .OrderBy(ws => ws.Product!.Name)
            .Select(ws => new
            {
                productId = ws.ProductId,
                warehouseId = ws.WarehouseId,
                warehouseName = ws.Warehouse != null ? ws.Warehouse.Name : string.Empty,
                sku = ws.Product!.Sku,
                barcode = ws.Product.Barcode,
                productName = ws.Product.Name,
                unitOfMeasure = ws.Product.UnitOfMeasure,
                categoryName = ws.Product.Category != null ? ws.Product.Category.Name : "عام",
                minStockLevel = ws.Product.MinStockLevel,
                shelfId = ws.ShelfId,
                shelfLocation = ws.ShelfLocation,
                quantity = ws.Quantity,
                reservedQuantity = ws.ReservedQuantity,
                availableQuantity = Math.Max(0, ws.Quantity - ws.ReservedQuantity),
                costPrice = canViewCost ? (decimal?)ws.Product.CostPrice : null,
                sellingPrice = canViewPrices ? (decimal?)ws.Product.SellingPrice : null
            })
            .ToListAsync();

        return Ok(rows);
    }

    /// <summary>
    /// POST /api/inventory/transfers
    /// Executes an atomic, Redis-locked inter-warehouse stock transfer with double-entry StockMovement ledger
    /// and optional serialized item relocation.
    /// </summary>
    [HttpPost("transfers")]
    [HasPermission(Permissions.Inventory.TransfersManage)]
    [RequiresPlanFeature(PlanFeatureKeys.WarehouseTransfers)]
    public async Task<ActionResult> CreateStockTransfer([FromBody] StockTransferRequest? request)
    {
        if (request == null || request.ItemId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_INVALID_PAYLOAD" });
        }

        if (request.SourceWarehouseId == Guid.Empty || request.DestinationWarehouseId == Guid.Empty)
        {
            return BadRequest(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
        }

        if (request.SourceWarehouseId == request.DestinationWarehouseId)
        {
            return BadRequest(new { errorCode = "ERR_SAME_SOURCE_AND_DESTINATION_WAREHOUSE" });
        }

        if (request.Quantity <= 0m || request.Quantity != Math.Floor(request.Quantity))
        {
            return BadRequest(new { errorCode = "ERR_INVALID_QUANTITY" });
        }

        var effectiveQty = (int)request.Quantity;
        var tenantId = _context.CurrentTenantId;

        var sourceWh = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.SourceWarehouseId && w.IsActive && (!tenantId.HasValue || w.TenantId == tenantId.Value));
        var destWh = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.DestinationWarehouseId && w.IsActive && (!tenantId.HasValue || w.TenantId == tenantId.Value));

        if (sourceWh == null || destWh == null)
        {
            return NotFound(new { errorCode = "ERR_WAREHOUSE_NOT_FOUND" });
        }

        var product = await _context.Products
            .FirstOrDefaultAsync(p => p.Id == request.ItemId && p.IsActive && (!tenantId.HasValue || p.TenantId == tenantId.Value));

        if (product == null)
        {
            return NotFound(new { errorCode = "ERR_PRODUCT_NOT_FOUND" });
        }

        if (product.IsBundle)
        {
            return BadRequest(new { errorCode = "ERR_BUNDLE_NO_PHYSICAL_STOCK" });
        }

        var actor = User.FindFirst(ClaimTypes.Name)?.Value
            ?? User.FindFirst("username")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? "System";

        // Acquire Redis distributed lock on lock:item:{itemId} (5-second expiry, released in finally)
        IDatabase? redisDb = _redis?.GetDatabase();
        var lockKey = $"lock:item:{request.ItemId}";
        var lockToken = Guid.NewGuid().ToString("N");
        var lockAcquired = false;
        SemaphoreSlim? localLock = null;

        if (redisDb != null)
        {
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline)
            {
                if (await redisDb.StringSetAsync(lockKey, lockToken, TimeSpan.FromSeconds(5), When.NotExists))
                {
                    lockAcquired = true;
                    break;
                }
                await Task.Delay(50);
            }

            if (!lockAcquired)
            {
                return StatusCode(409, new { errorCode = "ERR_CONCURRENCY_LOCK_TIMEOUT" });
            }
        }
        else
        {
            localLock = InMemoryItemLocks.GetOrAdd(request.ItemId, _ => new SemaphoreSlim(1, 1));
            lockAcquired = await localLock.WaitAsync(TimeSpan.FromSeconds(5));
            if (!lockAcquired)
            {
                return StatusCode(409, new { errorCode = "ERR_CONCURRENCY_LOCK_TIMEOUT" });
            }
        }

        try
        {
            await using var dbTransaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var sourceStock = await _context.WarehouseStocks
                    .FirstOrDefaultAsync(ws =>
                        ws.WarehouseId == request.SourceWarehouseId &&
                        ws.ProductId == request.ItemId &&
                        (!tenantId.HasValue || ws.TenantId == tenantId.Value));

                var sourceAvailable = sourceStock == null
                    ? 0
                    : Math.Max(0, sourceStock.Quantity - sourceStock.ReservedQuantity);

                if (sourceStock == null || effectiveQty > sourceAvailable)
                {
                    await dbTransaction.RollbackAsync();
                    return BadRequest(new
                    {
                        errorCode = "ERR_INSUFFICIENT_SOURCE_STOCK",
                        availableStock = sourceAvailable,
                        requestedQuantity = effectiveQty
                    });
                }

                // Check serialized tracking if enabled for this tenant & item
                var serialTrackingEnabled = false;
                if (tenantId.HasValue && tenantId.Value != Guid.Empty)
                {
                    var features = await _tenantFeatureService.GetTenantFeaturesAsync(tenantId.Value);
                    serialTrackingEnabled = features?.Features?.EnableSerialNumbers ?? false;
                }

                if (product.RequiresSerialNumber && serialTrackingEnabled)
                {
                    var distinctSerialIds = (request.SerialIds ?? new List<Guid>())
                        .Where(id => id != Guid.Empty)
                        .Distinct()
                        .ToList();

                    if (distinctSerialIds.Count != effectiveQty)
                    {
                        await dbTransaction.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_INVALID_SERIAL_FOR_TRANSFER" });
                    }

                    var matchedSerials = await _context.ProductSerials
                        .Where(ps =>
                            distinctSerialIds.Contains(ps.Id) &&
                            ps.ProductId == request.ItemId &&
                            ps.WarehouseId == request.SourceWarehouseId &&
                            ps.Status == "InStock" &&
                            (!tenantId.HasValue || ps.TenantId == tenantId.Value))
                        .ToListAsync();

                    if (matchedSerials.Count != effectiveQty)
                    {
                        await dbTransaction.RollbackAsync();
                        return BadRequest(new { errorCode = "ERR_INVALID_SERIAL_FOR_TRANSFER" });
                    }

                    foreach (var serial in matchedSerials)
                    {
                        serial.WarehouseId = request.DestinationWarehouseId;
                        serial.UpdatedAt = DateTime.UtcNow;
                    }
                }

                // Deduct source stock & credit destination stock
                sourceStock.Quantity -= effectiveQty;
                sourceStock.LastCountedAt = DateTime.UtcNow;

                var destStock = await _context.WarehouseStocks
                    .FirstOrDefaultAsync(ws =>
                        ws.WarehouseId == request.DestinationWarehouseId &&
                        ws.ProductId == request.ItemId &&
                        (!tenantId.HasValue || ws.TenantId == tenantId.Value));

                if (destStock == null)
                {
                    destStock = new WarehouseStock
                    {
                        TenantId = tenantId,
                        WarehouseId = request.DestinationWarehouseId,
                        ProductId = request.ItemId,
                        Quantity = effectiveQty,
                        ReservedQuantity = 0,
                        LastCountedAt = DateTime.UtcNow
                    };
                    _context.WarehouseStocks.Add(destStock);
                }
                else
                {
                    destStock.Quantity += effectiveQty;
                    destStock.LastCountedAt = DateTime.UtcNow;
                }

                // Generate atomic sequential TRF-1001 reference scoped strictly to tenant
                var seqTenantId = tenantId ?? sourceWh.TenantId ?? product.TenantId
                    ?? throw new InvalidOperationException("ERR_TENANT_REQUIRED");
                var transferRef = await _sequenceGenerator.NextCodeAsync(seqTenantId, SequenceEntityType.StockTransfer);

                var driverName = string.IsNullOrWhiteSpace(request.DriverOrResponsibleName)
                    ? null
                    : request.DriverOrResponsibleName.Trim();
                var movementNotes = string.Join(" | ", new[]
                {
                    driverName,
                    string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
                }.Where(s => !string.IsNullOrWhiteSpace(s)));

                var nowUtc = DateTime.UtcNow;

                var transferOutMovement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    MovementNumber = $"{transferRef}-OUT",
                    MovementType = "TransferOut",
                    FromWarehouseId = request.SourceWarehouseId,
                    ToWarehouseId = request.DestinationWarehouseId,
                    ReferenceNumber = transferRef,
                    ReferenceType = "WAREHOUSE_TRANSFER",
                    Notes = string.IsNullOrWhiteSpace(movementNotes) ? null : movementNotes,
                    CreatedBy = actor,
                    MovementDate = nowUtc,
                    Items = new List<StockMovementItem>
                    {
                        new StockMovementItem
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            ProductId = request.ItemId,
                            Quantity = effectiveQty,
                            UnitCost = product.CostPrice
                        }
                    }
                };

                var transferInMovement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    MovementNumber = $"{transferRef}-IN",
                    MovementType = "TransferIn",
                    FromWarehouseId = request.SourceWarehouseId,
                    ToWarehouseId = request.DestinationWarehouseId,
                    ReferenceNumber = transferRef,
                    ReferenceType = "WAREHOUSE_TRANSFER",
                    Notes = string.IsNullOrWhiteSpace(movementNotes) ? null : movementNotes,
                    CreatedBy = actor,
                    MovementDate = nowUtc,
                    Items = new List<StockMovementItem>
                    {
                        new StockMovementItem
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            ProductId = request.ItemId,
                            Quantity = effectiveQty,
                            UnitCost = product.CostPrice
                        }
                    }
                };

                _context.StockMovements.Add(transferOutMovement);
                _context.StockMovements.Add(transferInMovement);

                _context.AuditLogs.Add(new AuditLog
                {
                    TenantId = tenantId,
                    UserId = actor,
                    Username = actor,
                    Action = "STOCK_TRANSFER",
                    EntityName = "stock_movements",
                    EntityId = transferRef,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        ReferenceNumber = transferRef,
                        ItemId = request.ItemId,
                        Quantity = effectiveQty,
                        SourceWarehouseId = request.SourceWarehouseId,
                        DestinationWarehouseId = request.DestinationWarehouseId,
                        DriverOrResponsibleName = driverName
                    }),
                    Timestamp = DateTimeOffset.UtcNow
                });

                await _context.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                if (_realtimePublisher != null)
                {
                    await _realtimePublisher.PublishTenantEventAsync(seqTenantId, RealtimeEventTypes.InventoryUpdated, transferRef);
                }

                return Ok(new
                {
                    success = true,
                    referenceNumber = transferRef,
                    sourceWarehouseId = sourceWh.Id,
                    sourceWarehouseName = sourceWh.Name,
                    destinationWarehouseId = destWh.Id,
                    destinationWarehouseName = destWh.Name,
                    itemId = product.Id,
                    itemName = product.Name,
                    quantity = effectiveQty,
                    sourceRemainingStock = sourceStock.Quantity,
                    destinationNewStock = destStock.Quantity,
                    driverOrResponsibleName = driverName,
                    createdAt = nowUtc
                });
            }
            catch (Exception)
            {
                await dbTransaction.RollbackAsync();
                return StatusCode(500, new { errorCode = "ERR_TRANSFER_FAILED" });
            }
        }
        finally
        {
            if (redisDb != null && lockAcquired)
            {
                var currentVal = await redisDb.StringGetAsync(lockKey);
                if (currentVal == lockToken)
                {
                    await redisDb.KeyDeleteAsync(lockKey);
                }
            }
            else if (localLock != null && lockAcquired)
            {
                localLock.Release();
            }
        }
    }

    public static string NormalizeDashboardMovementType(string? rawType)
    {
        var t = (rawType ?? string.Empty).Trim().ToUpperInvariant();
        if (t is "INBOUND" or "IN" or "RECEIPT" or "INBOUND_PURCHASE" or "INBOUND_PURCHASE_RECEIPT" or "SALESRETURN" or "SALES_RETURN" or "ADJUSTMENT_IN" or "TRANSFERIN" or "TRANSFER_IN" or "OPENINGBALANCE" or "OPENING_BALANCE" or "OPENING_STOCK" or "STOCK ADJUSTMENT (SURPLUS)")
            return "Inbound";
        if (t is "OUTBOUND" or "OUT" or "POS SALE" or "SALES INVOICE" or "WAREHOUSE DISPATCH RELEASE" or "DISPATCH" or "SALE" or "PURCHASE_CANCELLATION" or "ADJUSTMENT_OUT" or "TRANSFEROUT" or "TRANSFER_OUT" or "STOCK ADJUSTMENT (DEFICIT)")
            return "Outbound";
        if (t is "TRANSFER")
            return "Transfer";
        if (t is "ADJUSTMENT")
            return "Adjustment";
        return rawType ?? "Adjustment";
    }

    internal static (string FromLocation, string ToLocation) ResolveMovementRoute(
        string? rawType,
        string normalizedType,
        string? fromWarehouseName,
        string? toWarehouseName)
    {
        var rawUpper = (rawType ?? string.Empty).Trim().ToUpperInvariant();
        var isOpeningBalance = rawUpper is "OPENINGBALANCE" or "OPENING_BALANCE" or "OPENING_STOCK";
        var isDispatch = rawUpper is "WAREHOUSE DISPATCH RELEASE" or "DISPATCH";
        var isSales = rawUpper is "SALES INVOICE" or "POS SALE" or "SALE";
        var isSalesReturn = rawUpper is "SALESRETURN" or "SALES_RETURN";
        var isPurchaseCancel = rawUpper is "PURCHASE_CANCELLATION";

        if (string.Equals(normalizedType, "Outbound", StringComparison.OrdinalIgnoreCase))
        {
            var fromLoc = fromWarehouseName ?? toWarehouseName ?? string.Empty;
            var toLoc = !string.IsNullOrWhiteSpace(toWarehouseName) && !string.Equals(toWarehouseName, fromLoc, StringComparison.OrdinalIgnoreCase)
                ? toWarehouseName
                : isDispatch
                    ? "صرف وتجهيز"
                    : isSales
                        ? "عميل (مبيعات)"
                        : isPurchaseCancel
                            ? "مورد (إلغاء شراء)"
                            : "عميل / صرف";
            return (fromLoc, toLoc);
        }

        if (string.Equals(normalizedType, "Transfer", StringComparison.OrdinalIgnoreCase))
        {
            return (fromWarehouseName ?? string.Empty, toWarehouseName ?? string.Empty);
        }

        var inFrom = !string.IsNullOrWhiteSpace(fromWarehouseName) && !string.Equals(fromWarehouseName, toWarehouseName, StringComparison.OrdinalIgnoreCase)
            ? fromWarehouseName
            : isOpeningBalance
                ? "رصيد افتتاحي / بضاعة أول المدة"
                : isSalesReturn
                    ? "عميل (مرتجع)"
                    : "مورد معتمد";
        var inTo = toWarehouseName ?? fromWarehouseName ?? string.Empty;
        return (inFrom, inTo);
    }

    internal static string ResolveMovementOperatorDisplayName(
        string? rawCreatedBy,
        IReadOnlyDictionary<string, string> userLookup)
    {
        if (string.IsNullOrWhiteSpace(rawCreatedBy))
        {
            return "النظام";
        }

        var trimmed = rawCreatedBy.Trim();
        if (string.Equals(trimmed, "System", StringComparison.OrdinalIgnoreCase))
        {
            return "النظام";
        }

        if (userLookup.TryGetValue(trimmed, out var matchedFullName) && !string.IsNullOrWhiteSpace(matchedFullName))
        {
            return matchedFullName;
        }

        if (Guid.TryParse(trimmed, out _) || trimmed.Contains('@'))
        {
            return "النظام";
        }

        return trimmed;
    }
}

