using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace ERP.Warehouse.Api.Controllers;

[ApiController]
public class TenantSubscriptionController : ControllerBase
{
    private readonly ITenantPlanService _planService;
    private readonly IFeatureGateService _featureGateService;
    private readonly ITenantProvider _tenantProvider;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<TenantSubscriptionController> _logger;

    public TenantSubscriptionController(
        ITenantPlanService planService,
        IFeatureGateService featureGateService,
        ITenantProvider tenantProvider,
        AppDbContext dbContext,
        ILogger<TenantSubscriptionController> logger)
    {
        _planService = planService;
        _featureGateService = featureGateService;
        _tenantProvider = tenantProvider;
        _dbContext = dbContext;
        _logger = logger;
    }

    private async Task<Guid?> ResolveTenantIdAsync(CancellationToken ct)
    {
        var jwtTenantId = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
        if (!string.IsNullOrWhiteSpace(jwtTenantId) && Guid.TryParse(jwtTenantId, out var parsedJwtTenantId))
        {
            return parsedJwtTenantId;
        }

        var jwtSlug = User.FindFirst("tenant_slug")?.Value;
        if (!string.IsNullOrWhiteSpace(jwtSlug))
        {
            var slugLower = jwtSlug.Trim().ToLowerInvariant();
            var dbTenantId = await _dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.Slug.ToLower() == slugLower)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(ct);
            if (dbTenantId.HasValue && dbTenantId.Value != Guid.Empty)
            {
                return dbTenantId;
            }
        }

        if (_tenantProvider.CurrentTenantId.HasValue && _tenantProvider.CurrentTenantId.Value != Guid.Empty)
        {
            return _tenantProvider.CurrentTenantId;
        }

