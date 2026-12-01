using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IFeatureGateService
{
    Task<TenantEntitlementsDto?> GetEntitlementsAsync(Guid tenantId, CancellationToken ct = default);
    Task<FeatureCheckResult> CheckFeatureEntitlementAsync(Guid? tenantId, string featureKey, CancellationToken ct = default);
    Task<(TenantEntitlementsDto? Result, string? ErrorCode)> UpdateUiVisibilityAsync(
        Guid tenantId,
        Dictionary<string, bool> visibility,
        CancellationToken ct = default);
    Task InvalidateTenantCacheAsync(Guid tenantId, CompanyFeatures? features = null);
}

public class FeatureGateService : IFeatureGateService
{
    private readonly AppDbContext _context;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<FeatureGateService> _logger;

    public FeatureGateService(
        AppDbContext context,
        ILogger<FeatureGateService> logger,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _logger = logger;
        _redis = redis;
    }

    public async Task<TenantEntitlementsDto?> GetEntitlementsAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        if (tenant == null)
        {
            return null;
        }

        var plan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
        var quotas = PlanEntitlementsRegistry.GetQuotas(plan);
        var cycle = TenantPlanService.ParseBillingCycle(tenant.BillingCycle, tenant.BillingCycleType);
        var expiresAt = tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt;
        var isExpired = cycle != BillingCycle.Lifetime && expiresAt.HasValue && expiresAt.Value < DateTime.UtcNow;

        var usersCount = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(u => u.TenantId == tenantId && u.IsActive, ct);

        var warehousesCount = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(w => w.TenantId == tenantId && w.IsActive, ct);

        var branchesCount = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(w => w.TenantId == tenantId && w.IsActive && w.Type == "STORE", ct);

        var visibility = tenant.UiVisibility ?? new Dictionary<string, bool>(StringComparer.Ordinal);
        var featureMap = new Dictionary<string, FeatureEntitlementItemDto>(StringComparer.Ordinal);

        foreach (var key in PlanFeatureKeys.AllKeys)
        {
            var requiredPlan = PlanEntitlementsRegistry.GetRequiredPlan(key);
            var entitled = PlanEntitlementsRegistry.IsEntitled(plan, key);
            var enabled = plan == SubscriptionPlan.Enterprise
                ? true
                : entitled && (visibility.TryGetValue(key, out var visiblePref) ? visiblePref : true);

            featureMap[key] = new FeatureEntitlementItemDto(
                Entitled: entitled,
                Enabled: enabled,
                RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(requiredPlan));
        }

