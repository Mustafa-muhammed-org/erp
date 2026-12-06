using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ERP.Warehouse.Api.Domain.Constants;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public class DiscountEngineService : IDiscountEngineService
{
    private readonly AppDbContext _context;
    private readonly ILogger<DiscountEngineService> _logger;
    private readonly IDatabase? _redisDb;
    private readonly ILoyaltyService? _loyaltyService;
    private readonly IAuditLogService? _auditLogService;
    private readonly IShiftAutomationService? _shiftAutomationService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IPaymentAccountResolver _paymentAccountResolver;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IBranchContextService? _branchContextService;
    private readonly IDeliveryService? _deliveryService;
    private readonly IInventoryBatchService? _batchService;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly IProfitabilityCacheInvalidator? _profitabilityCache;

    // Standardized generic error message (Strict Cost Masking: Never leak CostPrice or Margins)
    private const string ErrorCodeLimitExceeded = "ERR_DISCOUNT_EXCEEDED_LIMIT";
    private const string GenericExceededMessageAr = "تجاوزت الحد المسموح به للخصم على هذه المادة";
    private const string ErrorCodeInvalidDiscount = "ERR_INVALID_DISCOUNT";
    private const string ErrorCodeLineDiscountExceedsPrice = "ERR_LINE_DISCOUNT_EXCEEDS_PRICE";
    private const string ErrorCodeInvalidUnitPrice = "ERR_INVALID_UNIT_PRICE";
    private const string ErrorCodeDiscountExceedsTotal = "ERR_DISCOUNT_EXCEEDS_TOTAL";

    public DiscountEngineService(
        AppDbContext context,
        ILogger<DiscountEngineService> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IPaymentAccountResolver paymentAccountResolver,
        IConnectionMultiplexer? redis = null,
        ILoyaltyService? loyaltyService = null,
        IAuditLogService? auditLogService = null,
        IShiftAutomationService? shiftAutomationService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IBranchContextService? branchContextService = null,
        IDeliveryService? deliveryService = null,
        IInventoryBatchService? batchService = null,
        IHttpContextAccessor? httpContextAccessor = null,
        IProfitabilityCacheInvalidator? profitabilityCache = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _paymentAccountResolver = paymentAccountResolver;
        _redisDb = redis?.GetDatabase();
        _loyaltyService = loyaltyService;
        _auditLogService = auditLogService;
        _shiftAutomationService = shiftAutomationService;
        _realtimePublisher = realtimePublisher;
        _branchContextService = branchContextService;
        _deliveryService = deliveryService;
        _batchService = batchService;
        _httpContextAccessor = httpContextAccessor;
        _profitabilityCache = profitabilityCache;
    }

    /// <summary>
    /// Returns strictly masked products for POS terminal.
    /// Excludes CostPrice, MinProfitMargin, and internal floor prices.
    /// </summary>
    public async Task<IEnumerable<PosProductDto>> GetPosProductsAsync(string? search, Guid? categoryId)
    {
        HashSet<Guid>? sellableWhIds = null;
        if (_branchContextService != null)
        {
            var branchAccess = await _branchContextService.ResolveBranchContextAsync(requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return Array.Empty<PosProductDto>();
            }

            var scope = await _branchContextService.ResolveAccessibleWarehousesAsync(
                branchAccess.TenantId,
                branchAccess.EffectiveBranchId.Value);
            sellableWhIds = scope.AllowLinkedWarehouseSales
                ? scope.AccessibleWarehouseIds
                : (scope.InternalWarehouseId.HasValue ? new HashSet<Guid> { scope.InternalWarehouseId.Value } : new HashSet<Guid>());
        }

        var query = _context.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.WarehouseStocks)
            .Include(p => p.QuantityTiers)
            .Include(p => p.BundleComponents)
                .ThenInclude(bc => bc.ComponentProduct)
                .ThenInclude(cp => cp!.WarehouseStocks)
            .Where(p => p.IsActive)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p => 
                p.Name.ToLower().Contains(term) || 
                p.Sku.ToLower().Contains(term) || 
                (p.Barcode != null && p.Barcode.Contains(term)));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(p => p.CategoryId == categoryId.Value);
        }

        var items = await query.ToListAsync();

        var expiryProductIds = items.Where(p => p.HasExpiryDate).Select(p => p.Id).ToList();
        var today = _batchService?.GetTenantToday() ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        var nearestBatchesByProduct = new Dictionary<Guid, InventoryBatch>();
        int criticalThresholdDays = 15;

        if (expiryProductIds.Count > 0)
        {
            var tenantIdForPos = _context.CurrentTenantId;
            if (tenantIdForPos.HasValue && tenantIdForPos.Value != Guid.Empty)
            {
                var posFeatures = await _context.Tenants
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(t => t.Id == tenantIdForPos.Value)
                    .Select(t => t.Features)
                    .FirstOrDefaultAsync();
                if (posFeatures != null)
                {
                    criticalThresholdDays = Math.Max(0, posFeatures.PosCriticalExpiryWarningDays);
                }
            }

            var activeBatches = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => expiryProductIds.Contains(b.ProductId)
                            && (sellableWhIds == null || sellableWhIds.Contains(b.WarehouseId))
                            && b.RemainingQuantity > b.ReservedQuantity
                            && b.ExpiryDate > today
                            && (b.Status == InventoryBatchStatuses.Active || b.Status == InventoryBatchStatuses.NearExpiry))
                .OrderBy(b => b.ExpiryDate)
                .ThenBy(b => b.CreatedAt)
                .ToListAsync();

            foreach (var b in activeBatches)
            {
                if (!nearestBatchesByProduct.ContainsKey(b.ProductId))
                {
                    nearestBatchesByProduct[b.ProductId] = b;
                }
            }
        }

        return items.Select(p =>
        {
            var availableStock = p.IsBundle
                ? (p.BundleComponents.Count == 0
                    ? 0
                    : p.BundleComponents.Min(bc =>
                    {
                        var compStocks = bc.ComponentProduct?.WarehouseStocks
                            .Where(ws => sellableWhIds == null || sellableWhIds.Contains(ws.WarehouseId));
                        var compAvail = compStocks?.Sum(ws => Math.Max(0, ws.Quantity - ws.ReservedQuantity)) ?? 0;
                        return bc.Quantity > 0 ? (int)Math.Floor((decimal)compAvail / bc.Quantity) : 0;
                    }))
                : p.WarehouseStocks
                    .Where(ws => sellableWhIds == null || sellableWhIds.Contains(ws.WarehouseId))
                    .Sum(ws => Math.Max(0, ws.Quantity - ws.ReservedQuantity));

            nearestBatchesByProduct.TryGetValue(p.Id, out var nearestBatch);
            int? nearestDays = nearestBatch != null ? nearestBatch.ExpiryDate.DayNumber - today.DayNumber : null;

            return new PosProductDto
            {
                Id = p.Id,
                Sku = p.Sku,
                Barcode = p.Barcode,
                Name = p.Name,
                CategoryName = p.Category != null ? p.Category.Name : (p.IsBundle ? "حزم المنتجات" : "عام"),
                RetailPrice = p.SellingPrice, // Strict Cost Masking: Only selling price
                UnitOfMeasure = p.IsBundle ? "حزمة" : p.UnitOfMeasure,
                AvailableStock = Math.Max(0, availableStock),
                MaxCashierDiscountPercent = p.MaxCashierDiscountPercent > 0 ? p.MaxCashierDiscountPercent : 5.0m,
                IsActive = p.IsActive,
                IsBundle = p.IsBundle,
                RequiresSerialNumber = p.RequiresSerialNumber,
                WarrantyMonths = p.WarrantyMonths,
                HasExpiryDate = p.HasExpiryDate,
                NearestExpiryDate = nearestBatch?.ExpiryDate,
                NearestExpiryDaysRemaining = nearestDays,
                HasCriticalExpiry = nearestDays.HasValue && nearestDays.Value <= criticalThresholdDays,
                ActiveClearanceDiscountPercent = nearestBatch?.ClearanceDiscountPercent,
                ClearanceBundleTag = nearestBatch?.ClearanceBundleTag,
                QuantityTiers = p.QuantityTiers
                    .OrderBy(t => t.MinQty)
                    .Select(t => new PosQuantityTierDto(t.Id, t.MinQty, t.MaxQty, t.UnitPrice))
                    .ToList()
            };
        }).ToList();
    }

    private static ProductQuantityTier? MatchActiveQuantityTier(Product product, int quantity)
    {
        var safeQty = quantity < 1 ? 1 : quantity;
        return product.QuantityTiers
            .Where(t => safeQty >= t.MinQty
                        && (!t.MaxQty.HasValue || safeQty <= t.MaxQty.Value)
                        && (!t.TenantId.HasValue || !product.TenantId.HasValue || t.TenantId == product.TenantId))
            .OrderByDescending(t => t.MinQty)
            .FirstOrDefault();
    }

    /// <summary>
    /// Silent Backend Validation:
    /// 1. Official Volume Pricing Tiers for (ProductId, Quantity) are exempt from single-unit MinSellingPrice floor checks.
    /// 2. Manual cashier override / discount check: proposedPrice >= MinSellingPrice AND proposedPrice >= (CostPrice + MinProfitMargin).
    /// Returns ERR_DISCOUNT_EXCEEDED_LIMIT with generic message on violation.
    /// </summary>
    public async Task<ValidateDiscountResponse> ValidateDiscountAsync(ValidateDiscountRequest request)
    {
        var product = await _context.Products
            .AsNoTracking()
            .Include(p => p.QuantityTiers)
            .FirstOrDefaultAsync(p => p.Id == request.ProductId);
        if (product == null)
        {
            return new ValidateDiscountResponse
            {
                IsAllowed = false,
                ErrorCode = "ERR_PRODUCT_NOT_FOUND",
                ErrorMessage = "المنتج غير موجود في قاعدة البيانات"
            };
        }

        var matchedTier = MatchActiveQuantityTier(product, request.Quantity);
        decimal discountAmount;
        decimal proposedUnitPrice;

        bool isExplicitUnitPrice = request.UnitPrice.HasValue &&
            (string.Equals(request.DiscountType, "NONE", StringComparison.OrdinalIgnoreCase) || request.DiscountValue == 0);

        var inputError = GetLinePricingInputError(
            product.SellingPrice, request.UnitPrice, isExplicitUnitPrice, request.DiscountType, request.DiscountValue);
        if (inputError != null)
        {
            return new ValidateDiscountResponse
            {
                IsAllowed = false,
                ErrorCode = inputError,
                OriginalPrice = product.SellingPrice,
                DiscountAmount = 0m,
                FinalPrice = product.SellingPrice
            };
        }

        if (isExplicitUnitPrice)
        {
            proposedUnitPrice = request.UnitPrice!.Value;
            // A price above the catalog price is a markup, not a discount.
            discountAmount = proposedUnitPrice < product.SellingPrice ? product.SellingPrice - proposedUnitPrice : 0m;
        }
        else
        {
            (discountAmount, _, proposedUnitPrice) = CalculateDiscount(
                product.SellingPrice, request.DiscountType, request.DiscountValue);
        }

        // Case 1: Proposed price is invalid or negative
        if (proposedUnitPrice < 0)
        {
            return new ValidateDiscountResponse
            {
                IsAllowed = false,
                ErrorCode = ErrorCodeLimitExceeded,
                ErrorMessage = GenericExceededMessageAr,
                OriginalPrice = product.SellingPrice,
                DiscountAmount = discountAmount,
                FinalPrice = product.SellingPrice
            };
        }

        // Exempt active Volume Pricing Tier from manual MinSellingPrice floor check
        bool isOfficialVolumeTier = matchedTier != null
            && proposedUnitPrice >= matchedTier.UnitPrice
            && !string.Equals(request.PricingSource, "manual_override", StringComparison.OrdinalIgnoreCase);

        if (isOfficialVolumeTier)
        {
            return new ValidateDiscountResponse
            {
                IsAllowed = true,
                RequiresManagerOverride = false,
                OriginalPrice = product.SellingPrice,
                DiscountAmount = 0m,
                FinalPrice = proposedUnitPrice
            };
        }

        // Silent Internal Floor (Never expose to client)
        var costFloor = product.CostPrice + product.MinProfitMargin;
        var minSellingFloor = product.MinSellingPrice > 0 ? product.MinSellingPrice : 0m;
        var effectiveFloor = Math.Max(costFloor, minSellingFloor);

        // Floor Price Engine Check:
        // Any proposed price >= effectiveFloor is accepted immediately without supervisor PIN!
        if (proposedUnitPrice >= effectiveFloor)
        {
            return new ValidateDiscountResponse
            {
                IsAllowed = true,
                RequiresManagerOverride = false,
                OriginalPrice = product.SellingPrice,
                DiscountAmount = discountAmount,
                FinalPrice = proposedUnitPrice
            };
        }

        // Fails validation -> Below safety floor: Lock, reject, return generic error
        return new ValidateDiscountResponse
        {
            IsAllowed = false,
            ErrorCode = ErrorCodeLimitExceeded,
            ErrorMessage = GenericExceededMessageAr,
            OriginalPrice = product.SellingPrice,
            DiscountAmount = discountAmount,
            FinalPrice = product.SellingPrice
        };
    }

    /// <summary>
    /// Manager Override endpoint for instant PIN authorization.
    /// </summary>
    public async Task<ManagerOverrideResponse> AuthorizeManagerOverrideAsync(ManagerOverrideRequest request)
    {
        var manager = await ValidateStaffPinAsync(request.ManagerPin);
        if (manager == null)
        {
            return new ManagerOverrideResponse
            {
                Success = false,
                ErrorCode = "ERR_INVALID_MANAGER_PIN",
                ErrorMessage = "رمز المشرف غير صحيح أو غير مصرح له بالاعتماد"
            };
        }

        // Check product margin constraints
        var product = await _context.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.ProductId);
        if (product != null)
        {
            var inputError = GetLinePricingInputError(
                product.SellingPrice, null, false, request.DiscountType, request.DiscountValue);
            if (inputError != null)
            {
                return new ManagerOverrideResponse
                {
                    Success = false,
                    ErrorCode = inputError,
                    ErrorMessage = inputError == ErrorCodeLineDiscountExceedsPrice
                        ? "الخصم أكبر من سعر المادة."
                        : "قيمة الخصم أو نوعه غير صالح."
                };
            }

            var (_, discountPercent, proposedUnitPrice) = CalculateDiscount(
                product.SellingPrice, request.DiscountType, request.DiscountValue);

            var costFloor = product.CostPrice + product.MinProfitMargin;
            var minSellingFloor = product.MinSellingPrice > 0 ? product.MinSellingPrice : 0m;
            var effectiveFloor = Math.Max(costFloor, minSellingFloor);

            if (manager.Role == StaffRole.Supervisor)
            {
                if (discountPercent > 15.0m || proposedUnitPrice < effectiveFloor)
                {
                    return new ManagerOverrideResponse
                    {
                        Success = false,
                        ErrorCode = ErrorCodeLimitExceeded,
                        ErrorMessage = GenericExceededMessageAr // Safe generic message
                    };
                }
            }
        }

        var approvalToken = $"OVR-{Guid.NewGuid():N}";

        if (_auditLogService != null)
        {
            await _auditLogService.LogAndSaveAsync(
                action: "POS_PRICE_OVERRIDE",
                entityName: "products",
                entityId: request.ProductId.ToString(),
                oldValues: new { OriginalPrice = product?.SellingPrice },
                newValues: new
                {
                    DiscountType = request.DiscountType,
                    DiscountValue = request.DiscountValue,
                    ApprovedByManagerId = manager.StaffCode,
                    ApprovedByManagerName = manager.FullName,
                    ApprovalToken = approvalToken
                },
                userIdOverride: manager.StaffCode,
                usernameOverride: manager.FullName);
        }

        return new ManagerOverrideResponse
        {
            Success = true,
            ApprovalToken = approvalToken,
            ManagerId = manager.StaffCode,
            ManagerName = manager.FullName
        };
    }

    /// <summary>
    /// Executes the POS Invoice transaction with atomic stock deduction and
    /// automatic recording of all discounts in the Discount Audit Trail.
    /// </summary>
    public async Task<PosInvoiceResponse> CreatePosInvoiceAsync(CreatePosInvoiceRequest request)
    {
        if (request.WarehouseId == Guid.Empty)
        {
            throw new ApplicationException("يجب ربط نقطة البيع بمستودع محدد (WarehouseId) لسحب البضاعة وخصمها.");
        }

        var warehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId && w.IsActive);
        if (warehouse == null)
        {
            throw new ApplicationException("INVALID_WAREHOUSE: المستودع المحدد غير موجود أو تم تعطيله. يرجى اختيار مستودع نشط.");
        }

        if (request.Items == null || !request.Items.Any())
        {
            throw new ApplicationException("لا يمكن إتمام البيع: سلة المواد فارغة.");
        }

        Guid? resolvedBranchId = request.BranchId ?? warehouse.BranchId;
        if (_branchContextService != null)
        {
            var branchAccess = await _branchContextService.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: true);
            if (!branchAccess.Success)
            {
                if (branchAccess.HttpStatusCode == StatusCodes.Status403Forbidden &&
                    string.Equals(branchAccess.ErrorCode, "ERR_BRANCH_ACCESS_DENIED", StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED");
                }
                throw new ApplicationException(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED");
            }
            resolvedBranchId = branchAccess.EffectiveBranchId ?? resolvedBranchId;
        }

        if (!resolvedBranchId.HasValue || resolvedBranchId.Value == Guid.Empty)
        {
            throw new ApplicationException("ERR_BRANCH_REQUIRED");
        }

        bool isPosSource = request.Source == InvoiceSource.POS;

        // Payment method and its treasury account are checked before anything is opened,
        // locked or written. COD is a delivery collection, not a POS payment.
        var saleTenantId = warehouse.TenantId
            ?? throw new PaymentAccountException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
        request.PaymentMethod = await _paymentAccountResolver.NormalizeAndAuthorizeAsync(
            request.PaymentMethod, saleTenantId, allowCod: !isPosSource);
        if (SalePaymentMethods.TreasuryMethods.Contains(request.PaymentMethod))
        {
            await _paymentAccountResolver.EnsureConfiguredAsync(saleTenantId, resolvedBranchId.Value, request.PaymentMethod);
        }
        else if (request.PaymentMethod == SalePaymentMethods.Installment && (request.InstallmentPlan?.DownPayment ?? 0m) > 0m)
        {
            await _paymentAccountResolver.EnsureConfiguredAsync(saleTenantId, resolvedBranchId.Value, SalePaymentMethods.Cash);
        }

        if (isPosSource && _shiftAutomationService != null && warehouse.TenantId.HasValue && warehouse.TenantId.Value != Guid.Empty)
        {
            var shiftRes = await _shiftAutomationService.EnsureActiveShiftForPosCheckoutAsync(
                warehouse.TenantId.Value,
                branchId: resolvedBranchId,
                requestedShiftId: request.ShiftId,
                actorId: request.CashierId,
                actorName: request.CashierName);

            if (!shiftRes.Success || shiftRes.Data == null)
            {
                throw new ApplicationException(shiftRes.ErrorCode ?? "ERR_NO_ACTIVE_SHIFT");
            }

            request.ShiftId = shiftRes.Data.ShiftCode;
        }
        else if (string.IsNullOrWhiteSpace(request.ShiftId))
        {
            throw new ApplicationException("ERR_NO_ACTIVE_SHIFT");
        }

        var methodNormUpper = request.PaymentMethod;
        bool isCreditSale = methodNormUpper is SalePaymentMethods.Credit or SalePaymentMethods.Installment;

        bool isWarehouseDispatch = IsWarehouseDispatchRequest(request);
        bool deferStockForDispatchQueue = isWarehouseDispatch;
        var fulfillmentWarehouseId = (isWarehouseDispatch && request.TargetWarehouseId.HasValue && request.TargetWarehouseId.Value != Guid.Empty)
            ? request.TargetWarehouseId.Value
            : request.WarehouseId;

        ERP.Warehouse.Api.Models.Warehouse fulfillmentWarehouse = warehouse;
        if (fulfillmentWarehouseId != warehouse.Id)
        {
            var targetWh = await _context.Warehouses
                .FirstOrDefaultAsync(w => w.Id == fulfillmentWarehouseId && w.IsActive);
            if (targetWh == null)
            {
                throw new ApplicationException("INVALID_WAREHOUSE: المستودع المحدد غير موجود أو تم تعطيله. يرجى اختيار مستودع نشط.");
            }
            fulfillmentWarehouse = targetWh;
        }

        if (_branchContextService != null && warehouse.TenantId.HasValue && warehouse.TenantId.Value != Guid.Empty)
        {
            var explicitWhRestriction = await _branchContextService.GetExplicitUserWarehouseRestrictionAsync(warehouse.TenantId.Value);
            var scope = await _branchContextService.ResolveAccessibleWarehousesAsync(warehouse.TenantId.Value, resolvedBranchId.Value);

            if (explicitWhRestriction != null)
            {
                if (!explicitWhRestriction.Contains(warehouse.Id) || !explicitWhRestriction.Contains(fulfillmentWarehouseId))
                {
                    throw new UnauthorizedAccessException("ERR_WAREHOUSE_ACCESS_DENIED");
                }
            }
            else
            {
                bool isRealWhTarget = !fulfillmentWarehouse.IsStoreInternal &&
                    fulfillmentWarehouse.LocationType != WarehouseLocationType.StoreInternal &&
                    fulfillmentWarehouse.TenantId == warehouse.TenantId;

                if (!scope.AccessibleWarehouseIds.Contains(warehouse.Id) &&
                    !(isWarehouseDispatch && !warehouse.IsStoreInternal && warehouse.TenantId == fulfillmentWarehouse.TenantId))
                {
                    throw new UnauthorizedAccessException("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH");
                }

                if (!scope.AccessibleWarehouseIds.Contains(fulfillmentWarehouseId) &&
                    !((isWarehouseDispatch || !isPosSource) && isRealWhTarget))
                {
                    throw new UnauthorizedAccessException("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH");
                }

                if (isPosSource &&
                    !isWarehouseDispatch &&
                    scope.InternalWarehouseId.HasValue &&
                    fulfillmentWarehouseId != scope.InternalWarehouseId.Value &&
                    !scope.AllowLinkedWarehouseSales)
                {
                    throw new ApplicationException("ERR_LINKED_WAREHOUSE_SALES_DISABLED");
                }
            }
        }

        // Pre-resolve physical stock demand (expanding bundles into their physical components and aggregating shared items)
        var requestedIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var catalogProducts = await _context.Products
            .Include(p => p.BundleComponents)
                .ThenInclude(bc => bc.ComponentProduct)
            .Include(p => p.QuantityTiers)
            .Where(p => requestedIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        var aggregatedPhysicalDemand = new Dictionary<Guid, (string Name, string Sku, int RequiredQty)>();

        foreach (var itemReq in request.Items)
        {
            if (itemReq.Quantity <= 0)
            {
                throw new ApplicationException("ERR_INVALID_QUANTITY: يجب أن تكون الكمية المطلوبة أكبر من صفر.");
            }
            if (!catalogProducts.TryGetValue(itemReq.ProductId, out var product))
            {
                throw new ApplicationException($"المنتج برقم ({itemReq.ProductId}) غير متوفر في الدليل.");
            }

            if (product.IsBundle)
            {
                if (product.BundleComponents.Count == 0)
                {
                    throw new ApplicationException($"ERR_INSUFFICIENT_STOCK: حزمة المنتجات ({product.Name}) لا تحتوي على مكونات صالحة.");
                }

                foreach (var comp in product.BundleComponents)
                {
                    var reqCompQty = (int)Math.Ceiling(comp.Quantity * itemReq.Quantity);
                    var compName = comp.ComponentProduct?.Name ?? comp.ComponentProductId.ToString();
                    var compSku = comp.ComponentProduct?.Sku ?? "";

                    if (aggregatedPhysicalDemand.TryGetValue(comp.ComponentProductId, out var existing))
                    {
                        aggregatedPhysicalDemand[comp.ComponentProductId] = (existing.Name, existing.Sku, existing.RequiredQty + reqCompQty);
                    }
                    else
                    {
                        aggregatedPhysicalDemand[comp.ComponentProductId] = (compName, compSku, reqCompQty);
                    }
                }
            }
            else
            {
                if (aggregatedPhysicalDemand.TryGetValue(product.Id, out var existing))
                {
                    aggregatedPhysicalDemand[product.Id] = (existing.Name, existing.Sku, existing.RequiredQty + itemReq.Quantity);
                }
                else
                {
                    aggregatedPhysicalDemand[product.Id] = (product.Name, product.Sku, itemReq.Quantity);
                }
            }
        }

        // Acquire Redis distributed stock locks (sorted by ProductId to avoid deadlocks)
        var acquiredLocks = new List<(string Key, string Token)>();
        if (_redisDb != null)
        {
            foreach (var physId in aggregatedPhysicalDemand.Keys.OrderBy(id => id))
            {
                var lockKey = $"zilox:stock-lock:{fulfillmentWarehouseId}:{physId}";
                var lockToken = Guid.NewGuid().ToString("N");
                bool locked = false;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    if (await _redisDb.LockTakeAsync(lockKey, lockToken, TimeSpan.FromSeconds(15)))
                    {
                        locked = true;
                        acquiredLocks.Add((lockKey, lockToken));
                        break;
                    }
                    await Task.Delay(50);
                }
                if (!locked)
                {
                    foreach (var (k, t) in acquiredLocks)
                    {
                        try { await _redisDb.LockReleaseAsync(k, t); } catch { }
                    }
                    throw new ApplicationException("ERR_INSUFFICIENT_STOCK: تعذر قفل المخزون مؤقتاً بسبب تزامن الطلبات، يرجى المحاولة مرة أخرى.");
                }
            }
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // 1. Pre-flight Strict Stock Verification with Row-Level Lock (FOR UPDATE, sorted by ProductId to avoid deadlocks)
            foreach (var kvp in aggregatedPhysicalDemand.OrderBy(k => k.Key))
            {
                var physProductId = kvp.Key;
                var (physName, physSku, totalRequiredQty) = kvp.Value;

                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                        WHERE warehouse_id = {fulfillmentWarehouseId} AND product_id = {physProductId}
                        FOR UPDATE")
                    .FirstOrDefaultAsync();

                var availableQty = stock != null ? (stock.Quantity - stock.ReservedQuantity) : 0;
                if (stock == null || availableQty < totalRequiredQty)
                {
                    var skuLabel = string.IsNullOrWhiteSpace(physSku) ? "" : $" - {physSku}";
                    throw new ApplicationException($"ERR_INSUFFICIENT_STOCK: رصيد الصنف ({physName}{skuLabel}) غير كافٍ في مستودع ({fulfillmentWarehouse.Name}). الرصيد المتاح فعلياً للتجهيز: {availableQty}، بينما الكمية المطلوبة: {totalRequiredQty}.");
                }
            }

            var sequenceTenantId = fulfillmentWarehouse.TenantId ?? warehouse.TenantId ?? _context.CurrentTenantId
                ?? throw new ApplicationException("ERR_TENANT_REQUIRED");
            var invoiceNumber = await _sequenceGenerator.NextCodeAsync(sequenceTenantId, SequenceEntityType.Invoice);

            var tenantMeta = await _context.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.Id == sequenceTenantId)
                .Select(t => new { t.IsTaxEnabled, t.TaxRate, t.Features })
                .FirstOrDefaultAsync();

            var branchDisplayName = resolvedBranchId.HasValue
                ? await _context.Branches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(b => b.Id == resolvedBranchId.Value)
                    .Select(b => b.Name)
                    .FirstOrDefaultAsync()
                : null;

            bool shouldGeneratePrepNumber = isWarehouseDispatch || (tenantMeta?.Features?.EnablePrepSlipPrint == true);
            int? dailyPrepNumber = null;
            if (shouldGeneratePrepNumber)
            {
                var seqBranchId = resolvedBranchId ?? warehouse.OwnerBranchId ?? warehouse.BranchId ?? fulfillmentWarehouseId;
                dailyPrepNumber = await AllocateDailyPrepNumberInTransactionAsync(sequenceTenantId, seqBranchId);
            }

            var salesInvoice = new SalesInvoice
            {
                InvoiceNumber = invoiceNumber,
                BranchId = resolvedBranchId,
                WarehouseId = fulfillmentWarehouseId,
                DispenseMode = isWarehouseDispatch ? "WAREHOUSE_DISPATCH" : "IN_STORE",
                FulfillmentStatus = deferStockForDispatchQueue ? "PENDING_DISPATCH" : "FULFILLED",
                CashierId = request.CashierId,
                CashierName = request.CashierName,
                ShiftId = request.ShiftId.Trim(),
                Source = isPosSource ? nameof(InvoiceSource.POS) : nameof(InvoiceSource.StandardInvoice),
                PaymentMethod = request.PaymentMethod,
                PaymentStatus = isCreditSale || methodNormUpper == SalePaymentMethods.Cod ? "UNPAID" : "PAID",
                DailyPrepNumber = dailyPrepNumber,
                PrepNotes = string.IsNullOrWhiteSpace(request.PrepNotes) ? null : request.PrepNotes.Trim(),
                CreatedBy = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName.Trim() : (string.IsNullOrWhiteSpace(request.CashierId) ? "System" : request.CashierId),
                CreatedAt = DateTime.UtcNow
            };

            var stockMovement = new StockMovement
            {
                MovementNumber = $"MOV-{invoiceNumber}",
                BranchId = resolvedBranchId,
                MovementType = isPosSource ? "POS Sale" : "Sales Invoice",
                FromWarehouseId = fulfillmentWarehouseId,
                ToWarehouseId = null,
                ReferenceType = isPosSource ? "POS_SALE" : "SALES_INVOICE",
                ReferenceNumber = invoiceNumber,
                Notes = isPosSource
                    ? $"خروج مبيعات كاشير POS - فاتورة {invoiceNumber} من مستودع {fulfillmentWarehouse.Name}"
                    : $"صرف مخزني لفاتورة مبيعات {invoiceNumber} من مستودع {fulfillmentWarehouse.Name}",
                CreatedBy = request.CashierName ?? request.CashierId,
                MovementDate = DateTime.UtcNow,
                Items = new List<StockMovementItem>()
            };

            decimal calculatedSubtotal = 0;
            decimal calculatedTotalDiscount = 0;
            decimal calculatedLineProfits = 0;
            int discountedCount = 0;
            int overriddenCount = 0;

            var invoiceItems = new List<SalesInvoiceItem>();
            var invoiceTierFlags = new List<bool>();
            var invoiceSerialLists = new List<List<string>>();
            var invoiceShelfLocations = new List<string?>();
            var invoiceBatchPlans = new List<BatchAllocationPlanResult?>();
            var userPrincipal = _httpContextAccessor?.HttpContext?.User;
            bool callerHasExpiredOverridePermission = HasExpiredSaleOverridePermission(userPrincipal);
            var batchDocType = deferStockForDispatchQueue
                ? BatchAllocationDocumentTypes.DispatchOrder
                : (isPosSource ? BatchAllocationDocumentTypes.PosSale : BatchAllocationDocumentTypes.SalesInvoice);
            var soldSerialsToUpdate = new List<(ProductSerial Serial, SalesInvoiceItem Item, Product Product, decimal FinalUnitPrice)>();
            var seenInvoiceSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var auditLogs = new List<DiscountAuditLog>();
            var manualOverrideAuditItems = new List<(
                string ItemName,
                decimal OriginalPrice,
                decimal CustomPrice,
                int Qty,
                string Sku)>();
            var dispatchItemsSnapshot = new List<object>();

            foreach (var itemReq in request.Items)
            {
                var product = await _context.Products
                    .Include(p => p.QuantityTiers)
                    .Include(p => p.BundleComponents)
                    .ThenInclude(bc => bc.ComponentProduct)
                    .FirstAsync(p => p.Id == itemReq.ProductId);

                var itemSerials = (itemReq.SerialNumbers ?? new List<string>())
                    .Concat(string.IsNullOrWhiteSpace(itemReq.SerialNumber) ? Array.Empty<string>() : new[] { itemReq.SerialNumber! })
                    .Where(sn => !string.IsNullOrWhiteSpace(sn))
                    .Select(sn => sn.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var sn in itemSerials)
                {
                    if (!seenInvoiceSerials.Add(sn))
                    {
                        throw new ApplicationException($"ERR_SERIAL_NOT_AVAILABLE_FOR_SALE: الرقم التسلسلي ({sn}) مكرر ضمن الفاتورة.");
                    }
                }

                string? primaryShelfLocation = null;

                // Weighted-average costing: the cost of goods sold is the product's current average
                // (a bundle costs the sum of its components' averages). Expiry batches decide which
                // units leave (FEFO) but not what they cost.
                decimal resolvedLineUnitCost = (product.IsBundle && product.BundleComponents.Count > 0)
                    ? WeightedAverageCost.Round(product.BundleComponents.Sum(bc => (bc.ComponentProduct?.CostPrice ?? 0m) * bc.Quantity))
                    : product.CostPrice;

                BatchAllocationPlanResult? lineBatchPlan = null;
                var lineId = Guid.NewGuid();
                var actorForBatch = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName.Trim() : request.CashierId;

                if (product.IsBundle && product.BundleComponents.Count > 0)
                {
                    foreach (var comp in product.BundleComponents)
                    {
                        var requiredCompQty = (int)Math.Ceiling(comp.Quantity * itemReq.Quantity);
                        var compStock = await _context.WarehouseStocks
                            .FirstAsync(ws => ws.WarehouseId == fulfillmentWarehouseId && ws.ProductId == comp.ComponentProductId);

                        BatchAllocationPlanResult? compBatchPlan = null;
                        if (_batchService != null && comp.ComponentProduct != null && comp.ComponentProduct.HasExpiryDate)
                        {
                            compBatchPlan = await _batchService.AllocateBatchesInTransactionAsync(
                                sequenceTenantId,
                                fulfillmentWarehouseId,
                                comp.ComponentProduct,
                                requiredCompQty,
                                batchDocType,
                                salesInvoice.Id,
                                lineId,
                                null,
                                null,
                                deferStockForDispatchQueue,
                                itemReq.AllowExpiredSaleOverride,
                                callerHasExpiredOverridePermission,
                                actorForBatch);
                        }

                        if (deferStockForDispatchQueue)
                        {
                            compStock.ReservedQuantity += requiredCompQty;
                        }
                        else
                        {
                            var compUnitCost = comp.ComponentProduct?.CostPrice ?? 0m;
                            compStock.Quantity -= requiredCompQty;

                            if (compBatchPlan != null && compBatchPlan.Allocations.Count > 0)
                            {
                                foreach (var alloc in compBatchPlan.Allocations)
                                {
                                    stockMovement.Items.Add(new StockMovementItem
                                    {
                                        ProductId = comp.ComponentProductId,
                                        BatchId = alloc.BatchId,
                                        Quantity = (int)Math.Round(alloc.Quantity, MidpointRounding.AwayFromZero),
                                        UnitCost = compUnitCost
                                    });
                                }
                            }
                            else
                            {
                                stockMovement.Items.Add(new StockMovementItem
                                {
                                    ProductId = comp.ComponentProductId,
                                    Quantity = requiredCompQty,
                                    UnitCost = compUnitCost
                                });
                            }
                        }
                        compStock.LastCountedAt = DateTime.UtcNow;

                        if (deferStockForDispatchQueue)
                        {
                            dispatchItemsSnapshot.Add(new
                            {
                                productId = comp.ComponentProductId,
                                productName = $"{comp.ComponentProduct?.Name ?? ""} ({product.Name})",
                                sku = comp.ComponentProduct?.Sku ?? "",
                                quantity = requiredCompQty,
                                shelfLocation = compStock.ShelfLocation ?? "A-01",
                                batchAllocations = compBatchPlan?.Allocations.Select(a => new
                                {
                                    batchId = a.BatchId,
                                    batchNumber = a.BatchNumber,
                                    expiryDate = a.ExpiryDate.ToString("yyyy-MM-dd"),
                                    quantity = a.Quantity,
                                    daysRemaining = a.DaysRemaining
                                })
                            });
                        }
                    }
                }
                else
                {
                    var stock = await _context.WarehouseStocks
                        .FirstAsync(ws => ws.WarehouseId == fulfillmentWarehouseId && ws.ProductId == itemReq.ProductId);

                    primaryShelfLocation = string.IsNullOrWhiteSpace(stock.ShelfLocation) ? null : stock.ShelfLocation.Trim();

                    if (_batchService != null && product.HasExpiryDate)
                    {
                        lineBatchPlan = await _batchService.AllocateBatchesInTransactionAsync(
                            sequenceTenantId,
                            fulfillmentWarehouseId,
                            product,
                            itemReq.Quantity,
                            batchDocType,
                            salesInvoice.Id,
                            lineId,
                            itemReq.BatchId,
                            itemReq.BatchCode,
                            deferStockForDispatchQueue,
                            itemReq.AllowExpiredSaleOverride,
                            callerHasExpiredOverridePermission,
                            actorForBatch);
                    }

                    if (deferStockForDispatchQueue)
                    {
                        // Reserve stock to prevent overselling while keeper picks items
                        stock.ReservedQuantity += itemReq.Quantity;
                    }
                    else
                    {
                        // Immediate storefront sale: deduct stock at the current average cost
                        stock.Quantity -= itemReq.Quantity;

                        if (lineBatchPlan != null && lineBatchPlan.Allocations.Count > 0)
                        {
                            foreach (var alloc in lineBatchPlan.Allocations)
                            {
                                stockMovement.Items.Add(new StockMovementItem
                                {
                                    ProductId = product.Id,
                                    BatchId = alloc.BatchId,
                                    Quantity = (int)Math.Round(alloc.Quantity, MidpointRounding.AwayFromZero),
                                    UnitCost = resolvedLineUnitCost
                                });
                            }
                        }
                        else
                        {
                            stockMovement.Items.Add(new StockMovementItem
                            {
                                ProductId = product.Id,
                                Quantity = itemReq.Quantity,
                                UnitCost = resolvedLineUnitCost
                            });
                        }
                    }
                    stock.LastCountedAt = DateTime.UtcNow;
                }

                // Automatic Quantity Tier Resolution
                decimal catalogSalePrice = product.SellingPrice;
                var matchedTier = MatchActiveQuantityTier(product, itemReq.Quantity);

                decimal resolvedUnitBasePrice = matchedTier != null ? matchedTier.UnitPrice : catalogSalePrice;

                string effectiveDiscountType = itemReq.DiscountType;
                decimal effectiveDiscountValue = itemReq.DiscountValue;
                if (lineBatchPlan?.EffectiveClearanceDiscountPercent is > 0m &&
                    !itemReq.UnitPrice.HasValue &&
                    (string.Equals(itemReq.DiscountType, "NONE", StringComparison.OrdinalIgnoreCase) || itemReq.DiscountValue == 0m))
                {
                    effectiveDiscountType = "PERCENT";
                    effectiveDiscountValue = lineBatchPlan.EffectiveClearanceDiscountPercent.Value;
                }

                decimal discountAmountPerUnit;
                decimal discountPercent;
                decimal finalUnitPrice;

                bool hasManualOverrideSource = string.Equals(itemReq.PricingSource, "manual_override", StringComparison.OrdinalIgnoreCase);
                bool isExplicitUnitPrice = itemReq.UnitPrice.HasValue &&
                    (hasManualOverrideSource ||
                     string.Equals(effectiveDiscountType, "NONE", StringComparison.OrdinalIgnoreCase) ||
                     effectiveDiscountValue == 0);

                var lineInputError = GetLinePricingInputError(
                    resolvedUnitBasePrice, itemReq.UnitPrice, isExplicitUnitPrice, effectiveDiscountType, effectiveDiscountValue);
                if (lineInputError != null)
                {
                    throw new ApplicationException(lineInputError == ErrorCodeLineDiscountExceedsPrice
                        ? $"{lineInputError}: الخصم على المادة {product.Name} أكبر من سعرها."
                        : lineInputError == ErrorCodeInvalidUnitPrice
                        ? $"{lineInputError}: سعر المادة {product.Name} لا يمكن أن يكون سالباً."
                        : $"{lineInputError}: قيمة الخصم أو نوعه غير صالح للمادة {product.Name}.");
                }

                if (isExplicitUnitPrice)
                {
                    finalUnitPrice = itemReq.UnitPrice!.Value;
                    // A price above the base price is a markup, not a discount.
                    discountAmountPerUnit = finalUnitPrice < resolvedUnitBasePrice ? resolvedUnitBasePrice - finalUnitPrice : 0m;
                    discountPercent = resolvedUnitBasePrice > 0 ? (discountAmountPerUnit / resolvedUnitBasePrice) * 100m : 0m;
                }
                else
                {
                    (discountAmountPerUnit, discountPercent, finalUnitPrice) = CalculateDiscount(
                        resolvedUnitBasePrice, effectiveDiscountType, effectiveDiscountValue);
                    if (finalUnitPrice < 0m)
                    {
                        throw new ApplicationException($"{ErrorCodeLineDiscountExceedsPrice}: الخصم على المادة {product.Name} أكبر من سعرها.");
                    }
                }

                var costFloor = resolvedLineUnitCost + product.MinProfitMargin;
                var effectiveFloor = Math.Max(costFloor, product.MinSellingPrice);

                // Official Volume Pricing Tiers & Owner-Approved Batch Clearance Promos are exempt from single-unit floor blocks
                bool isBatchClearancePromo = lineBatchPlan?.EffectiveClearanceDiscountPercent is > 0m
                    && string.Equals(effectiveDiscountType, "PERCENT", StringComparison.OrdinalIgnoreCase)
                    && effectiveDiscountValue == lineBatchPlan.EffectiveClearanceDiscountPercent.Value
                    && !hasManualOverrideSource;

                bool isOfficialVolumeTier = matchedTier != null
                    && finalUnitPrice == matchedTier.UnitPrice
                    && !hasManualOverrideSource
                    && (string.Equals(effectiveDiscountType, "NONE", StringComparison.OrdinalIgnoreCase) || effectiveDiscountValue == 0m);

                bool wasOverride = false;
                string? approvedManagerId = null;

                if (!isOfficialVolumeTier && !isBatchClearancePromo && (discountAmountPerUnit > 0 || finalUnitPrice < resolvedUnitBasePrice))
                {
                    // Strict Floor Price Protection for manual cashier overrides/discounts
                    if (finalUnitPrice < effectiveFloor)
                    {
                        throw new ApplicationException($"ERR_DISCOUNT_LIMIT_EXCEEDED: {GenericExceededMessageAr}");
                    }
                }

                // Log every manual unit price override / custom bargaining price (UnitPrice != CatalogSalePrice and not an automatic volume tier)
                bool isManualPriceOverride = !isOfficialVolumeTier &&
                    (finalUnitPrice != catalogSalePrice || hasManualOverrideSource || discountAmountPerUnit > 0m);
                if (isManualPriceOverride)
                {
                    overriddenCount++;
                    wasOverride = hasManualOverrideSource || finalUnitPrice != resolvedUnitBasePrice;
                    manualOverrideAuditItems.Add((
                        product.Name,
                        catalogSalePrice,
                        finalUnitPrice,
                        itemReq.Quantity,
                        product.Sku));
                }

                // If item has an explicit manual cashier discount on top of resolved tier/base price
                if (!isOfficialVolumeTier && discountAmountPerUnit > 0)
                {
                    discountedCount++;

                    // Record in Discount Audit Log
                    auditLogs.Add(new DiscountAuditLog
                    {
                        InvoiceNumber = invoiceNumber,
                        ProductId = product.Id,
                        ProductSku = product.Sku,
                        ProductName = product.Name,
                        DiscountType = itemReq.DiscountType,
                        DiscountValue = itemReq.DiscountValue,
                        DiscountAmountMoney = discountAmountPerUnit * itemReq.Quantity,
                        OriginalRetailPrice = resolvedUnitBasePrice,
                        FinalSellingPrice = finalUnitPrice,
                        CashierId = request.CashierId,
                        CashierName = request.CashierName,
                        WasManagerOverride = false,
                        OverrideReason = itemReq.OverrideReason ?? "تفاوض ومكاسرة كاشير ضمن الحد الأدنى المسموح (Floor Price)",
                        CreatedAt = DateTime.UtcNow
                    });
                }

                var lineTotal = finalUnitPrice * itemReq.Quantity;
                decimal unitCostPrice = resolvedLineUnitCost;

                calculatedSubtotal += resolvedUnitBasePrice * itemReq.Quantity;
                calculatedTotalDiscount += discountAmountPerUnit * itemReq.Quantity;
                calculatedLineProfits += (finalUnitPrice - unitCostPrice) * itemReq.Quantity;

                invoiceTierFlags.Add(matchedTier != null);
                invoiceSerialLists.Add(itemSerials);
                invoiceShelfLocations.Add(primaryShelfLocation);
                invoiceBatchPlans.Add(lineBatchPlan);
                var invItem = new SalesInvoiceItem
                {
                    Id = lineId,
                    InvoiceId = salesInvoice.Id,
                    ProductId = product.Id,
                    SourceWarehouseId = fulfillmentWarehouseId,
                    Quantity = itemReq.Quantity,
                    OriginalPrice = resolvedUnitBasePrice,
                    DiscountType = effectiveDiscountType,
                    DiscountValue = effectiveDiscountValue,
                    DiscountAmount = discountAmountPerUnit,
                    UnitPrice = finalUnitPrice,
                    TotalPrice = lineTotal,
                    UnitCostPrice = unitCostPrice,
                    WasManagerOverride = wasOverride,
                    ApprovedByManagerId = approvedManagerId,
                    SerialNumbersJson = System.Text.Json.JsonSerializer.Serialize(itemSerials)
                };
                invoiceItems.Add(invItem);

                if (itemSerials.Count > 0)
                {
                    var lowerSerials = itemSerials.Select(sn => sn.ToLowerInvariant()).ToList();
                    var dbSerials = await _context.ProductSerials
                        .Where(ps => lowerSerials.Contains(ps.SerialNumber.ToLower()))
                        .ToListAsync();

                    foreach (var sn in itemSerials)
                    {
                        var matched = dbSerials.FirstOrDefault(ps => string.Equals(ps.SerialNumber, sn, StringComparison.OrdinalIgnoreCase));
                        if (matched == null || matched.ProductId != product.Id)
                        {
                            throw new ApplicationException($"ERR_SERIAL_NOT_FOUND: الرقم التسلسلي ({sn}) غير موجود لهذا الصنف.");
                        }
                        if (string.Equals(matched.Status, "Sold", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new ApplicationException($"ERR_SERIAL_ALREADY_SOLD: الرقم التسلسلي ({sn}) مباع مسبقاً.");
                        }
                        if (!string.Equals(matched.Status, "InStock", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new ApplicationException($"ERR_SERIAL_NOT_AVAILABLE_FOR_SALE: الرقم التسلسلي ({sn}) غير متاح للبيع حالياً ({matched.Status}).");
                        }

                        soldSerialsToUpdate.Add((matched, invItem, product, finalUnitPrice));
                    }
                }

                if (!(product.IsBundle && product.BundleComponents.Count > 0))
                {
                    dispatchItemsSnapshot.Add(new
                    {
                        productId = product.Id,
                        productName = product.Name,
                        sku = product.Sku,
                        quantity = itemReq.Quantity,
                        shelfLocation = primaryShelfLocation ?? "A-01",
                        batchAllocations = lineBatchPlan?.Allocations.Select(a => new
                        {
                            batchId = a.BatchId,
                            batchNumber = a.BatchNumber,
                            expiryDate = a.ExpiryDate.ToString("yyyy-MM-dd"),
                            quantity = a.Quantity,
                            daysRemaining = a.DaysRemaining
                        })
                    });
                }
            }

            // 1. Resolve Customer inside ACID Transaction (Walk-In / Existing / Auto-Create New)
            var resolvedCustomer = await ResolveCustomerEntityInTransactionAsync(request);
            salesInvoice.CustomerId = resolvedCustomer.Id;
            salesInvoice.CustomerName = resolvedCustomer.Name;

            var subtotalAfterItemDiscounts = calculatedSubtotal - calculatedTotalDiscount;
            if (subtotalAfterItemDiscounts < 0m)
            {
                throw new ApplicationException($"{ErrorCodeDiscountExceedsTotal}: مجموع خصومات المواد يتجاوز إجمالي الفاتورة.");
            }
            if (request.InvoiceDiscountAmount < 0m)
            {
                throw new ApplicationException("ERR_INVALID_DISCOUNT: قيمة الخصم على الفاتورة لا يمكن أن تكون سالبة.");
            }
            if (request.InvoiceDiscountAmount > subtotalAfterItemDiscounts)
            {
                throw new ApplicationException("ERR_DISCOUNT_EXCEEDS_TOTAL: قيمة الخصم على الفاتورة تتجاوز صافي الفاتورة.");
            }
            var invoiceLevelDiscount = request.InvoiceDiscountAmount;
            if (invoiceLevelDiscount > 0m && subtotalAfterItemDiscounts > 0m)
            {
                var invoiceDiscountPercent = (invoiceLevelDiscount / subtotalAfterItemDiscounts) * 100m;
                if (invoiceDiscountPercent > 10.0m)
                {
                    var approver = await ValidateStaffPinAsync(request.ManagerOverridePin ?? string.Empty);
                    if (approver == null || invoiceDiscountPercent > approver.MaxDiscountPercent)
                    {
                        throw new ApplicationException("ERR_DISCOUNT_REQUIRES_OVERRIDE: نسبة الخصم على الفاتورة تتجاوز حد الكاشير وتحتاج موافقة المشرف.");
                    }
                }
            }
            // Both terms were checked above: the invoice discount is not negative and does not exceed the net.
            var maxLoyaltyRedemptionCap = subtotalAfterItemDiscounts - invoiceLevelDiscount;
            var actorName = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName.Trim() : request.CashierId;

            // 2. Profit-Based Loyalty Points Redemption & Earning inside ACID Transaction
            var loyaltyResult = _loyaltyService != null
                ? await _loyaltyService.ApplyCheckoutLoyaltyInTransactionAsync(
                    resolvedCustomer,
                    salesInvoice,
                    calculatedLineProfits,
                    invoiceLevelDiscount,
                    maxRedeemableCurrencyCap: maxLoyaltyRedemptionCap,
                    requestedRedeemPoints: request.RedeemPoints,
                    actorName: actorName,
                    customerLoyaltyPin: request.CustomerLoyaltyPin,
                    applyPointsPolicy: request.ApplyPointsPolicy)
                : new CheckoutLoyaltyResult(0m, 0m, 0m, Math.Max(0m, calculatedLineProfits - invoiceLevelDiscount), resolvedCustomer.LoyaltyPointsBalance);

            salesInvoice.Subtotal = calculatedSubtotal;
            salesInvoice.DiscountAmount = calculatedTotalDiscount + invoiceLevelDiscount + loyaltyResult.LoyaltyDiscountAmount;
            var subtotalAfterDiscount = subtotalAfterItemDiscounts - invoiceLevelDiscount - loyaltyResult.LoyaltyDiscountAmount;
            if (subtotalAfterDiscount < 0m)
            {
                throw new ApplicationException($"{ErrorCodeDiscountExceedsTotal}: مجموع الخصومات ونقاط الولاء يتجاوز إجمالي الفاتورة.");
            }
            // The tax rate belongs to the selling tenant. It is not read through the customer:
            // the walk-in customer is shared by all tenants (no tenant), and reading through it
            // dropped the tax on every walk-in sale.
            var tenantTax = await _context.Tenants
                .AsNoTracking()
                .Where(t => t.Id == saleTenantId)
                .Select(t => new { t.IsTaxEnabled, t.TaxRate })
                .FirstOrDefaultAsync()
                ?? throw new PaymentAccountException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
            salesInvoice.TaxAmount = (tenantTax.IsTaxEnabled && tenantTax.TaxRate > 0m)
                ? Math.Round(subtotalAfterDiscount * (tenantTax.TaxRate / 100m), 2, MidpointRounding.AwayFromZero)
                : 0m;
            salesInvoice.TotalAmount = subtotalAfterDiscount + salesInvoice.TaxAmount;
            salesInvoice.LoyaltyPointsEarned = loyaltyResult.PointsEarned;
            salesInvoice.LoyaltyPointsRedeemed = loyaltyResult.PointsRedeemed;
            salesInvoice.LoyaltyDiscountAmount = loyaltyResult.LoyaltyDiscountAmount;
            salesInvoice.RealizedProfit = loyaltyResult.RealizedProfit;
            salesInvoice.Items = invoiceItems;

            // 3. Enforce Credit Limit, Debit Receivable Balance, & Route Treasury / Installments atomically
            var installmentContract = await RoutePosPaymentInTransactionAsync(request, salesInvoice, resolvedCustomer, saleTenantId);

            _context.SalesInvoices.Add(salesInvoice);

            foreach (var entry in soldSerialsToUpdate)
            {
                var warrantyMonths = entry.Product.WarrantyMonths > 0
                    ? entry.Product.WarrantyMonths
                    : Math.Max(0, entry.Serial.WarrantyMonths);

                entry.Serial.Status = "Sold";
                entry.Serial.SalesInvoiceId = salesInvoice.Id;
                entry.Serial.SalesInvoiceItemId = entry.Item.Id;
                entry.Serial.CustomerId = resolvedCustomer.Id;
                entry.Serial.CustomerName = resolvedCustomer.Name;
                entry.Serial.CustomerPhone = resolvedCustomer.Phone;
                entry.Serial.SoldDate = salesInvoice.CreatedAt;
                entry.Serial.SellingPrice = entry.FinalUnitPrice;
                entry.Serial.WarrantyMonths = warrantyMonths;
                entry.Serial.WarrantyStartDate = warrantyMonths > 0 ? salesInvoice.CreatedAt : null;
                entry.Serial.WarrantyEndDate = warrantyMonths > 0 ? salesInvoice.CreatedAt.AddMonths(warrantyMonths) : null;
                entry.Serial.UpdatedAt = DateTime.UtcNow;
            }

            WarehouseDispatchOrder? dispatchOrder = null;
            if (deferStockForDispatchQueue)
            {
                dispatchOrder = new WarehouseDispatchOrder
                {
                    TenantId = sequenceTenantId,
                    BranchId = resolvedBranchId ?? fulfillmentWarehouse.OwnerBranchId ?? fulfillmentWarehouse.BranchId,
                    InvoiceId = salesInvoice.Id,
                    InvoiceNumber = salesInvoice.InvoiceNumber,
                    WarehouseId = fulfillmentWarehouseId,
                    CustomerName = salesInvoice.CustomerName ?? "عميل نقدي",
                    CashierName = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName : request.CashierId,
                    ItemsSnapshot = System.Text.Json.JsonSerializer.Serialize(dispatchItemsSnapshot),
                    TotalQuantity = invoiceItems.Sum(i => i.Quantity),
                    Status = "PENDING",
                    Notes = !string.IsNullOrWhiteSpace(request.PrepNotes)
                        ? request.PrepNotes.Trim()
                        : (isPosSource ? "أمر تجهيز وتسليم مستودعي صادر من نقطة البيع" : "أمر تجهيز وتسليم مستودعي صادر من فاتورة مبيعات"),
                    CreatedAt = DateTime.UtcNow
                };
                _context.WarehouseDispatchOrders.Add(dispatchOrder);
            }
            else
            {
                _context.StockMovements.Add(stockMovement);
            }

            if (auditLogs.Any())
            {
                _context.DiscountAuditLogs.AddRange(auditLogs);
            }

            if (_auditLogService != null)
            {
                var auditTenantId = salesInvoice.TenantId ?? _context.CurrentTenantId;

                _auditLogService.QueueLog(
                    action: "POS_SALE",
                    entityName: "sales_invoices",
                    entityId: salesInvoice.InvoiceNumber,
                    oldValues: null,
                    newValues: new
                    {
                        invoiceNumber = salesInvoice.InvoiceNumber,
                        paymentMethod = salesInvoice.PaymentMethod,
                        totalAmount = salesInvoice.TotalAmount,
                        itemsCount = invoiceItems.Count,
                        customerName = salesInvoice.CustomerName,
                        loyaltyPointsEarned = salesInvoice.LoyaltyPointsEarned,
                        loyaltyPointsRedeemed = salesInvoice.LoyaltyPointsRedeemed,
                        shiftId = salesInvoice.ShiftId
                    },
                    tenantIdOverride: auditTenantId,
                    userIdOverride: request.CashierId,
                    usernameOverride: actorName);

                foreach (var ov in manualOverrideAuditItems)
                {
                    _auditLogService.QueueLog(
                        action: "POS_PRICE_OVERRIDE",
                        entityName: "sales_invoice_items",
                        entityId: salesInvoice.InvoiceNumber,
                        oldValues: new
                        {
                            itemName = ov.ItemName,
                            originalPrice = ov.OriginalPrice,
                            qty = ov.Qty
                        },
                        newValues: new
                        {
                            itemName = ov.ItemName,
                            customPrice = ov.CustomPrice,
                            qty = ov.Qty,
                            sku = ov.Sku
                        },
                        tenantIdOverride: auditTenantId,
                        userIdOverride: request.CashierId,
                        usernameOverride: actorName);
                }

                if (invoiceLevelDiscount > 0m || (salesInvoice.DiscountAmount > 0m && manualOverrideAuditItems.Count == 0))
                {
                    _auditLogService.QueueLog(
                        action: "POS_INVOICE_DISCOUNT",
                        entityName: "sales_invoices",
                        entityId: salesInvoice.InvoiceNumber,
                        oldValues: new
                        {
                            subtotal = calculatedSubtotal,
                            totalBeforeDiscount = subtotalAfterItemDiscounts,
                            itemsCount = invoiceItems.Count
                        },
                        newValues: new
                        {
                            invoiceDiscountAmount = invoiceLevelDiscount,
                            loyaltyDiscountAmount = loyaltyResult.LoyaltyDiscountAmount,
                            discountAmount = salesInvoice.DiscountAmount,
                            totalAfterDiscount = salesInvoice.TotalAmount,
                            shiftId = salesInvoice.ShiftId
                        },
                        tenantIdOverride: auditTenantId,
                        userIdOverride: request.CashierId,
                        usernameOverride: actorName);
                }
            }

            await _context.SaveChangesAsync();

            DeliveryShipment? createdShipment = null;
            if (request.Delivery != null && _deliveryService != null)
            {
                Guid.TryParse(request.CashierId, out var actorGuid);
                createdShipment = await _deliveryService.CreateShipmentForInvoiceInTransactionAsync(
                    salesInvoice,
                    invoiceItems,
                    request.Delivery,
                    salesInvoice.TenantId ?? sequenceTenantId,
                    actorGuid,
                    actorName,
                    CancellationToken.None);
                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();

            if (createdShipment != null && _deliveryService != null &&
                createdShipment.DeliveryMode == DeliveryModes.ExternalProvider &&
                createdShipment.ProviderId.HasValue)
            {
                await _deliveryService.DispatchExternalShipmentPostCommitAsync(createdShipment.Id);
            }

            if (_profitabilityCache != null && (salesInvoice.TenantId ?? sequenceTenantId) != Guid.Empty)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(salesInvoice.TenantId ?? sequenceTenantId);
            }

            if (_realtimePublisher != null)
            {
                var rtTenantId = salesInvoice.TenantId ?? sequenceTenantId;
                var invId = salesInvoice.Id.ToString();
                await _realtimePublisher.PublishTenantEventAsync(rtTenantId, RealtimeEventTypes.InventoryUpdated, invId);

                if (rtTenantId != Guid.Empty && !warehouse.IsStoreInternal && resolvedBranchId.HasValue)
                {
                    var linkedBranchIds = await _context.BranchWarehouseLinks
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(l => l.TenantId == rtTenantId && l.WarehouseId == fulfillmentWarehouseId)
                        .Select(l => l.BranchId)
                        .ToListAsync();
                    foreach (var bid in linkedBranchIds.Where(b => b != resolvedBranchId.Value).Distinct())
                    {
                        await _realtimePublisher.PublishBranchInventoryUpdatedAsync(rtTenantId, resolvedBranchId.Value, bid, invId);
                    }
                }
                await _realtimePublisher.PublishTenantEventAsync(rtTenantId, RealtimeEventTypes.InvoiceOrTreasuryUpdated, invId);
                if (dispatchOrder != null)
                {
                    await _realtimePublisher.PublishWarehouseAlertAsync(
                        rtTenantId,
                        RealtimeEventTypes.PrepOrderCreated,
                        fulfillmentWarehouseId,
                        dispatchOrder.Id.ToString(),
                        salesInvoice.InvoiceNumber,
                        dispatchOrder.TotalQuantity,
                        dispatchOrder.Notes);
                }
                if (salesInvoice.CustomerId.HasValue && (salesInvoice.LoyaltyPointsEarned > 0m || salesInvoice.LoyaltyPointsRedeemed > 0m))
                {
                    await _realtimePublisher.PublishTenantEventAsync(rtTenantId, RealtimeEventTypes.LoyaltyUpdated, salesInvoice.CustomerId.Value.ToString());
                    await _realtimePublisher.PublishLoyaltyCustomerEventAsync(rtTenantId, salesInvoice.CustomerId.Value, invId);
                }
            }

            return new PosInvoiceResponse
            {
                InvoiceId = salesInvoice.Id,
                InvoiceNumber = salesInvoice.InvoiceNumber,
                CustomerId = salesInvoice.CustomerId,
                CustomerName = salesInvoice.CustomerName,
                DispenseMode = salesInvoice.DispenseMode,
                FulfillmentStatus = salesInvoice.FulfillmentStatus,
                DispatchOrderId = dispatchOrder?.Id,
                ReceiptDispenseNotice = isWarehouseDispatch
                    ? "قيد التجهيز من المخزن - يرجى مراجعة أمين المخزن للاستلام"
                    : "مستلمة ومصروفة من المحل",
                Subtotal = salesInvoice.Subtotal,
                TaxAmount = salesInvoice.TaxAmount,
                DiscountAmount = salesInvoice.DiscountAmount,
                TotalAmount = salesInvoice.TotalAmount,
                PaymentMethod = salesInvoice.PaymentMethod,
                PaymentStatus = salesInvoice.PaymentStatus,
                ShiftId = salesInvoice.ShiftId,
                Source = isPosSource ? InvoiceSource.POS : InvoiceSource.StandardInvoice,
                TreasuryAccountId = salesInvoice.TreasuryAccountId,
                LoyaltyPointsEarned = salesInvoice.LoyaltyPointsEarned,
                LoyaltyPointsRedeemed = salesInvoice.LoyaltyPointsRedeemed,
                DeliveryShipmentId = createdShipment?.Id,
                DeliveryShipmentNumber = createdShipment?.ShipmentNumber,
                DeliveryTrackingNumber = createdShipment?.ExternalTrackingNumber,
                DeliveryStatus = createdShipment?.Status ?? salesInvoice.DeliveryStatus,
                LoyaltyDiscountAmount = salesInvoice.LoyaltyDiscountAmount,
                RealizedProfit = salesInvoice.RealizedProfit,
                CustomerLoyaltyPointsBalanceAfter = resolvedCustomer.LoyaltyPointsBalance,
                CreatedAt = salesInvoice.CreatedAt,
                DiscounterItemsCount = discountedCount,
                OverriddenItemsCount = overriddenCount,
                BranchId = salesInvoice.BranchId,
                BranchName = branchDisplayName,
                WarehouseId = fulfillmentWarehouseId,
                WarehouseName = fulfillmentWarehouse.Name,
                DailyPrepNumber = salesInvoice.DailyPrepNumber,
                DailyPrepNumberFormatted = salesInvoice.DailyPrepNumber.HasValue ? $"#{salesInvoice.DailyPrepNumber.Value:00}" : null,
                PrepNotes = salesInvoice.PrepNotes,
                InstallmentContract = installmentContract == null
                    ? null
                    : new PosInstallmentContractSummary(
                        installmentContract.Id,
                        installmentContract.ContractNumber,
                        installmentContract.DownPayment,
                        installmentContract.RemainingAmount,
                        installmentContract.InstallmentCount,
                        installmentContract.MonthlyAmount,
                        installmentContract.StartDate,
                        installmentContract.GuarantorName,
                        installmentContract.GuarantorPhone),
                Items = invoiceItems.Select((i, idx) => new PosInvoiceItemResponse
                {
                    ProductId = i.ProductId,
                    Sku = i.Product?.Sku,
                    ProductName = i.Product?.Name ?? string.Empty,
                    ShelfLocation = idx < invoiceShelfLocations.Count ? invoiceShelfLocations[idx] : null,
                    Quantity = i.Quantity,
                    OriginalPrice = i.OriginalPrice,
                    DiscountAmount = i.DiscountAmount,
                    UnitPrice = i.UnitPrice,
                    TotalPrice = i.TotalPrice,
                    IsQuantityTierApplied = idx < invoiceTierFlags.Count && invoiceTierFlags[idx],
                    WasManagerOverride = i.WasManagerOverride,
                    ApprovedByManagerId = i.ApprovedByManagerId,
                    SerialNumbers = idx < invoiceSerialLists.Count ? invoiceSerialLists[idx] : new List<string>(),
                    HasCriticalExpiryWarning = idx < invoiceBatchPlans.Count && (invoiceBatchPlans[idx]?.HasCriticalWarning ?? false),
                    MinDaysRemaining = idx < invoiceBatchPlans.Count ? invoiceBatchPlans[idx]?.MinDaysRemaining : null,
                    BatchAllocations = idx < invoiceBatchPlans.Count && invoiceBatchPlans[idx] != null
                        ? invoiceBatchPlans[idx]!.Allocations.Select(a => new AllocatedBatchDetailDto(
                            a.BatchId,
                            a.BatchNumber,
                            a.ExpiryDate,
                            a.Quantity,
                            a.ClearanceDiscountPercent,
                            a.ClearanceBundleTag,
                            a.AlertLevel,
                            a.DaysRemaining)).ToList()
                        : new List<AllocatedBatchDetailDto>()
                }).ToList()
            };
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to create POS invoice with discounts");
            throw;
        }
        finally
        {
            if (_redisDb != null && acquiredLocks.Count > 0)
            {
                foreach (var (k, t) in acquiredLocks)
                {
                    try { await _redisDb.LockReleaseAsync(k, t); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// Retrieves historical discount audit logs for managers and auditors.
    /// </summary>
    public async Task<IEnumerable<DiscountAuditLogDto>> GetDiscountAuditLogsAsync(
        string? invoiceNumber, DateTime? fromDate, DateTime? toDate)
    {
        var query = _context.DiscountAuditLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(invoiceNumber))
        {
            query = query.Where(l => l.InvoiceNumber.Contains(invoiceNumber.Trim()));
        }

        if (fromDate.HasValue)
        {
            query = query.Where(l => l.CreatedAt >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(l => l.CreatedAt <= toDate.Value);
        }

        return await query
            .OrderByDescending(l => l.CreatedAt)
            .Take(100)
            .Select(l => new DiscountAuditLogDto
            {
                Id = l.Id,
                InvoiceNumber = l.InvoiceNumber,
                ProductSku = l.ProductSku,
                ProductName = l.ProductName,
                DiscountType = l.DiscountType,
                DiscountValue = l.DiscountValue,
                DiscountAmountMoney = l.DiscountAmountMoney,
                OriginalRetailPrice = l.OriginalRetailPrice,
                FinalSellingPrice = l.FinalSellingPrice,
                CashierId = l.CashierId,
                CashierName = l.CashierName,
                WasManagerOverride = l.WasManagerOverride,
                ApprovedByManagerId = l.ApprovedByManagerId,
                ApprovedByManagerName = l.ApprovedByManagerName,
                OverrideReason = l.OverrideReason,
                CreatedAt = l.CreatedAt
            }).ToListAsync();
    }

    private static DateOnly ResolveTenantBusinessDate(DateTime utcNow)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Baghdad");
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz));
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                var tzWin = TimeZoneInfo.FindSystemTimeZoneById("Arabic Standard Time");
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, tzWin));
            }
            catch
            {
                return DateOnly.FromDateTime(utcNow.AddHours(3));
            }
        }
        catch (InvalidTimeZoneException)
        {
            return DateOnly.FromDateTime(utcNow.AddHours(3));
        }
    }

    private async Task<int> AllocateDailyPrepNumberInTransactionAsync(Guid tenantId, Guid branchId)
    {
        var nowUtc = DateTime.UtcNow;
        var businessDate = ResolveTenantBusinessDate(nowUtc);

        if (_context.Database.IsRelational())
        {
            var conn = _context.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
            {
                await conn.OpenAsync();
            }

            await using var cmd = conn.CreateCommand();
            if (_context.Database.CurrentTransaction != null)
            {
                cmd.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(_context.Database.CurrentTransaction);
            }

            cmd.CommandText = @"
                INSERT INTO branch_daily_prep_sequences (id, tenant_id, branch_id, business_date, last_number, updated_at_utc)
                VALUES (@id, @tenantId, @branchId, @businessDate, 1, @updatedAt)
                ON CONFLICT (tenant_id, branch_id, business_date)
                DO UPDATE SET
                    last_number = branch_daily_prep_sequences.last_number + 1,
                    updated_at_utc = EXCLUDED.updated_at_utc
                RETURNING last_number;";

            var pId = cmd.CreateParameter(); pId.ParameterName = "@id"; pId.Value = Guid.NewGuid(); cmd.Parameters.Add(pId);
            var pTenant = cmd.CreateParameter(); pTenant.ParameterName = "@tenantId"; pTenant.Value = tenantId; cmd.Parameters.Add(pTenant);
            var pBranch = cmd.CreateParameter(); pBranch.ParameterName = "@branchId"; pBranch.Value = branchId; cmd.Parameters.Add(pBranch);
            var pDate = cmd.CreateParameter(); pDate.ParameterName = "@businessDate"; pDate.Value = businessDate.ToDateTime(TimeOnly.MinValue); cmd.Parameters.Add(pDate);
            var pUpdated = cmd.CreateParameter(); pUpdated.ParameterName = "@updatedAt"; pUpdated.Value = nowUtc; cmd.Parameters.Add(pUpdated);

            var result = await cmd.ExecuteScalarAsync();
            return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
        }

        var existing = await _context.BranchDailyPrepSequences
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.BranchId == branchId && s.BusinessDate == businessDate);

        if (existing == null)
        {
            existing = new BranchDailyPrepSequence
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BranchId = branchId,
                BusinessDate = businessDate,
                LastNumber = 1,
                UpdatedAtUtc = nowUtc
            };
            _context.BranchDailyPrepSequences.Add(existing);
            return 1;
        }

        existing.LastNumber += 1;
        existing.UpdatedAtUtc = nowUtc;
        return existing.LastNumber;
    }

    /// <summary>
    /// Returns the error code for line pricing input that cannot be applied as sent, or null when it is valid.
    /// A negative unit price or discount value is always rejected. The discount type and value are checked
    /// against the base price only when they set the price, that is when no explicit unit price is used.
    /// </summary>
    public static string? GetLinePricingInputError(
        decimal unitBasePrice, decimal? unitPrice, bool usesExplicitUnitPrice, string? discountType, decimal discountValue)
    {
        if (unitPrice is < 0m)
        {
            return ErrorCodeInvalidUnitPrice;
        }
        if (discountValue < 0m)
        {
            return ErrorCodeInvalidDiscount;
        }
        if (usesExplicitUnitPrice)
        {
            return null;
        }
        if (string.Equals(discountType, "PERCENT", StringComparison.OrdinalIgnoreCase))
        {
            return discountValue > 100m ? ErrorCodeLineDiscountExceedsPrice : null;
        }
        if (string.Equals(discountType, "FIXED", StringComparison.OrdinalIgnoreCase))
        {
            return discountValue > unitBasePrice ? ErrorCodeLineDiscountExceedsPrice : null;
        }
        if (string.IsNullOrWhiteSpace(discountType) || string.Equals(discountType, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            return discountValue == 0m ? null : ErrorCodeInvalidDiscount;
        }
        return ErrorCodeInvalidDiscount;
    }

    // Helper: Compute discount amounts. The input must have passed GetLinePricingInputError.
    public static (decimal discountAmount, decimal discountPercent, decimal finalPrice) CalculateDiscount(
        decimal originalPrice, string discountType, decimal discountValue)
    {
        decimal amount = 0;
        decimal percent = 0;

        if (string.Equals(discountType, "PERCENT", StringComparison.OrdinalIgnoreCase))
        {
            percent = discountValue;
            amount = Math.Round(originalPrice * (percent / 100.0m), 2);
        }
        else if (string.Equals(discountType, "FIXED", StringComparison.OrdinalIgnoreCase))
        {
            amount = discountValue;
            percent = originalPrice > 0 ? Math.Round((amount / originalPrice) * 100.0m, 2) : 0m;
        }

        var finalUnitPrice = originalPrice - amount;
        return (amount, percent, finalUnitPrice);
    }

    // Helper: Validate Manager / Supervisor PIN
    private async Task<StaffUser?> ValidateStaffPinAsync(string pin)
    {
        if (string.IsNullOrWhiteSpace(pin)) return null;

        var cleanPin = pin.Trim();

        // 1. Check in database first
        var staffUsers = await _context.StaffUsers
            .Where(u => u.IsActive && (u.Role == StaffRole.Supervisor || u.Role == StaffRole.Admin))
            .ToListAsync();

        foreach (var user in staffUsers)
        {
            if (VerifyPin(cleanPin, user.PinHash))
            {
                return user;
            }
        }

        return null;
    }

    private static bool VerifyPin(string rawPin, string storedHash)
    {
        return PasswordHasher.Verify(rawPin, storedHash);
    }

    /// <summary>
    /// Retrieves dynamic categories for POS filter bar from database.
    /// Strictly zero-mock: returns empty array if no categories are registered.
    /// </summary>
    public async Task<IEnumerable<PosCategoryDto>> GetPosCategoriesAsync()
    {
        return await _context.Categories
            .AsNoTracking()
            .OrderByDescending(c => c.IsDefault)
            .ThenBy(c => c.Name)
            .Select(c => new PosCategoryDto
            {
                Id = c.Id,
                Name = c.Name,
                Code = c.Code,
                Description = c.Description,
                IsDefault = c.IsDefault
            })
            .ToListAsync();
    }

    public static bool IsWarehouseDispatchRequest(CreatePosInvoiceRequest? request)
    {
        if (request == null) return false;
        return string.Equals(request.DispenseMode?.Trim(), "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.FulfillmentMode?.Trim(), "WarehouseDispatch", StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.FulfillmentMode?.Trim(), "WAREHOUSE_DISPATCH", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Retrieves dispatch orders queue for warehouse keepers (PENDING, FULFILLED, or ALL).
    /// Also safely backfills any orphaned PENDING_DISPATCH sales invoices that lack a dispatch record.
    /// </summary>
    public async Task<IEnumerable<WarehouseDispatchOrderDto>> GetPendingDispatchOrdersAsync(Guid? warehouseId, string? status = null)
    {
        HashSet<Guid>? accessibleWhIds = null;
        if (_branchContextService != null)
        {
            var branchAccess = await _branchContextService.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
            if (!branchAccess.Success)
            {
                return Array.Empty<WarehouseDispatchOrderDto>();
            }
            var explicitWh = await _branchContextService.GetExplicitUserWarehouseRestrictionAsync(branchAccess.TenantId);
            if (explicitWh != null)
            {
                accessibleWhIds = explicitWh.ToHashSet();
            }
            else if (!branchAccess.AllBranchesAllowed || branchAccess.EffectiveBranchId.HasValue)
            {
                var scope = await _branchContextService.ResolveAccessibleWarehousesAsync(branchAccess.TenantId, branchAccess.EffectiveBranchId);
                accessibleWhIds = scope.AccessibleWarehouseIds;
            }

            if (accessibleWhIds != null && warehouseId.HasValue && warehouseId.Value != Guid.Empty && !accessibleWhIds.Contains(warehouseId.Value))
            {
                throw new ApplicationException("ERR_WAREHOUSE_ACCESS_DENIED: غير مصرح لك بالوصول إلى طلبات تجهيز هذا المستودع.");
            }

            // Repair any pending-dispatch sales invoices missing a corresponding WarehouseDispatchOrder row
            var orphanedInvoices = await _context.SalesInvoices
                .Include(si => si.Items)
                    .ThenInclude(it => it.Product)
                .Where(si => si.TenantId == branchAccess.TenantId
                    && si.Status != "CANCELLED"
                    && si.DispenseMode == "WAREHOUSE_DISPATCH"
                    && si.FulfillmentStatus == "PENDING_DISPATCH"
                    && !_context.WarehouseDispatchOrders.Any(o => o.InvoiceId == si.Id))
                .OrderByDescending(si => si.CreatedAt)
                .Take(25)
                .ToListAsync();

            if (orphanedInvoices.Count > 0)
            {
                foreach (var orphan in orphanedInvoices)
                {
                    var snapshot = orphan.Items.Select(it => new
                    {
                        productId = it.ProductId,
                        productName = it.Product?.Name ?? string.Empty,
                        sku = it.Product?.Sku ?? string.Empty,
                        quantity = it.Quantity,
                        shelfLocation = "A-01"
                    }).ToList();

                    _context.WarehouseDispatchOrders.Add(new WarehouseDispatchOrder
                    {
                        TenantId = orphan.TenantId,
                        BranchId = orphan.BranchId,
                        InvoiceId = orphan.Id,
                        InvoiceNumber = orphan.InvoiceNumber,
                        WarehouseId = orphan.WarehouseId,
                        CustomerName = orphan.CustomerName ?? "عميل نقدي",
                        CashierName = orphan.CashierName ?? orphan.CashierId,
                        ItemsSnapshot = System.Text.Json.JsonSerializer.Serialize(snapshot),
                        TotalQuantity = orphan.Items.Sum(i => i.Quantity),
                        Status = "PENDING",
                        Notes = orphan.PrepNotes ?? "أمر تجهيز مستودع",
                        CreatedAt = orphan.CreatedAt
                    });
                }

                await _context.SaveChangesAsync();
            }
        }

        var statusNorm = (status ?? "PENDING").Trim().ToUpperInvariant();
        var query = _context.WarehouseDispatchOrders
            .AsNoTracking()
            .Include(o => o.Warehouse)
            .AsQueryable();

        if (statusNorm == "PENDING")
        {
            query = query.Where(o => o.Status == "PENDING");
        }
        else if (statusNorm == "PREPARED")
        {
            query = query.Where(o => o.Status == "PREPARED");
        }
        else if (statusNorm == "FULFILLED")
        {
            query = query.Where(o => o.Status == "FULFILLED");
        }
        else if (statusNorm == "CANCELLED")
        {
            query = query.Where(o => o.Status == "CANCELLED");
        }
        else if (statusNorm == "ALL")
        {
            query = query.Where(o => o.Status == "PENDING" || o.Status == "PREPARED" || o.Status == "FULFILLED" || o.Status == "CANCELLED");
        }
        else
        {
            query = query.Where(o => o.Status == "PENDING");
        }

        if (accessibleWhIds != null)
        {
            query = query.Where(o => accessibleWhIds.Contains(o.WarehouseId));
        }

        if (warehouseId.HasValue && warehouseId.Value != Guid.Empty)
        {
            query = query.Where(o => o.WarehouseId == warehouseId.Value);
        }

        return await query
            .OrderByDescending(o => o.CreatedAt)
            .Take(200)
            .Select(o => new WarehouseDispatchOrderDto
            {
                Id = o.Id,
                InvoiceId = o.InvoiceId,
                InvoiceNumber = o.InvoiceNumber,
                WarehouseId = o.WarehouseId,
                WarehouseName = o.Warehouse != null ? o.Warehouse.Name : "المستودع الرئيسي",
                CustomerName = o.CustomerName,
                CashierName = o.CashierName,
                ItemsSnapshot = o.ItemsSnapshot,
                PreviousItemsSnapshot = o.PreviousItemsSnapshot,
                RevisionNumber = o.RevisionNumber,
                LastEditedAt = o.LastEditedAt,
                TotalQuantity = o.TotalQuantity,
                Status = o.Status,
                Notes = o.Notes,
                CreatedAt = o.CreatedAt,
                PreparedAt = o.PreparedAt,
                PreparedBy = o.PreparedBy,
                FulfilledAt = o.FulfilledAt,
                FulfilledBy = o.FulfilledBy,
                HandedOverAt = o.HandedOverAt,
                HandedOverBy = o.HandedOverBy,
                HandoverDriverId = o.HandoverDriverId,
                HandoverDriverName = o.HandoverDriverName,
                HandoverReference = o.HandoverReference,
                HandoverNotes = o.HandoverNotes,
                CancelledAt = o.CancelledAt,
                CancelledBy = o.CancelledBy,
                CancelReason = o.CancelReason
            })
            .ToListAsync();
    }

    public async Task<WarehouseDispatchOrderDto> MarkDispatchPreparedAsync(Guid dispatchOrderId, MarkDispatchPreparedRequest request)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var currentTenantId = _context.CurrentTenantId;
            var order = await _context.WarehouseDispatchOrders
                .FromSqlInterpolated($@"SELECT * FROM warehouse_dispatch_orders WHERE id = {dispatchOrderId} FOR UPDATE")
                .Include(o => o.Warehouse)
                .FirstOrDefaultAsync();

            if (order == null || (currentTenantId.HasValue && order.TenantId != currentTenantId.Value))
            {
                throw new ApplicationException($"ERR_DISPATCH_NOT_FOUND: أمر التجهيز برقم ({dispatchOrderId}) غير موجود بالنظام.");
            }

            if (order.Warehouse == null || !order.Warehouse.IsActive)
            {
                throw new ApplicationException("المستودع المحدد غير موجود أو تم تعطيله.");
            }

            if (_branchContextService != null)
            {
                var dispatchAccess = await _branchContextService.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
                if (!dispatchAccess.Success)
                {
                    throw new ApplicationException(dispatchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED");
                }
                if (!dispatchAccess.AllBranchesAllowed)
                {
                    var dispatchScope = await _branchContextService.ResolveAccessibleWarehousesAsync(dispatchAccess.TenantId, dispatchAccess.EffectiveBranchId);
                    if (!dispatchScope.AccessibleWarehouseIds.Contains(order.WarehouseId))
                    {
                        throw new ApplicationException("ERR_WAREHOUSE_ACCESS_DENIED: غير مصرح لك بتجهيز طلبات هذا المستودع.");
                    }
                }
            }

            if (order.Status == "CANCELLED")
            {
                throw new ApplicationException("ERR_DISPATCH_ORDER_CANCELLED: تم إلغاء هذا الطلب قبل التجهيز ولا يمكن تجهيزه.");
            }
            if (order.Status == "FULFILLED")
            {
                throw new ApplicationException("ERR_ALREADY_APPROVED: تم صرف وتسليم هذا الطلب مسبقاً.");
            }
            if (order.Status == "PREPARED")
            {
                throw new ApplicationException("ERR_ALREADY_PREPARED: هذا الطلب مجهز مسبقاً وبانتظار التسليم للسائق.");
            }

            var now = DateTime.UtcNow;
            var actor = !string.IsNullOrWhiteSpace(request.PreparedBy) ? request.PreparedBy.Trim() : "أمين المستودع";

            order.Status = "PREPARED";
            order.PreparedAt = now;
            order.PreparedBy = actor;
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                order.Notes = request.Notes.Trim();
            }

            var invoice = await _context.SalesInvoices.FirstOrDefaultAsync(i => i.Id == order.InvoiceId);
            if (invoice != null)
            {
                invoice.FulfillmentStatus = "PREPARED";
            }

            _auditLogService?.QueueLog(
                action: "PREP_ORDER_PREPARED",
                entityName: "warehouse_dispatch_orders",
                entityId: order.InvoiceNumber,
                oldValues: new { status = "PENDING" },
                newValues: new
                {
                    invoiceNumber = order.InvoiceNumber,
                    warehouseName = order.Warehouse.Name,
                    customerName = order.CustomerName,
                    preparedBy = order.PreparedBy,
                    preparedAt = order.PreparedAt,
                    status = order.Status,
                    notes = order.Notes
                },
                tenantIdOverride: order.TenantId ?? currentTenantId,
                userIdOverride: actor,
                usernameOverride: actor);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var dispTenantId = order.TenantId ?? currentTenantId;
            if (_realtimePublisher != null && dispTenantId.HasValue && dispTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishWarehouseAlertAsync(
                    dispTenantId.Value,
                    RealtimeEventTypes.PrepOrderPrepared,
                    order.WarehouseId,
                    order.Id.ToString(),
                    order.InvoiceNumber,
                    order.TotalQuantity);
                await _realtimePublisher.PublishTenantEventAsync(dispTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, order.InvoiceId.ToString());
            }

            return new WarehouseDispatchOrderDto
            {
                Id = order.Id,
                InvoiceId = order.InvoiceId,
                InvoiceNumber = order.InvoiceNumber,
                WarehouseId = order.WarehouseId,
                WarehouseName = order.Warehouse.Name,
                CustomerName = order.CustomerName,
                CashierName = order.CashierName,
                ItemsSnapshot = order.ItemsSnapshot,
                PreviousItemsSnapshot = order.PreviousItemsSnapshot,
                RevisionNumber = order.RevisionNumber,
                LastEditedAt = order.LastEditedAt,
                TotalQuantity = order.TotalQuantity,
                Status = order.Status,
                Notes = order.Notes,
                CreatedAt = order.CreatedAt,
                PreparedAt = order.PreparedAt,
                PreparedBy = order.PreparedBy
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Approves dispatch order handover: converts reserved quantity to actual stock deduction,
    /// records driver/recipient proof, marks invoice as FULFILLED, and releases order.
    /// </summary>
    public async Task<ApproveDispatchOrderResponse> ApproveDispatchOrderAsync(Guid dispatchOrderId, ApproveDispatchOrderRequest request)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var currentTenantId = _context.CurrentTenantId;
            var order = await _context.WarehouseDispatchOrders
                .FromSqlInterpolated($@"SELECT * FROM warehouse_dispatch_orders WHERE id = {dispatchOrderId} FOR UPDATE")
                .Include(o => o.Warehouse)
                .FirstOrDefaultAsync();

            if (order == null || (currentTenantId.HasValue && order.TenantId != currentTenantId.Value))
            {
                throw new ApplicationException($"ERR_DISPATCH_NOT_FOUND: أمر التجهيز برقم ({dispatchOrderId}) غير موجود بالنظام.");
            }

            if (order.Warehouse == null || !order.Warehouse.IsActive)
            {
                throw new ApplicationException("المستودع المحدد غير موجود أو تم تعطيله. يرجى اختيار مستودع نشط.");
            }

            if (_branchContextService != null)
            {
                var dispatchAccess = await _branchContextService.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: true);
                if (!dispatchAccess.Success)
                {
                    throw new ApplicationException(dispatchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED");
                }
                if (!dispatchAccess.AllBranchesAllowed)
                {
                    var dispatchScope = await _branchContextService.ResolveAccessibleWarehousesAsync(dispatchAccess.TenantId, dispatchAccess.EffectiveBranchId);
                    if (!dispatchScope.AccessibleWarehouseIds.Contains(order.WarehouseId))
                    {
                        throw new ApplicationException("ERR_WAREHOUSE_ACCESS_DENIED: غير مصرح لك باعتماد أمر تجهيز لهذا المستودع.");
                    }
                }
            }

            if (order.Status == "CANCELLED")
            {
                throw new ApplicationException("ERR_DISPATCH_ORDER_CANCELLED: تم إلغاء هذا الطلب قبل التجهيز ولا يمكن تسليمه.");
            }

            if (order.Status == "FULFILLED")
            {
                throw new ApplicationException("ERR_ALREADY_APPROVED: تم صرف وتسليم هذا الطلب مسبقاً.");
            }

            string? resolvedDriverName = string.IsNullOrWhiteSpace(request.DriverName) ? null : request.DriverName.Trim();
            Guid? resolvedDriverId = request.DriverUserId;
            if (resolvedDriverId.HasValue && resolvedDriverId.Value != Guid.Empty)
            {
                var driverUser = await _context.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == resolvedDriverId.Value && (!order.TenantId.HasValue || u.TenantId == order.TenantId.Value));
                if (driverUser != null && string.IsNullOrWhiteSpace(resolvedDriverName))
                {
                    resolvedDriverName = driverUser.FullName;
                }
            }

            var now = DateTime.UtcNow;
            var fulfilledBy = !string.IsNullOrWhiteSpace(request.FulfilledBy) ? request.FulfilledBy.Trim() : "أمين المستودع";
            var handoverRef = string.IsNullOrWhiteSpace(request.HandoverReference)
                ? $"HND-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
                : request.HandoverReference.Trim();

            // Parse items snapshot to deduct stock
            var itemsDoc = System.Text.Json.JsonDocument.Parse(order.ItemsSnapshot);
            var orderTenantId = order.TenantId ?? currentTenantId;
            var movement = new StockMovement
            {
                MovementNumber = $"MOV-DISP-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                TenantId = orderTenantId,
                BranchId = order.BranchId ?? order.Warehouse.OwnerBranchId ?? order.Warehouse.BranchId,
                MovementType = "Warehouse Dispatch Release",
                FromWarehouseId = order.WarehouseId,
                ToWarehouseId = null,
                ReferenceType = "DISPATCH_ORDER",
                ReferenceNumber = order.InvoiceNumber,
                Notes = string.IsNullOrWhiteSpace(resolvedDriverName)
                    ? $"صرف وتسليم بضاعة من المخزن - فاتورة {order.InvoiceNumber}"
                    : $"صرف وتسليم بضاعة للسائق/المستلم ({resolvedDriverName}) [{handoverRef}] - فاتورة {order.InvoiceNumber}",
                CreatedBy = fulfilledBy,
                MovementDate = now,
                Items = new List<StockMovementItem>()
            };

            var dispatchLines = itemsDoc.RootElement.EnumerateArray()
                .Select(elem => (ProductId: elem.GetProperty("productId").GetGuid(), Quantity: elem.GetProperty("quantity").GetInt32()))
                .OrderBy(l => l.ProductId)
                .ToList();

            var fulfilledBatchAllocs = (_batchService != null && orderTenantId.HasValue && orderTenantId.Value != Guid.Empty)
                ? await _batchService.FulfillReservedAllocationsInTransactionAsync(
                    orderTenantId.Value,
                    BatchAllocationDocumentTypes.DispatchOrder,
                    order.InvoiceId)
                : Array.Empty<(Guid BatchId, Guid ProductId, decimal Quantity, decimal UnitCost)>();
            var batchAllocsByProduct = fulfilledBatchAllocs
                .GroupBy(x => x.ProductId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var (productId, quantity) in dispatchLines)
            {
                if (quantity <= 0)
                {
                    throw new ApplicationException("ERR_INVALID_QUANTITY: كمية الصرف يجب أن تكون أكبر من صفر.");
                }

                var stock = await _context.WarehouseStocks
                    .FromSqlInterpolated($@"SELECT * FROM warehouse_stock
                        WHERE warehouse_id = {order.WarehouseId} AND product_id = {productId}
                        FOR UPDATE")
                    .FirstOrDefaultAsync();

                if (stock == null || stock.Quantity < quantity)
                {
                    throw new ApplicationException($"ERR_INSUFFICIENT_STOCK: الرصيد المتاح غير كافٍ لصرف المادة ({productId}).");
                }

                if (stock.ReservedQuantity < quantity)
                {
                    _logger.LogWarning("ReservedQuantity ({Reserved}) < dispatch qty ({Qty}) for order {OrderId}", stock.ReservedQuantity, quantity, order.Id);
                    stock.ReservedQuantity = 0;
                }
                else
                {
                    stock.ReservedQuantity -= quantity;
                }
                stock.Quantity -= quantity;
                stock.LastCountedAt = now;

                var product = await _context.Products.FirstOrDefaultAsync(p => p.Id == productId);
                if (batchAllocsByProduct.TryGetValue(productId, out var prodAllocs) && prodAllocs.Count > 0)
                {
                    foreach (var alloc in prodAllocs)
                    {
                        movement.Items.Add(new StockMovementItem
                        {
                            ProductId = productId,
                            BatchId = alloc.BatchId,
                            Quantity = (int)Math.Round(alloc.Quantity, MidpointRounding.AwayFromZero),
                            UnitCost = product?.CostPrice ?? 0m
                        });
                    }
                }
                else
                {
                    movement.Items.Add(new StockMovementItem
                    {
                        ProductId = productId,
                        Quantity = quantity,
                        UnitCost = product?.CostPrice ?? 0m
                    });
                }
            }

            // Update Sales Invoice
            var invoice = await _context.SalesInvoices.FirstOrDefaultAsync(i => i.Id == order.InvoiceId);
            if (invoice != null)
            {
                invoice.FulfillmentStatus = "FULFILLED";
            }

            var prevStatus = order.Status;
            // Update Dispatch Order
            if (!order.PreparedAt.HasValue)
            {
                order.PreparedAt = now;
                order.PreparedBy = fulfilledBy;
            }
            order.Status = "FULFILLED";
            order.FulfilledAt = now;
            order.FulfilledBy = fulfilledBy;
            order.HandedOverAt = now;
            order.HandedOverBy = fulfilledBy;
            order.HandoverDriverId = resolvedDriverId;
            order.HandoverDriverName = resolvedDriverName ?? order.CustomerName;
            order.HandoverReference = handoverRef;
            order.HandoverNotes = string.IsNullOrWhiteSpace(request.Notes) ? order.HandoverNotes : request.Notes.Trim();
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                order.Notes = request.Notes.Trim();
            }

            _context.StockMovements.Add(movement);
            _auditLogService?.QueueLog(
                action: "DISPATCH_APPROVED",
                entityName: "warehouse_dispatch_orders",
                entityId: order.InvoiceNumber,
                oldValues: new { status = prevStatus },
                newValues: new
                {
                    invoiceNumber = order.InvoiceNumber,
                    warehouseName = order.Warehouse.Name,
                    customerName = order.CustomerName,
                    movementNumber = movement.MovementNumber,
                    itemsCount = movement.Items.Count,
                    fulfilledBy = order.FulfilledBy,
                    handoverDriverName = order.HandoverDriverName,
                    handoverReference = order.HandoverReference,
                    status = order.Status,
                    notes = order.Notes
                },
                tenantIdOverride: order.TenantId ?? currentTenantId,
                userIdOverride: order.FulfilledBy,
                usernameOverride: order.FulfilledBy);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var dispTenantForCache = order.TenantId ?? currentTenantId;
            if (_profitabilityCache != null && dispTenantForCache.HasValue && dispTenantForCache.Value != Guid.Empty)
            {
                await _profitabilityCache.InvalidateTenantCacheAsync(dispTenantForCache.Value);
            }

            if (_realtimePublisher != null)
            {
                var dispTenantId = order.TenantId ?? currentTenantId;
                if (dispTenantId.HasValue && dispTenantId.Value != Guid.Empty)
                {
                    await _realtimePublisher.PublishTenantEventAsync(dispTenantId.Value, RealtimeEventTypes.InventoryUpdated, order.Id.ToString());
                    await _realtimePublisher.PublishTenantEventAsync(dispTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, order.InvoiceId.ToString());
                    await _realtimePublisher.PublishWarehouseAlertAsync(
                        dispTenantId.Value,
                        RealtimeEventTypes.PrepOrderHandedOver,
                        order.WarehouseId,
                        order.Id.ToString(),
                        order.InvoiceNumber,
                        order.TotalQuantity);
                }
            }

            return new ApproveDispatchOrderResponse
            {
                Success = true,
                DispatchOrderId = order.Id,
                InvoiceId = order.InvoiceId,
                InvoiceNumber = order.InvoiceNumber,
                Status = order.Status,
                HandedOverAt = order.HandedOverAt,
                HandoverDriverName = order.HandoverDriverName,
                HandoverReference = order.HandoverReference,
                Message = "تم اعتماد التجهيز والصرف وتثبيت تسليم البضاعة بنجاح."
            };
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Resolves invoice Customer in 3 modes inside active ACID transaction BEFORE applying loyalty &amp; credit checks.
    /// </summary>
    private async Task<Customer> ResolveCustomerEntityInTransactionAsync(CreatePosInvoiceRequest request)
    {
        var methodNorm = (request.PaymentMethod ?? "CASH").Trim().ToUpperInvariant();
        bool isCreditOrInstallment = methodNorm is "CREDIT" or "INSTALLMENT" or "CUSTOMER_ACCOUNT_DEBIT";
        var now = DateTime.UtcNow;
        var actor = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName.Trim() : request.CashierId;

        // Case 1: Existing CustomerId provided
        if (request.CustomerId.HasValue && request.CustomerId.Value != Guid.Empty)
        {
            var existing = await _context.Customers
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value && c.IsActive);
            if (existing == null)
            {
                throw new ApplicationException("ERR_CUSTOMER_NOT_FOUND");
            }
            if (isCreditOrInstallment && existing.IsDefaultCashCustomer)
            {
                throw new ApplicationException(
                    methodNorm == "INSTALLMENT" ? "ERR_CUSTOMER_REQUIRED_FOR_INSTALLMENT" : "ERR_CUSTOMER_REQUIRED_FOR_CREDIT");
            }
            return existing;
        }

        // Case 2: No CustomerId, check trimmed CustomerName
        var trimmedName = request.CustomerName?.Trim();
        bool isWalkInAlias = string.IsNullOrWhiteSpace(trimmedName) ||
            trimmedName.Equals("عميل نقدي", StringComparison.OrdinalIgnoreCase) ||
            trimmedName.Equals("عميل نقدي عام", StringComparison.OrdinalIgnoreCase) ||
            trimmedName.Equals("Walk-in Cash Customer", StringComparison.OrdinalIgnoreCase);

        if (!isWalkInAlias && !string.IsNullOrWhiteSpace(trimmedName))
        {
            var tenantId = _context.CurrentTenantId
                ?? throw new ApplicationException("ERR_TENANT_REQUIRED");
            var normInputName = Controllers.CustomersController.NormalizeCustomerName(trimmedName);
            var existingPhoneless = await _context.Customers
                .Where(c => c.TenantId == tenantId && c.IsActive && !c.IsDefaultCashCustomer && (c.Phone == null || c.Phone == ""))
                .ToListAsync();
            var matchedExisting = existingPhoneless.FirstOrDefault(c =>
                string.Equals(Controllers.CustomersController.NormalizeCustomerName(c.Name), normInputName, StringComparison.Ordinal));
            if (matchedExisting != null)
            {
                return matchedExisting;
            }

            var customerCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.Customer);
            var loyaltyMemberCode = await _sequenceGenerator.NextCodeAsync(tenantId, SequenceEntityType.LoyaltyCard);
            var newCustomer = new Customer
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Code = customerCode,
                Name = trimmedName,
                IsDefaultCashCustomer = false,
                LoyaltyPointsBalance = 0.0000m,
                LoyaltyMemberCode = loyaltyMemberCode,
                LoyaltyCardToken = LoyaltyTokenHelper.GenerateUrlSafeCardToken(),
                IsActive = true,
                CreatedBy = actor,
                CurrentBalance = 0m,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.Customers.Add(newCustomer);
            return newCustomer;
        }

        // Case 3: Both empty (or Walk-In alias)
        if (isCreditOrInstallment)
        {
            throw new ApplicationException(
                methodNorm == "INSTALLMENT" ? "ERR_CUSTOMER_REQUIRED_FOR_INSTALLMENT" : "ERR_CUSTOMER_REQUIRED_FOR_CREDIT");
        }

        var walkIn = await _context.Customers
            .FirstOrDefaultAsync(c => c.IsDefaultCashCustomer || c.Code == "WALK-IN-CASH");

        if (walkIn != null)
        {
            if (!walkIn.IsActive)
            {
                walkIn.IsActive = true;
                walkIn.UpdatedAt = now;
            }
            return walkIn;
        }

        walkIn = new Customer
        {
            Id = Guid.NewGuid(),
            Code = "WALK-IN-CASH",
            Name = "عميل نقدي",
            IsDefaultCashCustomer = true,
            LoyaltyPointsBalance = 0.0000m,
            IsActive = true,
            CreatedBy = "System",
            CreatedAt = now,
            UpdatedAt = now
        };
        _context.Customers.Add(walkIn);

        return walkIn;
    }

    private async Task<CashBox> ResolveSaleTreasuryAccountAsync(SalesInvoice salesInvoice, Guid? tenantId, string canonicalMethod)
    {
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            throw new PaymentAccountException("ERR_TENANT_REQUIRED", StatusCodes.Status401Unauthorized);
        }
        if (!salesInvoice.BranchId.HasValue || salesInvoice.BranchId.Value == Guid.Empty)
        {
            throw new ApplicationException("ERR_BRANCH_REQUIRED");
        }

        return await _paymentAccountResolver.ResolveAndLockAsync(tenantId.Value, salesInvoice.BranchId.Value, canonicalMethod);
    }

    /// <returns>The installment contract created for an installment sale; null for every other method.</returns>
    private async Task<InstallmentContract?> RoutePosPaymentInTransactionAsync(
        CreatePosInvoiceRequest request,
        SalesInvoice salesInvoice,
        Customer customer,
        Guid saleTenantId)
    {
        var methodNorm = request.PaymentMethod;
        // The walk-in customer is shared by all tenants (no tenant) and the invoice is stamped
        // with its tenant only at SaveChanges, so the tenant comes from the sale's warehouse.
        Guid? tenantId = saleTenantId;
        var actor = !string.IsNullOrWhiteSpace(request.CashierName) ? request.CashierName.Trim() : request.CashierId;
        var finalTotal = Math.Round(salesInvoice.TotalAmount, 4, MidpointRounding.AwayFromZero);

        if (SalePaymentMethods.TreasuryMethods.Contains(methodNorm))
        {
            // The account comes only from the branch configuration. No other account is tried:
            // a missing or unusable account rejects the sale and the transaction rolls back.
            var account = await ResolveSaleTreasuryAccountAsync(salesInvoice, tenantId, methodNorm);
            salesInvoice.TreasuryAccountId = account.Id;

            if (finalTotal > 0m)
            {
                account.CurrentBalance = Math.Round(account.CurrentBalance + finalTotal, 4, MidpointRounding.AwayFromZero);
                account.UpdatedAt = DateTime.UtcNow;

                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = tenantId,
                    BranchId = salesInvoice.BranchId ?? account.BranchId,
                    CashBoxId = account.Id,
                    CustomerId = customer.Id,
                    TransactionType = "RECEIPT",
                    Amount = finalTotal,
                    BalanceAfter = account.CurrentBalance,
                    ReferenceNumber = salesInvoice.InvoiceNumber,
                    PartyName = customer.Name,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = methodNorm == SalePaymentMethods.Cash
                        ? salesInvoice.InvoiceNumber
                        : $"{salesInvoice.InvoiceNumber} ({methodNorm})",
                    CreatedBy = actor,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
            return null;
        }

        if (methodNorm == SalePaymentMethods.Credit)
        {
            if (customer.IsDefaultCashCustomer)
            {
                throw new ApplicationException("ERR_CUSTOMER_REQUIRED_FOR_CREDIT");
            }

            // The balance is read from the locked row, so two credit sales to the same customer
            // cannot both pass the credit limit on the same old balance.
            var currentBalance = await _context.LockBalanceAsync(customer);

            if (customer.CreditLimit > 0m && currentBalance + finalTotal > customer.CreditLimit)
            {
                throw new ApplicationException("ERR_CREDIT_LIMIT_EXCEEDED");
            }

            _context.WriteBalance(customer, Math.Round(currentBalance + finalTotal, 4, MidpointRounding.AwayFromZero));

            _context.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = customer.Id,
                TransactionType = CustomerLedgerTransactionTypes.CreditSale,
                ReferenceId = salesInvoice.Id,
                ReferenceNumber = salesInvoice.InvoiceNumber,
                Debit = finalTotal,
                Credit = 0m,
                RunningBalance = customer.CurrentBalance,
                Notes = $"فاتورة مبيعات آجلة {salesInvoice.InvoiceNumber}",
                CreatedAt = DateTime.UtcNow
            });
            return null;
        }

        if (methodNorm == SalePaymentMethods.Installment)
        {
            if (customer.IsDefaultCashCustomer)
            {
                throw new ApplicationException("ERR_CUSTOMER_REQUIRED_FOR_INSTALLMENT");
            }

            // The terms come only from the request: a sale on installments without its plan is rejected,
            // never completed with made-up terms.
            var plan = request.InstallmentPlan ?? throw new ApplicationException("ERR_INVALID_INSTALLMENT_TERMS");
            var guarantorName = plan.GuarantorName?.Trim() ?? string.Empty;
            var guarantorPhone = plan.GuarantorPhone?.Trim() ?? string.Empty;
            if (guarantorName.Length == 0 || guarantorPhone.Length == 0)
            {
                throw new ApplicationException("ERR_GUARANTOR_REQUIRED");
            }

            var months = plan.Months;
            var downPayment = Math.Round(plan.DownPayment, 4, MidpointRounding.AwayFromZero);

            if (months < 1 || downPayment < 0m || downPayment >= finalTotal)
            {
                throw new ApplicationException("ERR_INVALID_INSTALLMENT_TERMS");
            }

            var remainingBalance = Math.Round(finalTotal - downPayment, 4, MidpointRounding.AwayFromZero);

            // The balance is read from the locked row, so two sales to the same customer
            // cannot both pass the credit limit on the same old balance.
            var lockedCustomer = customer;
            var currentBalance = await _context.LockBalanceAsync(customer);

            if (lockedCustomer.CreditLimit > 0m && currentBalance + remainingBalance > lockedCustomer.CreditLimit)
            {
                throw new ApplicationException("ERR_CREDIT_LIMIT_EXCEEDED");
            }

            _context.WriteBalance(lockedCustomer, Math.Round(currentBalance + remainingBalance, 4, MidpointRounding.AwayFromZero));

            var contractNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.InstallmentContract);

            // The amount still owed after the down payment is the customer's debt, shown in the statement.
            _context.CustomerLedgers.Add(new CustomerLedger
            {
                TenantId = tenantId,
                CustomerId = lockedCustomer.Id,
                TransactionType = CustomerLedgerTransactionTypes.CreditSale,
                ReferenceId = salesInvoice.Id,
                ReferenceNumber = salesInvoice.InvoiceNumber,
                Debit = remainingBalance,
                Credit = 0m,
                RunningBalance = lockedCustomer.CurrentBalance,
                Notes = $"فاتورة مبيعات بالتقسيط {salesInvoice.InvoiceNumber} — عقد {contractNumber}",
                CreatedAt = DateTime.UtcNow
            });

            if (downPayment > 0m)
            {
                // The down payment is cash received at the counter: it goes to the branch's cash box.
                var cashBox = await ResolveSaleTreasuryAccountAsync(salesInvoice, tenantId, SalePaymentMethods.Cash);
                cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance + downPayment, 4, MidpointRounding.AwayFromZero);
                cashBox.UpdatedAt = DateTime.UtcNow;
                salesInvoice.TreasuryAccountId = cashBox.Id;

                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    TenantId = tenantId,
                    BranchId = salesInvoice.BranchId ?? cashBox.BranchId,
                    CashBoxId = cashBox.Id,
                    TransactionType = "RECEIPT",
                    Amount = downPayment,
                    BalanceAfter = cashBox.CurrentBalance,
                    ReferenceNumber = salesInvoice.InvoiceNumber,
                    PartyName = customer.Name,
                    VoucherDate = DateTimeOffset.UtcNow,
                    Notes = salesInvoice.InvoiceNumber,
                    CreatedBy = actor,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            // Due dates are calendar dates (midnight UTC); without one the first installment is due a month after the sale.
            var firstDue = plan.FirstDueDate.HasValue
                ? DateTime.SpecifyKind(plan.FirstDueDate.Value.Date, DateTimeKind.Utc)
                : DateTime.UtcNow.Date.AddMonths(1);
            var monthlyAmount = Math.Round(remainingBalance / months, 4, MidpointRounding.AwayFromZero);

            var contract = new InstallmentContract
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ContractNumber = contractNumber,
                InvoiceId = salesInvoice.Id,
                InvoiceNumber = salesInvoice.InvoiceNumber,
                CustomerId = customer.Id,
                CustomerName = customer.Name,
                CustomerPhone = customer.Phone ?? string.Empty,
                GuarantorName = guarantorName,
                GuarantorPhone = guarantorPhone,
                TotalCashPrice = finalTotal,
                TotalInstallmentPrice = finalTotal,
                DownPayment = downPayment,
                RemainingAmount = remainingBalance,
                InstallmentCount = months,
                MonthlyAmount = monthlyAmount,
                StartDate = firstDue,
                Status = InstallmentContractStatus.Active,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            decimal allocated = 0m;
            for (int m = 1; m <= months; m++)
            {
                var amount = m == months ? Math.Round(remainingBalance - allocated, 4, MidpointRounding.AwayFromZero) : monthlyAmount;
                allocated += amount;
                contract.Schedules.Add(new InstallmentScheduleItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ContractId = contract.Id,
                    InstallmentNumber = m,
                    DueDate = firstDue.AddMonths(m - 1),
                    Amount = amount,
                    PaidAmount = 0.0000m,
                    Status = InstallmentScheduleStatus.Pending
                });
            }

            _context.InstallmentContracts.Add(contract);
            return contract;
        }

        // COD is collected later by the driver or delivery company (DeliveryService settlement).
        if (methodNorm == SalePaymentMethods.Cod)
        {
            return null;
        }

        // Any other method would leave a PAID invoice with no money behind it.
        throw new PaymentAccountException("ERR_PAYMENT_METHOD_NOT_SUPPORTED", StatusCodes.Status400BadRequest);
    }

    private static bool HasExpiredSaleOverridePermission(ClaimsPrincipal? user)
    {
        if (user == null) return false;
        var role = user.FindFirst(ClaimTypes.Role)?.Value ?? user.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return user.FindAll("permissions")
            .Concat(user.FindAll("permission"))
            .Any(c => string.Equals(c.Value, Permissions.POS.ExpiredSaleOverride, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(c.Value, "*", StringComparison.Ordinal) ||
                      string.Equals(c.Value, "all", StringComparison.OrdinalIgnoreCase));
    }
}
