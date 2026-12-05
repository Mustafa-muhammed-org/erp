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

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IInventoryService _inventoryService;
    private readonly IProductImportService _productImportService;
    private readonly IAuditLogService _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IBranchContextService _branchContext;
    private readonly IInventoryBatchService _batchService;
    private readonly IInventoryCostService _costService;
    private readonly IRealtimeEventPublisher? _realtimePublisher;

    public ProductsController(
        AppDbContext context,
        IInventoryService inventoryService,
        IProductImportService productImportService,
        IAuditLogService auditLogService,
        ITenantSequenceGenerator sequenceGenerator,
        IBranchContextService branchContext,
        IInventoryBatchService batchService,
        IInventoryCostService costService,
        IRealtimeEventPublisher? realtimePublisher = null)
    {
        _context = context;
        _inventoryService = inventoryService;
        _productImportService = productImportService;
        _auditLogService = auditLogService;
        _sequenceGenerator = sequenceGenerator;
        _branchContext = branchContext;
        _batchService = batchService;
        _costService = costService;
        _realtimePublisher = realtimePublisher;
    }

    private string CurrentActorName =>
        User.FindFirst(ClaimTypes.Name)?.Value
        ?? User.FindFirst("username")?.Value
        ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? "System";

    internal static bool HasCostPricePermission(ClaimsPrincipal? user)
    {
        if (user == null) return false;

        var role = user.FindFirst(ClaimTypes.Role)?.Value ?? user.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var perms = user.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(user.FindAll("permission").Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return perms.Contains(Permissions.Inventory.CostPriceView) ||
               perms.Contains("Permissions.Inventory.CostPrice.View") ||
               perms.Contains("*") ||
               perms.Contains("all");
    }

    internal static bool HasPriceViewPermission(ClaimsPrincipal? user)
    {
        if (user == null) return false;

        var role = user.FindFirst(ClaimTypes.Role)?.Value ?? user.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var perms = user.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(user.FindAll("permission").Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (perms.Contains(Permissions.Inventory.PricesView) ||
            perms.Contains("Permissions.Inventory.Prices.View") ||
            perms.Contains("inventory.view_prices") ||
            perms.Contains(Permissions.Inventory.CostPriceView) ||
            perms.Contains("Permissions.Inventory.CostPrice.View") ||
            perms.Contains("*") ||
            perms.Contains("all"))
        {
            return true;
        }

        // Storekeepers without explicit price view permission must never receive pricing fields
        if (string.Equals(role, nameof(UserRole.Storekeeper), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Backward compatibility for existing Cashier / BranchManager / Accountant tokens created before inventory.prices.view existed
        return string.Equals(role, nameof(UserRole.Cashier), StringComparison.OrdinalIgnoreCase) ||
               string.Equals(role, nameof(UserRole.BranchManager), StringComparison.OrdinalIgnoreCase) ||
               string.Equals(role, nameof(UserRole.Accountant), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasApproveAdjustmentPermission(ClaimsPrincipal? user)
    {
        if (user == null) return false;

        var role = user.FindFirst(ClaimTypes.Role)?.Value ?? user.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var perms = user.FindAll("permissions")
            .Select(c => c.Value)
            .Concat(user.FindAll("permission").Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return perms.Contains(Permissions.Inventory.ApproveAdjustment) ||
               perms.Contains("*") ||
               perms.Contains("all");
    }

    internal static object ToRedactedProductDto(Product p, bool canViewCost, bool canViewPrices = true)
    {
        decimal? costPrice = canViewCost ? p.CostPrice : null;
        decimal? profitMargin = canViewCost && p.CostPrice > 0m
            ? Math.Round(((p.SellingPrice - p.CostPrice) / p.CostPrice) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
        decimal? minProfitMargin = canViewCost ? p.MinProfitMargin : null;
        decimal? sellingPrice = canViewPrices ? p.SellingPrice : null;
        decimal? minSellingPrice = canViewPrices ? p.MinSellingPrice : null;

        return new
        {
            p.Id,
            p.Sku,
            p.Barcode,
            p.Name,
            p.CategoryId,
            CategoryName = p.Category != null ? p.Category.Name : (p.IsBundle ? "حزم المنتجات" : "عام"),
            CostPrice = costPrice,
            ProfitMargin = profitMargin,
            MinProfitMargin = minProfitMargin,
            RetailPrice = sellingPrice,
            SellingPrice = sellingPrice,
            MinSellingPrice = minSellingPrice,
            p.UnitOfMeasure,
            p.MinStockLevel,
            p.MaxStockLevel,
            p.MaxCashierDiscountPercent,
            p.IsActive,
            p.IsBundle,
            p.RequiresSerialNumber,
            p.RequiresSerialTracking,
            p.WarrantyMonths,
            p.HasExpiryDate,
            p.DefaultShelfLifeDays,
            p.ExpiryAlertDaysWarning,
            p.ExpiryAlertDaysCritical,
            p.WarehouseStocks
        };
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetProducts(
        [FromQuery] string? search, 
        [FromQuery] Guid? categoryId,
        [FromQuery] bool includeCost = false,
        [FromQuery] bool includeBundles = true,
        [FromQuery] Guid? branchId = null,
        [FromQuery] Guid? warehouseId = null)
    {
        if (User.IsInRole(nameof(UserRole.Driver)))
        {
            return Forbid();
        }

        var branchAccess = await _branchContext.ResolveBranchContextAsync(branchId, requireSingleBranch: false, allowAllBranchesMode: true);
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

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty && !accessibleWhIds.Contains(warehouseId.Value))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                domain = "BRANCH"
            });
        }

        var warehouseNames = accessibleWhIds.Count > 0
            ? await _context.Warehouses
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(w => w.TenantId == branchAccess.TenantId && accessibleWhIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => w.Name)
            : new Dictionary<Guid, string>();

        var query = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.WarehouseStocks)
                .ThenInclude(ws => ws.Shelf)
            .Include(p => p.QuantityTiers)
            .Include(p => p.BundleComponents)
                .ThenInclude(bc => bc.ComponentProduct)
                .ThenInclude(cp => cp!.WarehouseStocks)
            .Where(p => !p.IsBundle || p.IsActive)
            .AsQueryable();

        if (!includeBundles)
        {
            query = query.Where(p => !p.IsBundle);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.Name.Contains(search) || p.Sku.Contains(search) || (p.Barcode != null && p.Barcode.Contains(search)));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(p => p.CategoryId == categoryId.Value);
        }

        var canViewCost = HasCostPricePermission(User);
        var canViewPrices = HasPriceViewPermission(User);
        var exposeCost = includeCost && canViewCost;
        var products = await query.ToListAsync();

        var results = products.Select(p =>
        {
            var allAccessibleStocks = p.WarehouseStocks
                .Where(ws => accessibleWhIds.Contains(ws.WarehouseId) && ws.Quantity > 0)
                .ToList();

            var scopedStocks = warehouseId.HasValue && warehouseId.Value != Guid.Empty
                ? allAccessibleStocks.Where(ws => ws.WarehouseId == warehouseId.Value).ToList()
                : allAccessibleStocks;

            var internalQty = scope.InternalWarehouseId.HasValue
                ? allAccessibleStocks.Where(ws => ws.WarehouseId == scope.InternalWarehouseId.Value).Sum(ws => ws.Quantity)
                : 0;
            var linkedQty = allAccessibleStocks
                .Where(ws => scope.LinkedWarehouseIds.Contains(ws.WarehouseId))
                .Sum(ws => ws.Quantity);

            var effectiveTotalQty = p.IsBundle
                ? (p.BundleComponents.Count == 0
                    ? 0
                    : p.BundleComponents.Min(bc =>
                    {
                        var compAvail = bc.ComponentProduct?.WarehouseStocks
                            .Where(ws => warehouseId.HasValue && warehouseId.Value != Guid.Empty
                                ? ws.WarehouseId == warehouseId.Value
                                : accessibleWhIds.Contains(ws.WarehouseId))
                            .Sum(ws => Math.Max(0, ws.Quantity - ws.ReservedQuantity)) ?? 0;
                        return bc.Quantity > 0 ? (int)Math.Floor((decimal)compAvail / bc.Quantity) : 0;
                    }))
                : scopedStocks.Sum(ws => ws.Quantity);

            var primaryWhId = warehouseId.HasValue && warehouseId.Value != Guid.Empty
                ? warehouseId
                : (scopedStocks.Where(ws => ws.Quantity > 0).OrderByDescending(ws => ws.Quantity).Select(ws => (Guid?)ws.WarehouseId).FirstOrDefault()
                    ?? scopedStocks.OrderByDescending(ws => ws.Quantity).Select(ws => (Guid?)ws.WarehouseId).FirstOrDefault()
                    ?? scope.InternalWarehouseId);

            var primaryStockRow = primaryWhId.HasValue
                ? allAccessibleStocks.FirstOrDefault(ws => ws.WarehouseId == primaryWhId.Value)
                : null;

            var effectiveCost = p.IsBundle && p.BundleComponents.Count > 0
                ? p.BundleComponents.Sum(bc => (bc.ComponentProduct?.CostPrice ?? 0m) * bc.Quantity)
                : p.CostPrice;

            decimal? maskedCost = exposeCost ? effectiveCost : null;
            decimal? maskedMargin = exposeCost && effectiveCost > 0m
                ? Math.Round(((p.SellingPrice - effectiveCost) / effectiveCost) * 100m, 1, MidpointRounding.AwayFromZero)
                : null;
            decimal? maskedMinProfitMargin = exposeCost ? p.MinProfitMargin : null;
            decimal? maskedSellingPrice = canViewPrices ? p.SellingPrice : null;

            return new
            {
                p.Id,
                p.Sku,
                p.Barcode,
                p.Name,
                CategoryName = p.Category != null ? p.Category.Name : (p.IsBundle ? "حزم المنتجات" : "عام"),
                // Strict Cost & Price Masking: CostPriceView for cost/margin; PricesView for selling price
                CostPrice = maskedCost,
                ProfitMargin = maskedMargin,
                MinProfitMargin = maskedMinProfitMargin,
                RetailPrice = maskedSellingPrice,
                SellingPrice = maskedSellingPrice,
                UnitOfMeasure = p.IsBundle ? "حزمة" : p.UnitOfMeasure,
                p.MinStockLevel,
                p.MaxCashierDiscountPercent,
                TotalQuantity = Math.Max(0, effectiveTotalQty),
                TotalStock = Math.Max(0, effectiveTotalQty),
                InternalStock = Math.Max(0, internalQty),
                LinkedStock = Math.Max(0, linkedQty),
                SellableStock = Math.Max(0, p.IsBundle
                    ? effectiveTotalQty
                    : (warehouseId.HasValue && warehouseId.Value != Guid.Empty
                        ? effectiveTotalQty
                        : (branchAccess.IsAllBranchesMode || scope.AllowLinkedWarehouseSales ? effectiveTotalQty : internalQty))),
                WarehouseId = primaryWhId,
                WarehouseName = primaryWhId.HasValue ? warehouseNames.GetValueOrDefault(primaryWhId.Value, string.Empty) : string.Empty,
                ShelfLocation = primaryStockRow != null
                    ? (primaryStockRow.Shelf != null
                        ? (!string.IsNullOrWhiteSpace(primaryStockRow.Shelf.Code) ? primaryStockRow.Shelf.Code : primaryStockRow.Shelf.Name)
                        : (!string.IsNullOrWhiteSpace(primaryStockRow.ShelfLocation) ? primaryStockRow.ShelfLocation : null))
                    : null,
                WarehouseStocks = scopedStocks.Select(ws => new
                {
                    ws.WarehouseId,
                    WarehouseName = warehouseNames.GetValueOrDefault(ws.WarehouseId, string.Empty),
                    ws.Quantity,
                    ws.ReservedQuantity,
                    AvailableQuantity = Math.Max(0, ws.Quantity - ws.ReservedQuantity),
                    ws.ShelfId,
                    ShelfLocation = ws.Shelf != null
                        ? (!string.IsNullOrWhiteSpace(ws.Shelf.Code) ? ws.Shelf.Code : ws.Shelf.Name)
                        : (!string.IsNullOrWhiteSpace(ws.ShelfLocation) ? ws.ShelfLocation : null)
                }).ToList(),
                p.IsActive,
                p.IsBundle,
                p.RequiresSerialNumber,
                p.RequiresSerialTracking,
                p.WarrantyMonths,
                p.HasExpiryDate,
                p.DefaultShelfLifeDays,
                p.ExpiryAlertDaysWarning,
                p.ExpiryAlertDaysCritical,
                QuantityTiers = canViewPrices
                    ? p.QuantityTiers
                        .OrderBy(t => t.MinQty)
                        .Select(t => new
                        {
                            t.Id,
                            t.ProductId,
                            t.MinQty,
                            t.MaxQty,
                            t.UnitPrice,
                            t.UpdatedAt
                        }).ToList()
                    : new()
            };
        }).ToList();

        return Ok(results);
    }

    [HttpGet("barcode/{barcode}")]
    public async Task<ActionResult<object>> GetByBarcode(string barcode)
    {
        if (User.IsInRole(nameof(UserRole.Driver)))
        {
            return Forbid();
        }

        var product = await _inventoryService.GetProductByBarcodeAsync(barcode);
        if (product == null) return NotFound(new { errorCode = "ERR_PRODUCT_NOT_FOUND" });
        return Ok(ToRedactedProductDto(product, HasCostPricePermission(User), HasPriceViewPermission(User)));
    }

    public sealed class CreateProductRequestDto
    {
        public string? Sku { get; set; }
        public string? Barcode { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public Guid? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public decimal CostPrice { get; set; }
        public decimal SellingPrice { get; set; }
        public decimal MinSellingPrice { get; set; }
        public decimal MinProfitMargin { get; set; }
        public int MinStockLevel { get; set; } = 5;
        public string Unit { get; set; } = "Piece";
        public bool RequiresSerialNumber { get; set; }
        public int WarrantyMonths { get; set; }
        public bool HasExpiryDate { get; set; }
        public int? DefaultShelfLifeDays { get; set; }
        public int? ExpiryAlertDaysWarning { get; set; }
        public int? ExpiryAlertDaysCritical { get; set; }
        public List<BatchSplitInputDto>? InitialBatchSplits { get; set; }
        public string? InitialBatchNumber { get; set; }
        public DateOnly? InitialProductionDate { get; set; }
        public DateOnly? InitialExpiryDate { get; set; }
        public bool IsBundle { get; set; }
        public int? InitialStock { get; set; }
        public Guid? WarehouseId { get; set; }
        public string? ShelfLocation { get; set; }
    }

    [HttpPost]
    [HasPermission(Permissions.Inventory.ItemsCreate)]
    public async Task<ActionResult<Product>> CreateProduct(
        [FromBody] CreateProductRequestDto dto,
        [FromQuery] int? initialStock = null,
        [FromQuery] Guid? warehouseId = null)
    {
        if (User.IsInRole(nameof(UserRole.Storekeeper)))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<object>.Fail("ERR_FORBIDDEN_PERMISSION_DENIED", "SECURITY"));
        }

        if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_PRODUCT_DATA" });
        }

        var rawTenant = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        Guid? effectiveTenantId = Guid.TryParse(rawTenant, out var jwtTenantId) && jwtTenantId != Guid.Empty
            ? jwtTenantId
            : _context.CurrentTenantId;

        if (!effectiveTenantId.HasValue || effectiveTenantId.Value == Guid.Empty)
        {
            return Unauthorized(new { success = false, errorCode = "ERR_TENANT_REQUIRED" });
        }

        if (dto.CostPrice < 0m || dto.SellingPrice < 0m || dto.MinSellingPrice < 0m)
        {
            return BadRequest(new { success = false, errorCode = "ERR_INVALID_AMOUNT" });
        }

        var now = DateTime.UtcNow;
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var resolvedSku = string.IsNullOrWhiteSpace(dto.Sku)
            ? await _sequenceGenerator.NextCodeAsync(effectiveTenantId.Value, SequenceEntityType.Product)
            : dto.Sku.Trim().ToUpperInvariant();

        var resolvedBarcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode.Trim();

        var cleanCategoryId = dto.CategoryId;
        if (!cleanCategoryId.HasValue || cleanCategoryId.Value == Guid.Empty)
        {
            var targetCatName = !string.IsNullOrWhiteSpace(dto.CategoryName) ? dto.CategoryName.Trim() : null;
            if (targetCatName != null)
            {
                var existingCat = await _context.Categories.FirstOrDefaultAsync(c => c.Name.ToLower() == targetCatName.ToLower());
                if (existingCat != null)
                {
                    cleanCategoryId = existingCat.Id;
                }
                else
                {
                    var newCat = new Category
                    {
                        Id = Guid.NewGuid(),
                        TenantId = effectiveTenantId.Value,
                        Name = targetCatName,
                        Code = $"CAT-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
                    };
                    _context.Categories.Add(newCat);
                    cleanCategoryId = newCat.Id;
                }
            }
            else
            {
                var defaultCat = await _context.Categories
                    .FirstOrDefaultAsync(c => c.IsDefault || c.Name == "عام" || c.Name == "General");
                if (defaultCat == null)
                {
                    defaultCat = new Category
                    {
                        Id = Guid.NewGuid(),
                        TenantId = effectiveTenantId.Value,
                        Name = CategoriesController.DefaultGeneralCategoryName,
                        Code = CategoriesController.DefaultGeneralCategoryCode,
                        IsDefault = true
                    };
                    _context.Categories.Add(defaultCat);
                }
                cleanCategoryId = defaultCat.Id;
            }
        }

        var product = new Product
        {
            Id = Guid.NewGuid(),
            TenantId = effectiveTenantId.Value,
            Sku = resolvedSku,
            Barcode = resolvedBarcode,
            Name = dto.Name.Trim(),
            CategoryId = cleanCategoryId ?? Guid.Empty,
            CostPrice = HasCostPricePermission(User) ? dto.CostPrice : 0m,
            SellingPrice = HasPriceViewPermission(User) ? dto.SellingPrice : 0m,
            MinSellingPrice = HasPriceViewPermission(User) ? dto.MinSellingPrice : 0m,
            MinProfitMargin = HasCostPricePermission(User) ? dto.MinProfitMargin : 0m,
            MinStockLevel = Math.Max(0, dto.MinStockLevel),
            UnitOfMeasure = string.IsNullOrWhiteSpace(dto.Unit) ? "Piece" : dto.Unit.Trim(),
            RequiresSerialNumber = dto.RequiresSerialNumber,
            WarrantyMonths = Math.Max(0, dto.WarrantyMonths),
            HasExpiryDate = dto.HasExpiryDate,
            DefaultShelfLifeDays = dto.DefaultShelfLifeDays.HasValue && dto.DefaultShelfLifeDays.Value > 0 ? dto.DefaultShelfLifeDays.Value : null,
            ExpiryAlertDaysWarning = dto.ExpiryAlertDaysWarning.HasValue && dto.ExpiryAlertDaysWarning.Value >= 0 ? dto.ExpiryAlertDaysWarning.Value : null,
            ExpiryAlertDaysCritical = dto.ExpiryAlertDaysCritical.HasValue && dto.ExpiryAlertDaysCritical.Value >= 0 ? dto.ExpiryAlertDaysCritical.Value : null,
            IsBundle = dto.IsBundle,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.Products.Add(product);

        if (!product.IsBundle)
        {
            var openingQty = initialStock ?? dto.InitialStock ?? 0;
            if (openingQty > 0)
            {
                if (!HasApproveAdjustmentPermission(User))
                {
                    await transaction.RollbackAsync();
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        errorCode = "ERR_OPENING_BALANCE_REQUIRES_ADMIN",
                        domain = "INVENTORY"
                    });
                }

                var openBranchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
                if (!openBranchAccess.Success || !openBranchAccess.EffectiveBranchId.HasValue)
                {
                    await transaction.RollbackAsync();
                    return StatusCode(openBranchAccess.HttpStatusCode, new
                    {
                        success = false,
                        errorCode = openBranchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                        domain = openBranchAccess.Domain ?? "BRANCH"
                    });
                }

                var openScope = await _branchContext.ResolveAccessibleWarehousesAsync(effectiveTenantId.Value, openBranchAccess.EffectiveBranchId.Value);
                var requestedWhId = warehouseId ?? dto.WarehouseId;
                var targetWarehouseId = requestedWhId ?? openScope.InternalWarehouseId ?? openScope.AccessibleWarehouseIds.FirstOrDefault();

                if (targetWarehouseId == Guid.Empty || !openScope.AccessibleWarehouseIds.Contains(targetWarehouseId))
                {
                    await transaction.RollbackAsync();
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        errorCode = "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH",
                        domain = "BRANCH"
                    });
                }

                _context.WarehouseStocks.Add(new WarehouseStock
                {
                    TenantId = product.TenantId,
                    WarehouseId = targetWarehouseId,
                    ProductId = product.Id,
                    Quantity = openingQty,
                    ShelfLocation = string.IsNullOrWhiteSpace(dto.ShelfLocation) ? "A-01-01" : dto.ShelfLocation.Trim(),
                    LastCountedAt = now
                });

                var actor = User.Identity?.Name ?? "System";
                var openMovement = new StockMovement
                {
                    Id = Guid.NewGuid(),
                    TenantId = product.TenantId,
                    BranchId = openBranchAccess.EffectiveBranchId.Value,
                    MovementNumber = $"MOV-OPEN-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                    MovementType = "Inbound",
                    FromWarehouseId = null,
                    ToWarehouseId = targetWarehouseId,
                    ReferenceNumber = product.Sku,
                    Notes = $"رصيد افتتاحي عند تعريف الصنف ({product.Name})",
                    CreatedBy = actor,
                    MovementDate = now,
                    Items = new List<StockMovementItem>()
                };

                if (product.HasExpiryDate)
                {
                    var splits = dto.InitialBatchSplits;
                    if ((splits == null || splits.Count == 0) && dto.InitialExpiryDate.HasValue)
                    {
                        splits = new List<BatchSplitInputDto>
                        {
                            new BatchSplitInputDto
                            {
                                BatchNumber = dto.InitialBatchNumber,
                                ProductionDate = dto.InitialProductionDate,
                                ExpiryDate = dto.InitialExpiryDate,
                                Quantity = openingQty
                            }
                        };
                    }

                    try
                    {
                        var createdBatches = await _batchService.ReceiveBatchesInTransactionAsync(
                            effectiveTenantId.Value,
                            openBranchAccess.EffectiveBranchId.Value,
                            targetWarehouseId,
                            product,
                            openingQty,
                            product.CostPrice,
                            splits,
                            "PRODUCT_OPENING",
                            product.Id,
                            null,
                            actor,
                            HasApproveAdjustmentPermission(User));

                        foreach (var (batch, batchQty) in createdBatches)
                        {
                            openMovement.Items.Add(new StockMovementItem
                            {
                                Id = Guid.NewGuid(),
                                TenantId = product.TenantId,
                                ProductId = product.Id,
                                BatchId = batch.Id,
                                Quantity = (int)Math.Round(batchQty, MidpointRounding.AwayFromZero),
                                UnitCost = product.CostPrice
                            });
                        }
                    }
                    catch (BatchOperationException ex)
                    {
                        await transaction.RollbackAsync();
                        return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
                    }
                }
                else
                {
                    openMovement.Items.Add(new StockMovementItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = product.TenantId,
                        ProductId = product.Id,
                        Quantity = openingQty,
                        UnitCost = product.CostPrice
                    });
                }
                _context.StockMovements.Add(openMovement);

                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TenantId = product.TenantId,
                    ProductId = product.Id,
                    WarehouseId = targetWarehouseId,
                    QuantityChange = openingQty,
                    TransactionType = "OPENING_STOCK",
                    Reason = $"رصيد افتتاحي لصنف جديد ({product.Name})",
                    ReferenceUserId = actor,
                    CreatedAt = now
                });
            }
        }

        _auditLogService.QueueLog(
            action: "PRODUCT_CREATE",
            entityName: "products",
            entityId: product.Sku,
            oldValues: null,
            newValues: new
            {
                sku = product.Sku,
                name = product.Name,
                costPrice = product.CostPrice,
                sellingPrice = product.SellingPrice,
                openingQty = dto.InitialStock ?? 0
            },
            tenantIdOverride: product.TenantId);

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        if (_realtimePublisher != null && effectiveTenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(effectiveTenantId.Value, RealtimeEventTypes.InventoryUpdated, product.Id.ToString());
        }
        return CreatedAtAction(
            nameof(GetProducts),
            new { id = product.Id },
            ToRedactedProductDto(product, HasCostPricePermission(User), HasPriceViewPermission(User)));
    }

    /// <summary>
    /// Updates general product metadata (name, barcode, pricing, classification).
    /// STRICT AUDIT POLICY: Direct overwriting of stock quantity is prohibited here.
    /// Stock quantity is strictly governed by ledger transactions via POST /api/inventory/adjustments.
    /// </summary>
    [HttpPut("{id}")]
    [HasPermission(Permissions.Inventory.ItemsEdit)]
    public async Task<ActionResult<Product>> UpdateProduct(Guid id, Product updatedProduct)
    {
        if (User.IsInRole(nameof(UserRole.Storekeeper)))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<object>.Fail("ERR_FORBIDDEN_PERMISSION_DENIED", "SECURITY"));
        }

        var product = await _context.Products.FindAsync(id);
        if (product == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_PRODUCT_NOT_FOUND", message = "الصنف غير موجود" });
        }

        var oldSellingPrice = product.SellingPrice;
        var oldMinSellingPrice = product.MinSellingPrice;
        var oldCostPrice = product.CostPrice;
        var oldName = product.Name;
        var oldSku = product.Sku;
        var oldBarcode = product.Barcode;
        var oldUnitOfMeasure = product.UnitOfMeasure;
        var oldMinStockLevel = product.MinStockLevel;
        var oldMaxStockLevel = product.MaxStockLevel;
        var oldMaxDiscount = product.MaxCashierDiscountPercent;
        var oldRequiresSerial = product.RequiresSerialNumber;
        var oldWarrantyMonths = product.WarrantyMonths;
        var oldHasExpiry = product.HasExpiryDate;
        var oldShelfLife = product.DefaultShelfLifeDays;
        var oldWarnDays = product.ExpiryAlertDaysWarning;
        var oldCritDays = product.ExpiryAlertDaysCritical;
        var oldIsActive = product.IsActive;

        var canEditCost = HasCostPricePermission(User);
        var canEditPrices = HasPriceViewPermission(User);

        // The cost is the system-maintained weighted average. It can be set by hand only while the
        // tenant holds none of the product; otherwise the change needs a revaluation document.
        var costChangeRequested = canEditCost && updatedProduct.CostPrice > 0
            && WeightedAverageCost.Round(updatedProduct.CostPrice) != product.CostPrice;
        await using var costTx = costChangeRequested ? await _context.Database.BeginTransactionAsync() : null;
        if (costChangeRequested)
        {
            var costTenantId = product.TenantId ?? _context.CurrentTenantId;
            if (!costTenantId.HasValue || costTenantId.Value == Guid.Empty)
            {
                return BadRequest(ApiResponse<object>.Fail("ERR_TENANT_REQUIRED", "SECURITY"));
            }
            try
            {
                await _costService.SetManualCostAsync(costTenantId.Value, product.Id, updatedProduct.CostPrice);
            }
            catch (InventoryCostException ex)
            {
                return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
            }
        }

        product.Name = updatedProduct.Name;
        product.Sku = updatedProduct.Sku;
        product.Barcode = updatedProduct.Barcode;
        if (canEditPrices)
        {
            product.SellingPrice = updatedProduct.SellingPrice;
            product.MinSellingPrice = updatedProduct.MinSellingPrice;
        }
        product.UnitOfMeasure = updatedProduct.UnitOfMeasure;
        product.MinStockLevel = updatedProduct.MinStockLevel;
        product.MaxStockLevel = updatedProduct.MaxStockLevel;
        product.MaxCashierDiscountPercent = updatedProduct.MaxCashierDiscountPercent;
        product.RequiresSerialNumber = updatedProduct.RequiresSerialNumber;
        product.WarrantyMonths = Math.Max(0, updatedProduct.WarrantyMonths);
        product.HasExpiryDate = updatedProduct.HasExpiryDate;
        product.DefaultShelfLifeDays = updatedProduct.DefaultShelfLifeDays.HasValue && updatedProduct.DefaultShelfLifeDays.Value > 0 ? updatedProduct.DefaultShelfLifeDays.Value : null;
        product.ExpiryAlertDaysWarning = updatedProduct.ExpiryAlertDaysWarning.HasValue && updatedProduct.ExpiryAlertDaysWarning.Value >= 0 ? updatedProduct.ExpiryAlertDaysWarning.Value : null;
        product.ExpiryAlertDaysCritical = updatedProduct.ExpiryAlertDaysCritical.HasValue && updatedProduct.ExpiryAlertDaysCritical.Value >= 0 ? updatedProduct.ExpiryAlertDaysCritical.Value : null;
        product.IsActive = updatedProduct.IsActive;
        product.UpdatedAt = DateTime.UtcNow;

        if (oldSellingPrice != product.SellingPrice ||
            oldMinSellingPrice != product.MinSellingPrice ||
            oldCostPrice != product.CostPrice)
        {
            _auditLogService.QueueLog(
                action: "PRICE_CHANGE",
                entityName: "products",
                entityId: product.Id.ToString(),
                oldValues: new
                {
                    Sku = oldSku,
                    Name = oldName,
                    CostPrice = oldCostPrice,
                    SellingPrice = oldSellingPrice,
                    MinSellingPrice = oldMinSellingPrice
                },
                newValues: new
                {
                    product.Sku,
                    product.Name,
                    CostPrice = product.CostPrice,
                    SellingPrice = product.SellingPrice,
                    MinSellingPrice = product.MinSellingPrice
                },
                tenantIdOverride: product.TenantId);
        }

        if (oldName != product.Name ||
            oldSku != product.Sku ||
            oldBarcode != product.Barcode ||
            oldUnitOfMeasure != product.UnitOfMeasure ||
            oldMinStockLevel != product.MinStockLevel ||
            oldMaxStockLevel != product.MaxStockLevel ||
            oldMaxDiscount != product.MaxCashierDiscountPercent ||
            oldRequiresSerial != product.RequiresSerialNumber ||
            oldWarrantyMonths != product.WarrantyMonths ||
            oldHasExpiry != product.HasExpiryDate ||
            oldShelfLife != product.DefaultShelfLifeDays ||
            oldWarnDays != product.ExpiryAlertDaysWarning ||
            oldCritDays != product.ExpiryAlertDaysCritical ||
            oldIsActive != product.IsActive)
        {
            _auditLogService.QueueLog(
                action: "PRODUCT_UPDATE",
                entityName: "products",
                entityId: product.Id.ToString(),
                oldValues: new
                {
                    name = oldName,
                    sku = oldSku,
                    barcode = oldBarcode,
                    unitOfMeasure = oldUnitOfMeasure,
                    minStockLevel = oldMinStockLevel,
                    maxStockLevel = oldMaxStockLevel,
                    maxCashierDiscountPercent = oldMaxDiscount,
                    requiresSerialNumber = oldRequiresSerial,
                    warrantyMonths = oldWarrantyMonths,
                    isActive = oldIsActive
                },
                newValues: new
                {
                    name = product.Name,
                    sku = product.Sku,
                    barcode = product.Barcode,
                    unitOfMeasure = product.UnitOfMeasure,
                    minStockLevel = product.MinStockLevel,
                    maxStockLevel = product.MaxStockLevel,
                    maxCashierDiscountPercent = product.MaxCashierDiscountPercent,
                    requiresSerialNumber = product.RequiresSerialNumber,
                    warrantyMonths = product.WarrantyMonths,
                    hasExpiryDate = product.HasExpiryDate,
                    defaultShelfLifeDays = product.DefaultShelfLifeDays,
                    expiryAlertDaysWarning = product.ExpiryAlertDaysWarning,
                    expiryAlertDaysCritical = product.ExpiryAlertDaysCritical,
                    isActive = product.IsActive
                },
                tenantIdOverride: product.TenantId);
        }

        await _context.SaveChangesAsync();
        if (costTx != null)
        {
            await costTx.CommitAsync();
        }
        var updTenantId = product.TenantId ?? _context.CurrentTenantId;
        if (_realtimePublisher != null && updTenantId.HasValue && updTenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(updTenantId.Value, RealtimeEventTypes.InventoryUpdated, product.Id.ToString());
        }
        return Ok(ToRedactedProductDto(product, canEditCost, canEditPrices));
    }

    [HttpGet("import-template")]
    [HasPermission(Permissions.Inventory.BulkImport)]
    public IActionResult DownloadImportTemplate([FromQuery] string format = "xlsx")
    {
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var csvBytes = _productImportService.GenerateTemplateCsv();
            return File(csvBytes, "text/csv; charset=utf-8", "products_import_template.csv");
        }

        var xlsxBytes = _productImportService.GenerateTemplateXlsx();
        return File(
            xlsxBytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "products_import_template.xlsx");
    }

    [HttpPost("import")]
    [HasPermission(Permissions.Inventory.BulkImport)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<BulkProductImportResultDto>>> ImportProducts(
        IFormFile? file,
        [FromQuery] bool dryRun = false,
        CancellationToken ct = default)
    {
        var result = await _productImportService.ImportAsync(file, dryRun, CurrentActorName, ct);
        if (!result.Success)
        {
            return BadRequest(result);
        }

        return Ok(result);
    }

    [HttpDelete("{id}")]
    [HasPermission(Permissions.Inventory.ItemsDelete)]
    public async Task<ActionResult> DeleteProduct(Guid id)
    {
        if (User.IsInRole(nameof(UserRole.Storekeeper)))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<object>.Fail("ERR_FORBIDDEN_PERMISSION_DENIED", "SECURITY"));
        }

        var product = await _context.Products.FindAsync(id);
        if (product == null)
        {
            return NotFound(new { success = false, errorCode = "ERR_PRODUCT_NOT_FOUND", message = "الصنف غير موجود" });
        }

        _auditLogService.QueueLog(
            action: "PRODUCT_DELETE",
            entityName: "products",
            entityId: product.Sku,
            oldValues: new { sku = product.Sku, name = product.Name, sellingPrice = product.SellingPrice },
            newValues: null,
            tenantIdOverride: product.TenantId);

        _context.Products.Remove(product);
        await _context.SaveChangesAsync();
        var delTenantId = product.TenantId ?? _context.CurrentTenantId;
        if (_realtimePublisher != null && delTenantId.HasValue && delTenantId.Value != Guid.Empty)
        {
            await _realtimePublisher.PublishTenantEventAsync(delTenantId.Value, RealtimeEventTypes.InventoryUpdated, id.ToString());
        }
        return Ok(new { success = true, message = "تم حذف الصنف بنجاح" });
    }

    [HttpGet("low-stock")]
    public async Task<ActionResult> GetLowStock()
    {
        if (User.IsInRole(nameof(UserRole.Driver)))
        {
            return Forbid();
        }

        var alerts = await _inventoryService.GetLowStockAlertsAsync();
        var canViewCost = HasCostPricePermission(User);
        var canViewPrices = HasPriceViewPermission(User);
        return Ok(alerts.Select(p => ToRedactedProductDto(p, canViewCost, canViewPrices)).ToList());
    }
}