        return new TenantEntitlementsDto
        {
            TenantId = tenant.Id,
            PlanTier = PlanEntitlementsRegistry.ToCanonicalTierName(plan),
            Plan = plan.ToString(),
            PlanType = plan,
            BillingCycle = cycle.ToString(),
            ExpiresAt = expiresAt,
            IsExpired = isExpired,
            MaxUsers = quotas.MaxUsers,
            MaxWarehouses = quotas.MaxWarehouses,
            MaxBranches = quotas.MaxBranches,
            MonthlyAiRequests = quotas.MonthlyAiRequests,
            Usage = new TenantSubscriptionUsageDto
            {
                UsersCount = usersCount,
                MaxUsers = quotas.MaxUsers,
                WarehousesCount = warehousesCount,
                MaxWarehouses = quotas.MaxWarehouses,
                BranchesCount = branchesCount,
                MaxBranches = quotas.MaxBranches,
                AiRequestsThisMonth = 0,
                MonthlyAiRequests = quotas.MonthlyAiRequests
            },
            Features = featureMap
        };
    }

    public async Task<FeatureCheckResult> CheckFeatureEntitlementAsync(Guid? tenantId, string featureKey, CancellationToken ct = default)
    {
        var normalizedKey = PlanEntitlementsRegistry.NormalizeFeatureKey(featureKey);
        var requiredPlan = PlanEntitlementsRegistry.GetRequiredPlan(normalizedKey);

        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return new FeatureCheckResult(
                IsAllowed: true,
                FeatureKey: normalizedKey,
                CurrentPlan: nameof(SubscriptionPlan.Enterprise),
                RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(requiredPlan));
        }

        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId.Value, ct);

        var currentPlan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
        var entitled = PlanEntitlementsRegistry.IsEntitled(currentPlan, normalizedKey);

        return new FeatureCheckResult(
            IsAllowed: entitled,
            FeatureKey: normalizedKey,
            CurrentPlan: PlanEntitlementsRegistry.ToCanonicalTierName(currentPlan),
            RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(requiredPlan));
    }

    public async Task<(TenantEntitlementsDto? Result, string? ErrorCode)> UpdateUiVisibilityAsync(
        Guid tenantId,
        Dictionary<string, bool> visibility,
        CancellationToken ct = default)
    {
        var tenant = await _context.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant == null)
        {
            return (null, "ERR_TENANT_NOT_FOUND");
        }

        var plan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
        var nextVisibility = tenant.UiVisibility != null
            ? new Dictionary<string, bool>(tenant.UiVisibility, StringComparer.Ordinal)
            : new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var kv in visibility)
        {
            var normalizedKey = PlanEntitlementsRegistry.NormalizeFeatureKey(kv.Key);
            if (!PlanFeatureKeys.AllKeys.Contains(normalizedKey, StringComparer.Ordinal))
            {
                return (null, "ERR_UNKNOWN_FEATURE_KEY");
            }

            if (kv.Value && !PlanEntitlementsRegistry.IsEntitled(plan, normalizedKey))
            {
                return (null, "ERR_PLAN_FEATURE_LOCKED");
            }

            nextVisibility[normalizedKey] = kv.Value;
        }

        // Sync CompanyFeatures toggleable booleans alongside UI visibility so legacy consumers stay consistent
        var syncedFeatures = tenant.Features?.Clone() ?? new CompanyFeatures();
        void ApplyCompanyFlag(string key, Action<bool> setter)
        {
            if (nextVisibility.TryGetValue(key, out var val))
            {
                setter(PlanEntitlementsRegistry.IsEntitled(plan, key) && val);
            }
        }
        ApplyCompanyFlag(PlanFeatureKeys.SerialTracking, v => syncedFeatures.EnableSerialNumbers = v);
        ApplyCompanyFlag(PlanFeatureKeys.Installments, v => syncedFeatures.EnableInstallments = v);
        ApplyCompanyFlag(PlanFeatureKeys.Quotations, v => syncedFeatures.EnableQuotations = v);
        ApplyCompanyFlag(PlanFeatureKeys.VolumePricingAndBundles, v => syncedFeatures.EnablePriceLists = v);
        ApplyCompanyFlag(PlanFeatureKeys.MultiCurrency, v => syncedFeatures.EnableMultiCurrency = v);
        ApplyCompanyFlag(PlanFeatureKeys.MultiWarehouse, v => syncedFeatures.MultiWarehouse = v);
        ApplyCompanyFlag(PlanFeatureKeys.Variants, v => syncedFeatures.EnableVariants = v);
        ApplyCompanyFlag(PlanFeatureKeys.ExpiryDates, v => syncedFeatures.EnableExpiryDates = v);
        ApplyCompanyFlag(PlanFeatureKeys.BarcodeScales, v => syncedFeatures.EnableBarcodeScales = v);

        tenant.UiVisibility = nextVisibility;
        tenant.Features = syncedFeatures;
        tenant.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
        await InvalidateTenantCacheAsync(tenantId, syncedFeatures);

        var refreshed = await GetEntitlementsAsync(tenantId, ct);
        return (refreshed, null);
    }

    public async Task InvalidateTenantCacheAsync(Guid tenantId, CompanyFeatures? features = null)
    {
        if (_redis == null)
        {
            return;
        }

        try
        {
            var db = _redis.GetDatabase();
            if (features != null)
            {
                await db.StringSetAsync($"tenant:{tenantId}:features", JsonSerializer.Serialize(features), TimeSpan.FromMinutes(30));
            }
            else
            {
                await db.KeyDeleteAsync($"tenant:{tenantId}:features");
            }
            await db.KeyDeleteAsync($"tenant:{tenantId}:entitlements");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache sync warning for tenant {TenantId}", tenantId);
        }
    }
}
