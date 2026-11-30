using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface ITenantPlanService
{
    Task<TenantSubscriptionDto?> GetSubscriptionAsync(Guid tenantId, CancellationToken ct = default);
    Task<FeatureCheckResult> CheckFeatureAccessAsync(Guid? tenantId, string featureKey, CancellationToken ct = default);
    Task<QuotaCheckResult> CheckUserQuotaAsync(Guid tenantId, CancellationToken ct = default);
    Task<QuotaCheckResult> CheckWarehouseQuotaAsync(Guid tenantId, CancellationToken ct = default);
    Task<QuotaCheckResult> CheckBranchQuotaAsync(Guid tenantId, CancellationToken ct = default);
    Task<TenantSubscriptionDto?> UpdateSubscriptionAsync(
        Guid tenantId,
        SubscriptionPlan plan,
        BillingCycle billingCycle,
        DateTime? expiresAt,
        CancellationToken ct = default);
    Dictionary<string, bool> BuildFeatureDictionary(SubscriptionPlan plan);
    PlanQuotasDto GetPlanQuotas(SubscriptionPlan plan);
    SubscriptionPlan GetRequiredPlanForFeature(string featureKey);
    SubscriptionPlan ResolveEffectivePlan(Tenant? tenant);
    BillingCycle ResolveEffectiveBillingCycle(Tenant? tenant);
}

public class TenantPlanService : ITenantPlanService
{
    private readonly AppDbContext _context;
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<TenantPlanService> _logger;

    public TenantPlanService(
        AppDbContext context,
        ILogger<TenantPlanService> logger,
        IConnectionMultiplexer? redis = null)
    {
        _context = context;
        _logger = logger;
        _redis = redis;
    }

    public PlanQuotasDto GetPlanQuotas(SubscriptionPlan plan) => PlanEntitlementsRegistry.GetQuotas(plan);

    public SubscriptionPlan GetRequiredPlanForFeature(string featureKey) => PlanEntitlementsRegistry.GetRequiredPlan(featureKey);

    public Dictionary<string, bool> BuildFeatureDictionary(SubscriptionPlan plan) => PlanEntitlementsRegistry.BuildFeatureDictionary(plan);