        var providerSlug = _tenantProvider.CurrentTenantSlug;
        if (!string.IsNullOrWhiteSpace(providerSlug))
        {
            var slugLower = providerSlug.Trim().ToLowerInvariant();
            return await _dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.Slug.ToLower() == slugLower)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(ct);
        }

        return null;
    }

    [Authorize]
    [HttpGet("/api/tenant/entitlements")]
    [HttpGet("/api/v1/tenant/entitlements")]
    public async Task<ActionResult<ApiResponse<TenantEntitlementsDto>>> GetEntitlements(CancellationToken ct)
    {
        var tenantId = await ResolveTenantIdAsync(ct);
        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            var dto = await _featureGateService.GetEntitlementsAsync(tenantId.Value, ct);
            if (dto != null)
            {
                return Ok(ApiResponse<TenantEntitlementsDto>.Ok(dto));
            }
        }

        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            var quotas = PlanEntitlementsRegistry.GetQuotas(SubscriptionPlan.Enterprise);
            var superFeatures = PlanFeatureKeys.AllKeys.ToDictionary(
                k => k,
                k => new FeatureEntitlementItemDto(
                    Entitled: true,
                    Enabled: true,
                    RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(PlanEntitlementsRegistry.GetRequiredPlan(k))),
                StringComparer.Ordinal);

            return Ok(ApiResponse<TenantEntitlementsDto>.Ok(new TenantEntitlementsDto
            {
                TenantId = Guid.Empty,
                PlanTier = "Enterprise",
                Plan = nameof(SubscriptionPlan.Enterprise),
                PlanType = SubscriptionPlan.Enterprise,
                BillingCycle = nameof(ERP.Warehouse.Api.Models.BillingCycle.Lifetime),
                ExpiresAt = null,
                IsExpired = false,
                MaxUsers = quotas.MaxUsers,
                MaxWarehouses = quotas.MaxWarehouses,
                MaxBranches = quotas.MaxBranches,
                MonthlyAiRequests = quotas.MonthlyAiRequests,
                Usage = new TenantSubscriptionUsageDto { MonthlyAiRequests = quotas.MonthlyAiRequests },
                Features = superFeatures
            }));
        }

        var fallbackSlug = User.FindFirst("tenant_slug")?.Value ?? _tenantProvider.CurrentTenantSlug;
        if (!string.IsNullOrWhiteSpace(fallbackSlug))
        {
            var inMemoryTenant = AuthController.GetTenantRecordBySlug(fallbackSlug);
            if (inMemoryTenant != null)
            {
                var plan = PlanEntitlementsRegistry.ParsePlan(inMemoryTenant.Plan, SubscriptionPlan.Pro);
                var quotas = PlanEntitlementsRegistry.GetQuotas(plan);
                var inMemFeatures = PlanFeatureKeys.AllKeys.ToDictionary(
                    k => k,
                    k => new FeatureEntitlementItemDto(
                        Entitled: PlanEntitlementsRegistry.IsEntitled(plan, k),
                        Enabled: PlanEntitlementsRegistry.IsEntitled(plan, k),
                        RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(PlanEntitlementsRegistry.GetRequiredPlan(k))),
                    StringComparer.Ordinal);

                return Ok(ApiResponse<TenantEntitlementsDto>.Ok(new TenantEntitlementsDto
                {
                    TenantId = Guid.TryParse(inMemoryTenant.Id, out var parsed) ? parsed : Guid.Empty,
                    PlanTier = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
                    Plan = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
                    PlanType = plan,
                    BillingCycle = nameof(ERP.Warehouse.Api.Models.BillingCycle.Monthly),
                    ExpiresAt = inMemoryTenant.ExpiresAt,
                    IsExpired = inMemoryTenant.ExpiresAt < DateTime.UtcNow,
                    MaxUsers = quotas.MaxUsers,
                    MaxWarehouses = quotas.MaxWarehouses,
                    MaxBranches = quotas.MaxBranches,
                    MonthlyAiRequests = quotas.MonthlyAiRequests,
                    Usage = new TenantSubscriptionUsageDto
                    {
                        UsersCount = 1,
                        MaxUsers = quotas.MaxUsers,
                        WarehousesCount = 1,
                        MaxWarehouses = quotas.MaxWarehouses,
                        BranchesCount = 1,
                        MaxBranches = quotas.MaxBranches,
                        MonthlyAiRequests = quotas.MonthlyAiRequests
                    },
                    Features = inMemFeatures
                }));
            }
        }

        return NotFound(ApiResponse<TenantEntitlementsDto>.Fail("ERR_TENANT_NOT_FOUND", "SUBSCRIPTION"));
    }

    [Authorize]
    [HasPermission(Permissions.System.SettingsManage)]
    [HttpPut("/api/tenant/entitlements/visibility")]
    [HttpPut("/api/v1/tenant/entitlements/visibility")]
    public async Task<ActionResult<ApiResponse<TenantEntitlementsDto>>> UpdateUiVisibility(
        [FromBody] UpdateUiVisibilityRequestDto request,
        CancellationToken ct)
    {
        var tenantId = await ResolveTenantIdAsync(ct);
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<TenantEntitlementsDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        if (request?.Visibility == null || request.Visibility.Count == 0)
        {
            return BadRequest(ApiResponse<TenantEntitlementsDto>.Fail("ERR_INVALID_PAYLOAD", "SUBSCRIPTION"));
        }

        var (updated, errorCode) = await _featureGateService.UpdateUiVisibilityAsync(tenantId.Value, request.Visibility, ct);
        if (!string.IsNullOrWhiteSpace(errorCode))
        {
            var status = errorCode == "ERR_PLAN_FEATURE_LOCKED"
                ? StatusCodes.Status403Forbidden
                : errorCode == "ERR_TENANT_NOT_FOUND"
                    ? StatusCodes.Status404NotFound
                    : StatusCodes.Status400BadRequest;
            return StatusCode(status, ApiResponse<TenantEntitlementsDto>.Fail(errorCode, "SUBSCRIPTION"));
        }

        return Ok(ApiResponse<TenantEntitlementsDto>.Ok(updated!));
    }

    [Authorize]
    [HttpGet("/api/tenant/subscription")]
    [HttpGet("/api/v1/tenant/subscription")]
    public async Task<ActionResult<ApiResponse<TenantSubscriptionDto>>> GetCurrentSubscription(CancellationToken ct)
    {
        var tenantId = _tenantProvider.CurrentTenantId;
        var tenantSlug = _tenantProvider.CurrentTenantSlug
            ?? User.FindFirst("tenant_slug")?.Value;

        if ((!tenantId.HasValue || tenantId.Value == Guid.Empty) && !string.IsNullOrWhiteSpace(tenantSlug))
        {
            var slugLower = tenantSlug!.Trim().ToLowerInvariant();
            tenantId = await _dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.Slug.ToLower() == slugLower)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(ct);
        }

        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            var dto = await _planService.GetSubscriptionAsync(tenantId.Value, ct);
            if (dto != null)
            {
                return Ok(ApiResponse<TenantSubscriptionDto>.Ok(dto));
            }
        }

        // Demo / PlatformSuperAdmin fallback without DB tenant row
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        if (string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            var quotas = _planService.GetPlanQuotas(SubscriptionPlan.Enterprise);
            return Ok(ApiResponse<TenantSubscriptionDto>.Ok(new TenantSubscriptionDto
            {
                TenantId = Guid.Empty,
                TenantName = "Platform",
                TenantSlug = "platform",
                Plan = nameof(SubscriptionPlan.Enterprise),
                PlanType = SubscriptionPlan.Enterprise,
                BillingCycle = nameof(ERP.Warehouse.Api.Models.BillingCycle.Lifetime),
                BillingCycleType = ERP.Warehouse.Api.Models.BillingCycle.Lifetime,
                ExpiresAt = null,
                IsExpired = false,
                Usage = new TenantSubscriptionUsageDto
                {
                    MonthlyAiRequests = quotas.MonthlyAiRequests
                },
                Features = _planService.BuildFeatureDictionary(SubscriptionPlan.Enterprise)
            }));
        }

        if (!string.IsNullOrWhiteSpace(tenantSlug))
        {
            var inMemoryTenant = AuthController.GetTenantRecordBySlug(tenantSlug);
            if (inMemoryTenant != null)
            {
                var plan = TenantPlanService.ParsePlan(inMemoryTenant.Plan, SubscriptionPlan.Pro);
                var quotas = _planService.GetPlanQuotas(plan);
                return Ok(ApiResponse<TenantSubscriptionDto>.Ok(new TenantSubscriptionDto
                {
                    TenantId = Guid.TryParse(inMemoryTenant.Id, out var parsed) ? parsed : Guid.Empty,
                    TenantName = inMemoryTenant.Name,
                    TenantSlug = inMemoryTenant.Slug,
                    Plan = plan.ToString(),
                    PlanType = plan,
                    BillingCycle = nameof(ERP.Warehouse.Api.Models.BillingCycle.Monthly),
                    BillingCycleType = ERP.Warehouse.Api.Models.BillingCycle.Monthly,
                    ExpiresAt = inMemoryTenant.ExpiresAt,
                    IsExpired = inMemoryTenant.ExpiresAt < DateTime.UtcNow,
                    Usage = new TenantSubscriptionUsageDto
                    {
                        UsersCount = 1,
                        MaxUsers = quotas.MaxUsers,
                        WarehousesCount = 1,
                        MaxWarehouses = quotas.MaxWarehouses,
                        BranchesCount = 1,
                        MaxBranches = quotas.MaxBranches,
                        AiRequestsThisMonth = 0,
                        MonthlyAiRequests = quotas.MonthlyAiRequests
                    },
                    Features = _planService.BuildFeatureDictionary(plan)
                }));
            }
        }

        return NotFound(ApiResponse<TenantSubscriptionDto>.Fail("ERR_TENANT_NOT_FOUND", "SUBSCRIPTION"));
    }

    [Authorize]
    [HttpPut("/api/admin/tenants/{tenantId:guid}/subscription")]
    [HttpPut("/api/v1/admin/tenants/{tenantId:guid}/subscription")]
    [HttpPut("/api/super-admin/tenants/{tenantId:guid}/subscription")]
    [HttpPut("/api/v1/super-admin/tenants/{tenantId:guid}/subscription")]
    public async Task<ActionResult<ApiResponse<TenantSubscriptionDto>>> UpdateTenantSubscription(
        [FromRoute] Guid tenantId,
        [FromBody] UpdateTenantSubscriptionRequestDto request,
        CancellationToken ct)
    {
        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value;
        var isAuthorizedAdmin = _tenantProvider.IsPlatformSuperAdmin ||
            string.Equals(role, nameof(UserRole.PlatformSuperAdmin), StringComparison.OrdinalIgnoreCase);

        if (!isAuthorizedAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<TenantSubscriptionDto>.Fail("ERR_FORBIDDEN_PERMISSION_DENIED", "SUBSCRIPTION"));
        }

        if (request == null)
        {
            return BadRequest(ApiResponse<TenantSubscriptionDto>.Fail("ERR_INVALID_PAYLOAD", "SUBSCRIPTION"));
        }

        var parsedPlan = TenantPlanService.ParsePlan(request.Plan, SubscriptionPlan.Pro);
        var parsedCycle = TenantPlanService.ParseBillingCycle(request.BillingCycle, BillingCycle.Monthly);

        try
        {
            var updated = await _planService.UpdateSubscriptionAsync(
                tenantId,
                parsedPlan,
                parsedCycle,
                request.ExpiresAt,
                ct);

            if (updated == null)
            {
                return NotFound(ApiResponse<TenantSubscriptionDto>.Fail("ERR_TENANT_NOT_FOUND", "SUBSCRIPTION"));
            }

            return Ok(ApiResponse<TenantSubscriptionDto>.Ok(updated));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating subscription for tenant {TenantId}", tenantId);
            return StatusCode(500, ApiResponse<TenantSubscriptionDto>.Fail("ERR_SUBSCRIPTION_UPDATE_FAILED", "SUBSCRIPTION"));
        }
    }

    [Authorize]
    [HttpGet("/api/tenant/tax-settings")]
    [HttpGet("/api/v1/tenant/tax-settings")]
    public async Task<ActionResult<ApiResponse<TenantTaxSettingsDto>>> GetTaxSettings(CancellationToken ct)
    {
        var tenantId = await ResolveTenantIdAsync(ct);
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<TenantTaxSettingsDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId.Value)
            .Select(t => new TenantTaxSettingsDto(t.IsTaxEnabled, t.TaxRate))
            .FirstOrDefaultAsync(ct);

        if (tenant == null)
        {
            return NotFound(ApiResponse<TenantTaxSettingsDto>.Fail("ERR_TENANT_NOT_FOUND", "SETTINGS"));
        }

        return Ok(ApiResponse<TenantTaxSettingsDto>.Ok(tenant));
    }

    [HasPermission(Permissions.System.SettingsManage)]
    [HttpPut("/api/tenant/tax-settings")]
    [HttpPut("/api/v1/tenant/tax-settings")]
    public async Task<ActionResult<ApiResponse<TenantTaxSettingsDto>>> UpdateTaxSettings(
        [FromBody] TenantTaxSettingsDto request,
        CancellationToken ct)
    {
        var tenantId = await ResolveTenantIdAsync(ct);
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<TenantTaxSettingsDto>.Fail("ERR_TENANT_REQUIRED", "AUTH"));
        }

        if (request == null || request.TaxRate < 0m || request.TaxRate > 100m)
        {
            return BadRequest(ApiResponse<TenantTaxSettingsDto>.Fail("ERR_INVALID_TAX_RATE", "SETTINGS"));
        }

        var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);
        if (tenant == null)
        {
            return NotFound(ApiResponse<TenantTaxSettingsDto>.Fail("ERR_TENANT_NOT_FOUND", "SETTINGS"));
        }

        tenant.IsTaxEnabled = request.IsTaxEnabled;
        tenant.TaxRate = Math.Round(request.TaxRate, 2, MidpointRounding.AwayFromZero);
        tenant.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(ct);

        return Ok(ApiResponse<TenantTaxSettingsDto>.Ok(new TenantTaxSettingsDto(tenant.IsTaxEnabled, tenant.TaxRate)));
    }
}

public sealed record TenantTaxSettingsDto(bool IsTaxEnabled, decimal TaxRate);
