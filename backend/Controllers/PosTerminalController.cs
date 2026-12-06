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

[ApiController]
[Authorize]
[Route("api/pos")]
public class PosTerminalController : ControllerBase
{
    private readonly IDiscountEngineService _discountEngine;
    private readonly ISerialTrackingService _serialTrackingService;
    private readonly IShiftAutomationService _shiftAutomation;
    private readonly IFeatureGateService _featureGateService;
    private readonly IBranchContextService _branchContext;
    private readonly AppDbContext _context;
    private readonly ILogger<PosTerminalController> _logger;

    public PosTerminalController(
        IDiscountEngineService discountEngine,
        ISerialTrackingService serialTrackingService,
        IShiftAutomationService shiftAutomation,
        IFeatureGateService featureGateService,
        IBranchContextService branchContext,
        AppDbContext context,
        ILogger<PosTerminalController> logger)
    {
        _discountEngine = discountEngine;
        _serialTrackingService = serialTrackingService;
        _shiftAutomation = shiftAutomation;
        _featureGateService = featureGateService;
        _branchContext = branchContext;
        _context = context;
        _logger = logger;
    }

    private Guid? ResolveAuthenticatedTenantId()
    {
        var claimVal = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        return Guid.TryParse(claimVal, out var tenantId) && tenantId != Guid.Empty ? tenantId : null;
    }

    private Guid? ResolveAuthenticatedBranchId()
    {
        var claimVal = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        return Guid.TryParse(claimVal, out var branchId) && branchId != Guid.Empty ? branchId : null;
    }

    private (string? ActorId, string? ActorName) ResolveAuthenticatedActor()
    {
        var actorId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value
            ?? User.FindFirst("user_id")?.Value;
        var actorName = User.FindFirst("full_name")?.Value
            ?? User.FindFirst("name")?.Value
            ?? User.FindFirst("username")?.Value
            ?? User.Identity?.Name;
        return (actorId, actorName);
    }

