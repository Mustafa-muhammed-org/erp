using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IPlanEntitlementResolver
{
    AuthEntitlementsDto ResolveForTenant(Tenant tenant);
    Task<AuthEntitlementsDto?> ResolveByTenantIdAsync(Guid tenantId, CancellationToken ct = default);
}

public sealed class PlanEntitlementResolver : IPlanEntitlementResolver
{
    private readonly AppDbContext _context;

    public PlanEntitlementResolver(AppDbContext context)
    {
        _context = context;
    }

    public AuthEntitlementsDto ResolveForTenant(Tenant tenant)
    {
        var effectivePlan = PlanEntitlementsRegistry.ResolveEffectivePlan(tenant);
        var tierName = PlanEntitlementsRegistry.ToCanonicalTierName(effectivePlan);
        var quotas = PlanEntitlementsRegistry.GetQuotas(effectivePlan);
        var visibility = tenant.UiVisibility ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var features = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in PlanFeatureKeys.AllKeys)
        {
            var isEnterprise = effectivePlan == SubscriptionPlan.Enterprise;
            var entitled = isEnterprise || PlanEntitlementsRegistry.IsEntitled(effectivePlan, key);
            var enabled = isEnterprise
                ? true
                : entitled && (!visibility.TryGetValue(key, out var vis) || vis);
            features[key] = enabled;
        }

        // Also include canonical alias keys so frontend lookup works with either naming convention
        features[PlanFeatureKeys.Warehouse2DLayout] = features[PlanFeatureKeys.FloorPlan2D];
        features[PlanFeatureKeys.CustomerLoyalty] = features[PlanFeatureKeys.LoyaltyPoints];
        features[PlanFeatureKeys.LoyaltyPushNotifications] = features[PlanFeatureKeys.LoyaltyPoints];
        features[PlanFeatureKeys.InstallmentSales] = features[PlanFeatureKeys.Installments];
        features[PlanFeatureKeys.PartnerProfitSharing] = features[PlanFeatureKeys.PartnersAndProfitShare];
        features[PlanFeatureKeys.FullAuditLog] = features[PlanFeatureKeys.AuditLog];
        features[PlanFeatureKeys.AdvancedReports] = features[PlanFeatureKeys.OfficialExportReports];
        features[PlanFeatureKeys.ThermalAndA4Printing] = features[PlanFeatureKeys.Pos];

        var authQuotas = new AuthQuotasDto(
            MaxBranches: effectivePlan == SubscriptionPlan.Enterprise && tenant.MaxBranches <= 1 ? -1 : (quotas.MaxBranches ?? -1),
            MaxUsers: effectivePlan == SubscriptionPlan.Enterprise && tenant.MaxUsers <= 5 ? -1 : (quotas.MaxUsers ?? -1),
            MaxWarehouses: effectivePlan == SubscriptionPlan.Enterprise ? -1 : (quotas.MaxWarehouses ?? -1)
        );

        return new AuthEntitlementsDto(
            PlanTier: tierName,
            Features: features,
            Quotas: authQuotas
        );
    }

    public async Task<AuthEntitlementsDto?> ResolveByTenantIdAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);

        return tenant == null ? null : ResolveForTenant(tenant);
    }
}