    public SubscriptionPlan ResolveEffectivePlan(Tenant? tenant) => PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);

    public BillingCycle ResolveEffectiveBillingCycle(Tenant? tenant)
    {
        if (tenant == null) return BillingCycle.Monthly;

        if (Enum.IsDefined(typeof(BillingCycle), tenant.BillingCycleType) && (int)tenant.BillingCycleType is >= 1 and <= 3)
        {
            if (tenant.BillingCycleType == BillingCycle.Monthly && !string.IsNullOrWhiteSpace(tenant.BillingCycle))
            {
                var raw = tenant.BillingCycle.Trim();
                if (raw.Equals("yearly", StringComparison.OrdinalIgnoreCase) || raw.Equals("annual", StringComparison.OrdinalIgnoreCase))
                    return BillingCycle.Annual;
                if (raw.Equals("lifetime", StringComparison.OrdinalIgnoreCase))
                    return BillingCycle.Lifetime;
            }
            return tenant.BillingCycleType;
        }

        return ParseBillingCycle(tenant.BillingCycle, BillingCycle.Monthly);
    }

    public static SubscriptionPlan ParsePlan(object? rawPlan, SubscriptionPlan fallback = SubscriptionPlan.Pro)
        => PlanEntitlementsRegistry.ParsePlan(rawPlan, fallback);

    public static BillingCycle ParseBillingCycle(object? rawCycle, BillingCycle fallback = BillingCycle.Monthly)
    {
        if (rawCycle == null) return fallback;

        if (rawCycle is JsonElement elem)
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var num) && Enum.IsDefined(typeof(BillingCycle), num))
            {
                return (BillingCycle)num;
            }
            if (elem.ValueKind == JsonValueKind.String)
            {
                rawCycle = elem.GetString();
            }
        }

        var text = rawCycle?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return fallback;

        if (text.Equals("yearly", StringComparison.OrdinalIgnoreCase))
            return BillingCycle.Annual;

        if (int.TryParse(text, out var parsedInt) && Enum.IsDefined(typeof(BillingCycle), parsedInt))
        {
            return (BillingCycle)parsedInt;
        }

        if (Enum.TryParse<BillingCycle>(text, ignoreCase: true, out var parsedEnum) &&
            Enum.IsDefined(typeof(BillingCycle), parsedEnum))
        {
            return parsedEnum;
        }

        return fallback;
    }

    public async Task<TenantSubscriptionDto?> GetSubscriptionAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        if (tenant == null)
        {
            return null;
        }

        var plan = ResolveEffectivePlan(tenant);
        var cycle = ResolveEffectiveBillingCycle(tenant);
        var quotas = GetPlanQuotas(plan);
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

        if (branchesCount == 0 && warehousesCount > 0)
        {
            branchesCount = 1;
        }

        return new TenantSubscriptionDto
        {
            TenantId = tenant.Id,
            TenantName = tenant.Name,
            TenantSlug = tenant.Slug,
            Plan = plan.ToString(),
            PlanType = plan,
            BillingCycle = cycle.ToString(),
            BillingCycleType = cycle,
            ExpiresAt = cycle == BillingCycle.Lifetime ? null : expiresAt,
            IsExpired = isExpired,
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
            Features = BuildFeatureDictionary(plan)
        };
    }

    public async Task<FeatureCheckResult> CheckFeatureAccessAsync(Guid? tenantId, string featureKey, CancellationToken ct = default)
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

        var currentPlan = ResolveEffectivePlan(tenant);
        var isAllowed = PlanEntitlementsRegistry.IsEntitled(currentPlan, normalizedKey);

        return new FeatureCheckResult(
            IsAllowed: isAllowed,
            FeatureKey: normalizedKey,
            CurrentPlan: PlanEntitlementsRegistry.ToCanonicalTierName(currentPlan),
            RequiredPlan: PlanEntitlementsRegistry.ToCanonicalTierName(requiredPlan));
    }

    public async Task<QuotaCheckResult> CheckUserQuotaAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        var plan = ResolveEffectivePlan(tenant);
        var quotas = GetPlanQuotas(plan);
        var activeUsersCount = await _context.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(u => u.TenantId == tenantId && u.IsActive, ct);

        if (quotas.MaxUsers.HasValue && activeUsersCount >= quotas.MaxUsers.Value)
        {
            var nextPlan = plan == SubscriptionPlan.Starter
                ? "Business"
                : nameof(SubscriptionPlan.Enterprise);

            return new QuotaCheckResult(
                IsAllowed: false,
                ErrorCode: "ERR_PLAN_LIMIT_REACHED",
                CurrentCount: activeUsersCount,
                MaxAllowed: quotas.MaxUsers.Value,
                RequiredPlan: nextPlan);
        }

        return new QuotaCheckResult(true, null, activeUsersCount, quotas.MaxUsers, null);
    }

    public async Task<QuotaCheckResult> CheckWarehouseQuotaAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        var plan = ResolveEffectivePlan(tenant);
        var quotas = GetPlanQuotas(plan);
        var activeWarehousesCount = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(w => w.TenantId == tenantId && w.IsActive, ct);

        if (quotas.MaxWarehouses.HasValue && activeWarehousesCount >= quotas.MaxWarehouses.Value)
        {
            return new QuotaCheckResult(
                IsAllowed: false,
                ErrorCode: "ERR_PLAN_LIMIT_REACHED",
                CurrentCount: activeWarehousesCount,
                MaxAllowed: quotas.MaxWarehouses.Value,
                RequiredPlan: nameof(SubscriptionPlan.Enterprise));
        }

        return new QuotaCheckResult(true, null, activeWarehousesCount, quotas.MaxWarehouses, null);
    }

    public async Task<QuotaCheckResult> CheckBranchQuotaAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        var plan = ResolveEffectivePlan(tenant);
        var quotas = GetPlanQuotas(plan);
        var activeBranchesCount = await _context.Warehouses
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(w => w.TenantId == tenantId && w.IsActive && w.Type == "STORE", ct);

        if (quotas.MaxBranches.HasValue && activeBranchesCount >= quotas.MaxBranches.Value)
        {
            return new QuotaCheckResult(
                IsAllowed: false,
                ErrorCode: "ERR_PLAN_LIMIT_REACHED",
                CurrentCount: activeBranchesCount,
                MaxAllowed: quotas.MaxBranches.Value,
                RequiredPlan: nameof(SubscriptionPlan.Enterprise));
        }

        return new QuotaCheckResult(true, null, activeBranchesCount, quotas.MaxBranches, null);
    }

    public async Task<TenantSubscriptionDto?> UpdateSubscriptionAsync(
        Guid tenantId,
        SubscriptionPlan plan,
        BillingCycle billingCycle,
        DateTime? expiresAt,
        CancellationToken ct = default)
    {
        var tenant = await _context.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant == null)
        {
            return null;
        }

        var quotas = GetPlanQuotas(plan);
        DateTime? normalizedExpiry = billingCycle == BillingCycle.Lifetime
            ? null
            : expiresAt ?? tenant.SubscriptionExpiresAt ?? tenant.ExpiresAt ?? (billingCycle == BillingCycle.Annual
                ? DateTime.UtcNow.AddYears(1)
                : DateTime.UtcNow.AddMonths(1));

        if (normalizedExpiry.HasValue && normalizedExpiry.Value.Kind != DateTimeKind.Utc)
        {
            normalizedExpiry = DateTime.SpecifyKind(normalizedExpiry.Value, DateTimeKind.Utc);
        }

        tenant.PlanType = plan;
        tenant.Plan = PlanEntitlementsRegistry.ToCanonicalTierName(plan);
        tenant.BillingCycleType = billingCycle;
        tenant.BillingCycle = billingCycle switch
        {
            BillingCycle.Annual => "yearly",
            BillingCycle.Lifetime => "lifetime",
            _ => "monthly"
        };
        tenant.SubscriptionExpiresAt = normalizedExpiry;
        if (normalizedExpiry.HasValue)
        {
            tenant.ExpiresAt = normalizedExpiry;
        }

        PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, plan, billingCycle, normalizedExpiry);

        await _context.SaveChangesAsync(ct);

        if (_redis != null)
        {
            try
            {
                var db = _redis.GetDatabase();
                await db.StringSetAsync($"tenant:{tenantId}:features", JsonSerializer.Serialize(tenant.Features), TimeSpan.FromMinutes(30));
                await db.KeyDeleteAsync($"tenant:{tenantId}:entitlements");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis cache sync warning during subscription update for {TenantId}", tenantId);
            }
        }

        return await GetSubscriptionAsync(tenantId, ct);
    }
}