    /// <summary>
    /// GET /api/pos/serials/lookup?code=...
    /// Fast POS scanner endpoint for Serial / IMEI barcode lookup.
    /// </summary>
    [HttpGet("serials/lookup")]
    public async Task<ActionResult<PosSerialScanResponseDto>> LookupSerialForPos([FromQuery] string code)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var result = await _serialTrackingService.LookupForPosScanAsync(code);
        return Ok(result);
    }

    /// <summary>
    /// GET /api/pos/products
    /// Strictly Masked Product Catalog for Cashiers and POS Terminals.
    /// Excludes CostPrice, Profit Margins, and floor limits.
    /// </summary>
    [HttpGet("products")]
    public async Task<ActionResult<IEnumerable<PosProductDto>>> GetProducts(
        [FromQuery] string? search, [FromQuery] Guid? categoryId)
    {
        var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }

        var products = await _discountEngine.GetPosProductsAsync(search, categoryId);
        return Ok(products);
    }

    /// <summary>
    /// GET /api/pos/categories
    /// Dynamic category list for POS product filtering.
    /// Strictly zero-mock: returns empty array if no categories are registered.
    /// </summary>
    [HttpGet("categories")]
    public async Task<ActionResult<IEnumerable<PosCategoryDto>>> GetCategories()
    {
        var categories = await _discountEngine.GetPosCategoriesAsync();
        return Ok(categories);
    }


    /// <summary>
    /// POST /api/pos/discounts/validate
    /// Silent Backend Discount Validation.
    /// Evaluates role limits and margin safety without revealing cost figures.
    /// </summary>
    [HttpPost("discounts/validate")]
    public async Task<ActionResult<ValidateDiscountResponse>> ValidateDiscount(
        [FromBody] ValidateDiscountRequest request)
    {
        var result = await _discountEngine.ValidateDiscountAsync(request);
        
        if (!result.IsAllowed && result.ErrorCode is "ERR_DISCOUNT_EXCEEDED_LIMIT"
                or "ERR_LINE_DISCOUNT_EXCEEDS_PRICE" or "ERR_INVALID_DISCOUNT" or "ERR_INVALID_UNIT_PRICE")
        {
            // Return 422 Unprocessable Entity with standardized error code and safe message
            return UnprocessableEntity(result);
        }

        return Ok(result);
    }

    /// <summary>
    /// POST /api/pos/discounts/manager-override
    /// Validates Supervisor or Admin PIN for instant on-screen discount override.
    /// </summary>
    [HttpPost("discounts/manager-override")]
    public async Task<ActionResult<ManagerOverrideResponse>> AuthorizeManagerOverride(
        [FromBody] ManagerOverrideRequest request)
    {
        var result = await _discountEngine.AuthorizeManagerOverrideAsync(request);
        
        if (!result.Success)
        {
            return BadRequest(result);
        }

        return Ok(result);
    }

    /// <summary>
    /// GET /api/pos/payment-methods
    /// Returns allowed payment methods based on tenant country isolation rules.
    /// </summary>
    [HttpGet("payment-methods")]
    public async Task<ActionResult<IEnumerable<string>>> GetPaymentMethods(CancellationToken ct)
    {
        // The country comes from the tenant record of the verified token, never from a request header.
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        var tenantCountry = await _context.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId.Value)
            .Select(t => t.CountryCode)
            .FirstOrDefaultAsync(ct);
        if (tenantCountry == null)
        {
            return Unauthorized(new { errorCode = "ERR_TENANT_REQUIRED" });
        }

        return Ok(Erp.Domain.Entities.PaymentMethodsRegistry.GetAllowedMethodsForCountry(tenantCountry));
    }

    /// <summary>
    /// POST /api/pos/invoices
    /// Creates POS invoice, updates warehouse inventory, and registers Discount Audit Trail.
    /// Strictly validates regional isolation for payment methods (e.g. ZAIN_CASH, QI_CARD only for IQ).
    /// </summary>
    [HttpPost("invoices")]
    [HttpPost("checkout")]
    [HasPermission(Permissions.POS.TerminalAccess)]
    public async Task<ActionResult<PosInvoiceResponse>> CreateInvoice([FromBody] CreatePosInvoiceRequest request)
    {
        // The payment method, its allowed region (from the tenant record) and its treasury
        // account are validated inside CreatePosInvoiceAsync, for this route and /api/invoices alike.
        request.Source = InvoiceSource.POS;

        var branchAccess = await _branchContext.ResolveBranchContextAsync(request.BranchId, requireSingleBranch: true);
        if (!branchAccess.Success)
        {
            return StatusCode(branchAccess.HttpStatusCode, new
            {
                success = false,
                errorCode = branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED",
                domain = branchAccess.Domain ?? "BRANCH"
            });
        }
        request.BranchId = branchAccess.EffectiveBranchId;

        try
        {
            var invoice = await _discountEngine.CreatePosInvoiceAsync(request);
            return CreatedAtAction(nameof(GetProducts), new { id = invoice.InvoiceId }, invoice);
        }
        catch (PaymentAccountException ex)
        {
            return StatusCode(ex.StatusCode, new { success = false, errorCode = ex.ErrorCode, domain = "PAYMENT" });
        }
        catch (BatchOperationException ex)
        {
            return StatusCode(ex.StatusCode, ApiResponse<object>.Fail(ex.ErrorCode, ex.Domain, ex.Metadata));
        }
        catch (ApplicationException ex)
        {
            var errorCode = ex.Message.Contains("ERR_BRANCH_REQUIRED")
                ? "ERR_BRANCH_REQUIRED"
                : ex.Message.Contains("ERR_BRANCH_INACTIVE")
                ? "ERR_BRANCH_INACTIVE"
                : ex.Message.Contains("ERR_BRANCH_NOT_FOUND")
                ? "ERR_BRANCH_NOT_FOUND"
                : ex.Message.Contains("ERR_LINKED_WAREHOUSE_SALES_DISABLED")
                ? "ERR_LINKED_WAREHOUSE_SALES_DISABLED"
                : ex.Message.Contains("ERR_OUTSIDE_SHIFT_HOURS")
                ? "ERR_OUTSIDE_SHIFT_HOURS"
                : ex.Message.Contains("ERR_NO_ACTIVE_SHIFT")
                ? "ERR_NO_ACTIVE_SHIFT"
                : ex.Message.Contains("ERR_INSUFFICIENT_LOYALTY_POINTS")
                ? "ERR_INSUFFICIENT_LOYALTY_POINTS"
                : ex.Message.Contains("ERR_BELOW_MIN_REDEEM_POINTS")
                ? "ERR_BELOW_MIN_REDEEM_POINTS"
                : ex.Message.Contains("ERR_LOYALTY_SYSTEM_DISABLED")
                ? "ERR_LOYALTY_SYSTEM_DISABLED"
                : ex.Message.Contains("ERR_LOYALTY_DISABLED")
                ? "ERR_LOYALTY_DISABLED"
                : ex.Message.Contains("ERR_LOYALTY_WALKIN_NOT_ALLOWED")
                ? "ERR_LOYALTY_WALKIN_NOT_ALLOWED"
                : ex.Message.Contains("ERR_LOYALTY_PIN_REQUIRED")
                ? "ERR_LOYALTY_PIN_REQUIRED"
                : ex.Message.Contains("ERR_INVALID_LOYALTY_PIN")
                ? "ERR_INVALID_LOYALTY_PIN"
                : ex.Message.Contains("ERR_LOYALTY_PIN_LOCKED")
                ? "ERR_LOYALTY_PIN_LOCKED"
                : ex.Message.Contains("ERR_CUSTOMER_REQUIRED_FOR_CREDIT")
                ? "ERR_CUSTOMER_REQUIRED_FOR_CREDIT"
                : ex.Message.Contains("ERR_CUSTOMER_REQUIRED_FOR_INSTALLMENT")
                ? "ERR_CUSTOMER_REQUIRED_FOR_INSTALLMENT"
                : ex.Message.Contains("ERR_INVALID_INSTALLMENT_TERMS")
                ? "ERR_INVALID_INSTALLMENT_TERMS"
                : ex.Message.Contains("ERR_GUARANTOR_REQUIRED")
                ? "ERR_GUARANTOR_REQUIRED"
                : ex.Message.Contains("ERR_CREDIT_SALE_REQUIRES_CUSTOMER")
                ? "ERR_CREDIT_SALE_REQUIRES_CUSTOMER"
                : ex.Message.Contains("ERR_CUSTOMER_NOT_FOUND")
                ? "ERR_CUSTOMER_NOT_FOUND"
                : ex.Message.Contains("ERR_CREDIT_LIMIT_EXCEEDED")
                ? "ERR_CREDIT_LIMIT_EXCEEDED"
                : ex.Message.Contains("ERR_SERIAL_ALREADY_SOLD")
                ? "ERR_SERIAL_ALREADY_SOLD"
                : ex.Message.Contains("ERR_SERIAL_NOT_AVAILABLE_FOR_SALE")
                ? "ERR_SERIAL_NOT_AVAILABLE_FOR_SALE"
                : ex.Message.Contains("ERR_SERIAL_NOT_FOUND")
                ? "ERR_SERIAL_NOT_FOUND"
                : ex.Message.Contains("ERR_LINE_DISCOUNT_EXCEEDS_PRICE")
                ? "ERR_LINE_DISCOUNT_EXCEEDS_PRICE"
                : ex.Message.Contains("ERR_INVALID_UNIT_PRICE")
                ? "ERR_INVALID_UNIT_PRICE"
                : ex.Message.Contains("ERR_INVALID_DISCOUNT")
                ? "ERR_INVALID_DISCOUNT"
                : ex.Message.Contains("ERR_DISCOUNT_EXCEEDS_TOTAL")
                ? "ERR_DISCOUNT_EXCEEDS_TOTAL"
                : ex.Message.Contains("ERR_DISCOUNT_REQUIRES_OVERRIDE")
                ? "ERR_DISCOUNT_REQUIRES_OVERRIDE"
                : (ex.Message.Contains("ERR_INSUFFICIENT_STOCK") || ex.Message.Contains("غير كافٍ") || ex.Message.Contains("الرصيد"))
                ? "ERR_INSUFFICIENT_STOCK"
                : (ex.Message.Contains("INVALID_WAREHOUSE") || ex.Message.Contains("المستودع") || ex.Message.Contains("مستودع"))
                ? "INVALID_WAREHOUSE"
                : ex.Message.Contains("ERR_DISCOUNT_LIMIT_EXCEEDED")
                ? "ERR_DISCOUNT_LIMIT_EXCEEDED"
                : "ERR_DISCOUNT_EXCEEDED_LIMIT";

            return BadRequest(new
            {
                errorCode,
                message = ex.Message
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized tenant/PIN/branch access during POS invoice creation");
            var errCode = ex.Message.Contains("ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH", StringComparison.Ordinal)
                ? "ERR_WAREHOUSE_NOT_LINKED_TO_BRANCH"
                : ex.Message.Contains("ERR_BRANCH_ACCESS_DENIED", StringComparison.Ordinal)
                ? "ERR_BRANCH_ACCESS_DENIED"
                : "ERR_UNAUTHORIZED_TENANT_OP";
            return StatusCode(403, new
            {
                errorCode = errCode,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "POS invoice creation failed");
            return StatusCode(500, new
            {
                errorCode = "ERR_INTERNAL_POS",
                message = "حدث خطأ أثناء معالجة الفاتورة",
                detail = ex.GetBaseException().Message
            });
        }
    }

    /// <summary>
    /// GET /api/pos/discounts/audit-logs
    /// Retrieves full Discount Audit Trail (Who discounted, what item, who authorized).
    /// </summary>
    [HttpGet("discounts/audit-logs")]
    public async Task<ActionResult<IEnumerable<DiscountAuditLogDto>>> GetAuditLogs(
        [FromQuery] string? invoiceNumber,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate)
    {
        var logs = await _discountEngine.GetDiscountAuditLogsAsync(invoiceNumber, fromDate, toDate);
        return Ok(logs);
    }

    /// <summary>
    /// GET /api/pos/shifts/config
    /// Retrieves dual-mode shift automation configuration for the authenticated tenant.
    /// </summary>
    [HttpGet("shifts/config")]
    public async Task<ActionResult<ApiResponse<ShiftConfigurationDto>>> GetShiftConfiguration(CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftConfigurationDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<ShiftConfigurationDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var res = await _shiftAutomation.GetConfigurationAsync(tenantId.Value, branchAccess.EffectiveBranchId, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get shift configuration for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<ShiftConfigurationDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// PUT /api/pos/shifts/config
    /// Updates dual-mode shift automation configuration (Manual vs. Automatic Scheduled).
    /// </summary>
    [HttpPut("shifts/config")]
    [HasPermission(Permissions.System.SettingsManage)]
    public async Task<ActionResult<ApiResponse<ShiftConfigurationDto>>> UpdateShiftConfiguration(
        [FromBody] UpdateShiftConfigurationRequest request,
        CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftConfigurationDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            if (string.Equals(request?.ShiftMode, ShiftAutomationModes.Automatic, StringComparison.OrdinalIgnoreCase))
            {
                var gate = await _featureGateService.CheckFeatureEntitlementAsync(tenantId.Value, PlanFeatureKeys.AutoShifts, ct);
                if (!gate.IsAllowed)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        errorCode = "ERR_PLAN_FEATURE_LOCKED",
                        details = new
                        {
                            featureKey = gate.FeatureKey,
                            currentPlan = gate.CurrentPlan,
                            requiredPlan = gate.RequiredPlan
                        }
                    });
                }
            }

            var (_, actorName) = ResolveAuthenticatedActor();
            var branchAccess = await _branchContext.ResolveBranchContextAsync(request?.BranchId, requireSingleBranch: true, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<ShiftConfigurationDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var effectiveBranchId = branchAccess.EffectiveBranchId;
            var normalizedReq = request == null
                ? null!
                : request with { BranchId = effectiveBranchId };

            var res = await _shiftAutomation.UpdateConfigurationAsync(tenantId.Value, normalizedReq, actorName, ct);
            if (!res.Success)
            {
                return BadRequest(res);
            }

            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update shift configuration for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<ShiftConfigurationDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// GET /api/pos/shifts/current
    /// Runs fail-safe schedule evaluation and returns active shift status + configuration for POS header and shift views.
    /// </summary>
    [HttpGet("shifts/current")]
    public async Task<ActionResult<ApiResponse<ActiveShiftStatusDto>>> GetCurrentShiftStatus(CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ActiveShiftStatusDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<ActiveShiftStatusDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var res = await _shiftAutomation.GetActiveShiftStatusAsync(tenantId.Value, branchAccess.EffectiveBranchId, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get current shift status for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<ActiveShiftStatusDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// POST /api/pos/shifts/open
    /// Opens a new cashier shift manually in PostgreSQL.
    /// </summary>
    [HttpPost("shifts/open")]
    [HasPermission(Permissions.POS.ShiftsManage)]
    public async Task<ActionResult<ApiResponse<ShiftAuditRecordDto>>> OpenShift(
        [FromBody] OpenShiftApiRequest request,
        CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftAuditRecordDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var (actorId, actorName) = ResolveAuthenticatedActor();
            var branchAccess = await _branchContext.ResolveBranchContextAsync(request?.BranchId, requireSingleBranch: true, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<ShiftAuditRecordDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            if (request != null)
            {
                request.BranchId = branchAccess.EffectiveBranchId;
            }

            var res = await _shiftAutomation.OpenShiftManuallyAsync(tenantId.Value, request!, actorId, actorName, ct);
            if (!res.Success)
            {
                return res.ErrorCode switch
                {
                    "ERR_SHIFT_ALREADY_OPEN" => Conflict(res),
                    "ERR_OUTSIDE_SHIFT_HOURS" => UnprocessableEntity(res),
                    _ => BadRequest(res)
                };
            }

            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open cashier shift for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// GET /api/pos/shifts/{shiftId}/summary
    /// Strictly computes shift drawer totals filtered by authenticated TenantId and ShiftId.
    /// </summary>
    [HttpGet("shifts/{shiftId}/summary")]
    [HasPermission(Permissions.POS.ShiftsManage)]
    public async Task<ActionResult<ShiftBreakdownSummaryDto>> GetShiftSummary(string shiftId, CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftBreakdownSummaryDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        if (string.IsNullOrWhiteSpace(shiftId))
        {
            return BadRequest(ApiResponse<ShiftBreakdownSummaryDto>.Fail("ERR_INVALID_SHIFT_ID", "POS"));
        }

        var normalizedShiftId = shiftId.Trim();
        Guid.TryParse(normalizedShiftId, out var parsedShiftGuid);
        var shiftEntity = await _context.CashierShifts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s =>
                s.TenantId == tenantId.Value &&
                (s.ShiftCode == normalizedShiftId || (parsedShiftGuid != Guid.Empty && s.Id == parsedShiftGuid)), ct);

        if (shiftEntity?.BranchId != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(shiftEntity.BranchId, requireSingleBranch: false, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<ShiftBreakdownSummaryDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }
        }

        var shiftCodeMatch = shiftEntity?.ShiftCode ?? normalizedShiftId;
        var shiftIdMatch = shiftEntity?.Id.ToString() ?? normalizedShiftId;

        var shiftInvoices = await _context.SalesInvoices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(i => i.Items)
            .Where(i => i.TenantId == tenantId.Value
                     && (i.ShiftId == shiftCodeMatch || i.ShiftId == shiftIdMatch)
                     && i.PaymentStatus == "PAID")
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(ct);

        var shiftExpenses = await _context.CashExpenses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId.Value
                     && (e.ShiftId == shiftCodeMatch || e.ShiftId == shiftIdMatch))
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

        decimal cashSales = 0m;
        decimal cardSales = 0m;
        decimal zainCashSales = 0m;
        decimal qiCardSales = 0m;

        foreach (var inv in shiftInvoices)
        {
            var method = (inv.PaymentMethod ?? "CASH").Trim().ToUpperInvariant();
            switch (method)
            {
                case "CASH":
                    cashSales += inv.TotalAmount;
                    break;
                case "CARD":
                case "CREDIT_CARD":
                    cardSales += inv.TotalAmount;
                    break;
                case "ZAIN_CASH":
                    zainCashSales += inv.TotalAmount;
                    break;
                case "QI_CARD":
                    qiCardSales += inv.TotalAmount;
                    break;
            }
        }

        var pettyExpenses = shiftExpenses.Sum(e => e.Amount);

        var summary = new ShiftBreakdownSummaryDto
        {
            ShiftId = normalizedShiftId,
            CashSales = cashSales,
            CardSales = cardSales,
            ZainCashSales = zainCashSales,
            QiCardSales = qiCardSales,
            PettyExpenses = pettyExpenses,
            InvoicesCount = shiftInvoices.Count,
            ExpensesCount = shiftExpenses.Count,
            Invoices = shiftInvoices.Select(i => new ShiftInvoiceMovementDto
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                CreatedAt = i.CreatedAt,
                PaymentMethod = i.PaymentMethod,
                PaymentStatus = i.PaymentStatus,
                DispenseMode = i.DispenseMode,
                TotalAmount = i.TotalAmount,
                CashierName = i.CashierName ?? i.CashierId,
                ItemsCount = i.Items.Sum(it => it.Quantity)
            }).ToList(),
            Expenses = shiftExpenses.Select(e => new ShiftCashExpenseMovementDto
            {
                Id = e.Id,
                CreatedAt = e.CreatedAt,
                CategoryName = e.CategoryName,
                Amount = e.Amount,
                Currency = e.Currency,
                Notes = e.Notes,
                CreatedBy = e.CreatedBy
            }).ToList()
        };

        return Ok(summary);
    }

    /// <summary>
    /// POST /api/pos/shifts/close
    /// Closes the active cashier shift in PostgreSQL and records Z-Report figures without double-crediting cash boxes.
    /// </summary>
    [HttpPost("shifts/close")]
    [HasPermission(Permissions.POS.ShiftsManage)]
    public async Task<ActionResult<ApiResponse<ShiftAuditRecordDto>>> CloseShift(
        [FromBody] CloseShiftApiRequest request,
        CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftAuditRecordDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var (_, actorName) = ResolveAuthenticatedActor();
            var res = await _shiftAutomation.CloseShiftManuallyAsync(tenantId.Value, request, actorName, ct);
            if (!res.Success)
            {
                return res.ErrorCode switch
                {
                    "ERR_NO_ACTIVE_SHIFT" => NotFound(res),
                    "ERR_SHIFT_ALREADY_CLOSED" => Conflict(res),
                    _ => BadRequest(res)
                };
            }

            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to close cashier shift for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// POST /api/pos/shifts/{shiftId}/reconcile
    /// Allows a manager/owner to enter ActualCountedCash on an AutoClosedPendingAudit shift and finalize its variance.
    /// </summary>
    [HttpPost("shifts/{shiftId:guid}/reconcile")]
    [HasPermission(Permissions.POS.ShiftsManage)]
    public async Task<ActionResult<ApiResponse<ShiftAuditRecordDto>>> ReconcileAutoClosedShift(
        Guid shiftId,
        [FromBody] ReconcileShiftRequest request,
        CancellationToken ct)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<ShiftAuditRecordDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var (_, actorName) = ResolveAuthenticatedActor();
            var res = await _shiftAutomation.ReconcileAutoClosedShiftAsync(tenantId.Value, shiftId, request, actorName, ct);
            if (!res.Success)
            {
                return res.ErrorCode switch
                {
                    "ERR_SHIFT_NOT_FOUND" => NotFound(res),
                    "ERR_SHIFT_ALREADY_CLOSED" => Conflict(res),
                    _ => BadRequest(res)
                };
            }

            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reconcile shift {ShiftId} for tenant {TenantId}", shiftId, tenantId.Value);
            return StatusCode(500, ApiResponse<ShiftAuditRecordDto>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }

    /// <summary>
    /// GET /api/pos/shifts/history
    /// Retrieves persisted shift history from PostgreSQL with pagination.
    /// </summary>
    [HttpGet("shifts/history")]
    [HasPermission(Permissions.POS.ShiftsManage)]
    public async Task<ActionResult<ApiResponse<List<ShiftAuditRecordDto>>>> GetShiftHistory(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var tenantId = ResolveAuthenticatedTenantId();
        if (!tenantId.HasValue)
        {
            return Unauthorized(ApiResponse<List<ShiftAuditRecordDto>>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        try
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, ct: ct);
            if (!branchAccess.Success)
            {
                return StatusCode(branchAccess.HttpStatusCode, ApiResponse<List<ShiftAuditRecordDto>>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_ACCESS_DENIED", branchAccess.Domain ?? "BRANCH"));
            }

            var res = await _shiftAutomation.GetShiftHistoryAsync(tenantId.Value, branchAccess.EffectiveBranchId, page, pageSize, ct);
            return Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get shift history for tenant {TenantId}", tenantId.Value);
            return StatusCode(500, ApiResponse<List<ShiftAuditRecordDto>>.Fail("ERR_SHIFT_SERVER_ERROR", "POS"));
        }
    }
}
