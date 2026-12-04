using System.Text.Json;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// Single authoritative tier-to-feature entitlement matrix and limit registry.
/// Maps Starter, Business (enum Pro=2), and Enterprise tiers consistently across backend gates and UI state.
/// </summary>
public static class PlanEntitlementsRegistry
{
    private static readonly HashSet<string> StarterFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        PlanFeatureKeys.Pos,
        PlanFeatureKeys.Shifts,
        PlanFeatureKeys.CashAndCreditSales,
        PlanFeatureKeys.Returns,
        PlanFeatureKeys.Purchases,
        PlanFeatureKeys.Suppliers,
        PlanFeatureKeys.BasicInventoryAndFifo,
        PlanFeatureKeys.SingleCashbox,
        PlanFeatureKeys.Expenses,
        PlanFeatureKeys.Vouchers,
        PlanFeatureKeys.SecurityAndCostMasking,
        PlanFeatureKeys.BasicReports,
        PlanFeatureKeys.CashRounding250,
        PlanFeatureKeys.CreditLimits
    };

    private static readonly HashSet<string> BusinessFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        PlanFeatureKeys.AutoShifts,
        PlanFeatureKeys.AiInvoiceScanner,
        PlanFeatureKeys.AiExecutiveAdvisor,
        PlanFeatureKeys.FloorPlan2D,
        PlanFeatureKeys.ShelvesOrganizer,
        PlanFeatureKeys.SerialTracking,
        PlanFeatureKeys.MaintenanceWorkshop,
        PlanFeatureKeys.Installments,
        PlanFeatureKeys.WhatsAppSharing,
        PlanFeatureKeys.Quotations,
        PlanFeatureKeys.VolumePricingAndBundles,
        PlanFeatureKeys.LoyaltyPoints,
        PlanFeatureKeys.MultiCurrency,
        PlanFeatureKeys.MultipleBanksAndCashboxes,
        PlanFeatureKeys.Variants,
        PlanFeatureKeys.ExpiryDates,
        PlanFeatureKeys.BarcodeScales
    };

    private static readonly HashSet<string> EnterpriseFeatures = new(StringComparer.OrdinalIgnoreCase)
    {
        PlanFeatureKeys.MultiWarehouse,
        PlanFeatureKeys.WarehouseTransfers,
        PlanFeatureKeys.MultiBranch,
        PlanFeatureKeys.PartnersAndProfitShare,
        PlanFeatureKeys.SalesRepCommissions,
        PlanFeatureKeys.AuditLog,
        PlanFeatureKeys.PurchaseOrders,
        PlanFeatureKeys.DispatchOrders,
        PlanFeatureKeys.OfficialExportReports,
        PlanFeatureKeys.SelfServiceBackup
    };

    public static PlanQuotasDto GetQuotas(SubscriptionPlan plan) => plan switch
    {
        SubscriptionPlan.Starter => new PlanQuotasDto(MaxBranches: 1, MaxWarehouses: 1, MaxUsers: 2, MonthlyAiRequests: 0),
        SubscriptionPlan.Pro => new PlanQuotasDto(MaxBranches: 1, MaxWarehouses: 1, MaxUsers: 5, MonthlyAiRequests: 150),
        SubscriptionPlan.Enterprise => new PlanQuotasDto(MaxBranches: null, MaxWarehouses: null, MaxUsers: null, MonthlyAiRequests: 1000),
        _ => new PlanQuotasDto(MaxBranches: 1, MaxWarehouses: 1, MaxUsers: 5, MonthlyAiRequests: 150)
    };

    public static string ToCanonicalTierName(SubscriptionPlan plan) => plan switch
    {
        SubscriptionPlan.Starter => "Starter",
        SubscriptionPlan.Pro => "Business",
        SubscriptionPlan.Enterprise => "Enterprise",
        _ => "Business"
    };

    public static SubscriptionPlan ParsePlan(object? rawPlan, SubscriptionPlan fallback = SubscriptionPlan.Pro)
    {
        if (rawPlan == null) return fallback;

        if (rawPlan is JsonElement elem)
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var num) && Enum.IsDefined(typeof(SubscriptionPlan), num))
            {
                return (SubscriptionPlan)num;
            }
            if (elem.ValueKind == JsonValueKind.String)
            {
                rawPlan = elem.GetString();
            }
        }

        var text = rawPlan?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return fallback;

        if (text.Equals("Business", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("Pro", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("باقة الأعمال", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("الأعمال", StringComparison.OrdinalIgnoreCase))
        {
            return SubscriptionPlan.Pro;
        }

        if (text.Equals("Starter", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("Basic", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("البداية", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("الأساسية", StringComparison.OrdinalIgnoreCase))
        {
            return SubscriptionPlan.Starter;
        }

        if (text.Equals("Enterprise", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("باقة المؤسسات", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("المؤسسات", StringComparison.OrdinalIgnoreCase))
        {
            return SubscriptionPlan.Enterprise;
        }

        if (int.TryParse(text, out var parsedInt) && Enum.IsDefined(typeof(SubscriptionPlan), parsedInt))
        {
            return (SubscriptionPlan)parsedInt;
        }

        if (Enum.TryParse<SubscriptionPlan>(text, ignoreCase: true, out var parsedEnum) &&
            Enum.IsDefined(typeof(SubscriptionPlan), parsedEnum))
        {
            return parsedEnum;
        }

        return fallback;
    }

    public static SubscriptionPlan ResolveEffectivePlan(Tenant? tenant)
    {
        if (tenant == null) return SubscriptionPlan.Pro;

        var parsedFromName = !string.IsNullOrWhiteSpace(tenant.Plan)
            ? ParsePlan(tenant.Plan, SubscriptionPlan.Pro)
            : (SubscriptionPlan?)null;

        if (Enum.IsDefined(typeof(SubscriptionPlan), tenant.PlanType) && (int)tenant.PlanType is >= 1 and <= 3)
        {
            if (tenant.PlanType == SubscriptionPlan.Pro && parsedFromName.HasValue && parsedFromName.Value != SubscriptionPlan.Pro)
            {
                return parsedFromName.Value;
            }
            return tenant.PlanType;
        }

        return parsedFromName ?? SubscriptionPlan.Pro;
    }

    public static string NormalizeFeatureKey(string featureKey)
    {
        var found = PlanFeatureKeys.AllKeys.FirstOrDefault(k => string.Equals(k, featureKey, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(found))
        {
            return found;
        }

        return featureKey.Trim() switch
        {
            var k when k.Equals("FloorPlan", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.FloorPlan2D,
            var k when k.Equals(PlanFeatureKeys.Warehouse2DLayout, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.FloorPlan2D,
            var k when k.Equals("Shelves", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.ShelvesOrganizer,
            var k when k.Equals("AiScanner", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.AiInvoiceScanner,
            var k when k.Equals("Workshop", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.MaintenanceWorkshop,
            var k when k.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.WhatsAppSharing,
            var k when k.Equals("Partners", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.PartnersAndProfitShare,
            var k when k.Equals(PlanFeatureKeys.PartnerProfitSharing, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.PartnersAndProfitShare,
            var k when k.Equals("Commissions", StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.SalesRepCommissions,
            var k when k.Equals(PlanFeatureKeys.CustomerLoyalty, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.LoyaltyPoints,
            var k when k.Equals(PlanFeatureKeys.LoyaltyPushNotifications, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.LoyaltyPoints,
            var k when k.Equals(PlanFeatureKeys.InstallmentSales, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.Installments,
            var k when k.Equals(PlanFeatureKeys.FullAuditLog, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.AuditLog,
            var k when k.Equals(PlanFeatureKeys.AdvancedReports, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.OfficialExportReports,
            var k when k.Equals(PlanFeatureKeys.ThermalAndA4Printing, StringComparison.OrdinalIgnoreCase) => PlanFeatureKeys.Pos,
            _ => featureKey.Trim()
        };
    }

    public static SubscriptionPlan GetRequiredPlan(string featureKey)
    {
        var normalized = NormalizeFeatureKey(featureKey);
        if (StarterFeatures.Contains(normalized))
        {
            return SubscriptionPlan.Starter;
        }
        if (EnterpriseFeatures.Contains(normalized))
        {
            return SubscriptionPlan.Enterprise;
        }
        if (BusinessFeatures.Contains(normalized))
        {
            return SubscriptionPlan.Pro;
        }
        return SubscriptionPlan.Enterprise;
    }

    public static bool IsEntitled(SubscriptionPlan plan, string featureKey)
    {
        // Enterprise Override Rule: 100% of platform features unconditionally entitled
        if (plan == SubscriptionPlan.Enterprise)
        {
            return true;
        }

        var required = GetRequiredPlan(featureKey);
        return (int)plan >= (int)required;
    }

    public static Dictionary<string, bool> BuildFeatureDictionary(SubscriptionPlan plan)
    {
        var dict = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var key in PlanFeatureKeys.AllKeys)
        {
            dict[key] = IsEntitled(plan, key);
        }
        return dict;
    }

    /// <summary>
    /// Synchronizes CompanyFeatures and quota columns cleanly to match the target plan tier.
    /// Ensures Enterprise unlocks all CompanyFeatures flags and Starter locks higher-tier flags.
    /// </summary>
    public static CompanyFeatures SyncCompanyFeaturesForPlan(CompanyFeatures? existing, SubscriptionPlan plan)
    {
        var features = existing?.Clone() ?? new CompanyFeatures();
        var quotas = GetQuotas(plan);

        features.EnablePOS = true;
        features.EnablePurchaseReturns = true;
        features.EnableExpenses = true;
        features.EnableCreditLimits = true;
        features.MaxWarehouses = quotas.MaxWarehouses ?? 9999;

        if (plan == SubscriptionPlan.Enterprise)
        {
            features.MultiWarehouse = true;
            features.EnableInstallments = true;
            features.EnableSerialNumbers = true;
            features.EnableVariants = true;
            features.EnableMultiCurrency = true;
            features.EnableBarcodeScales = true;
            features.EnableExpiryDates = true;
            features.EnableQuotations = true;
            features.EnablePriceLists = true;
        }
        else if (plan == SubscriptionPlan.Pro)
        {
            features.MultiWarehouse = false;
            features.EnableInstallments = true;
            features.EnableSerialNumbers = true;
            features.EnableVariants = true;
            features.EnableMultiCurrency = true;
            features.EnableBarcodeScales = true;
            features.EnableExpiryDates = true;
            features.EnableQuotations = true;
            features.EnablePriceLists = true;
        }
        else
        {
            features.MultiWarehouse = false;
            features.EnableInstallments = false;
            features.EnableSerialNumbers = false;
            features.EnableVariants = false;
            features.EnableMultiCurrency = false;
            features.EnableBarcodeScales = false;
            features.EnableExpiryDates = false;
            features.EnableQuotations = false;
            features.EnablePriceLists = false;
        }

        return features;
    }

    public static void ApplyPlanToTenant(Tenant tenant, SubscriptionPlan plan, BillingCycle? billingCycle = null, DateTime? expiresAt = null)
    {
        var quotas = GetQuotas(plan);
        tenant.PlanType = plan;
        tenant.Plan = ToCanonicalTierName(plan);

        if (billingCycle.HasValue)
        {
            tenant.BillingCycleType = billingCycle.Value;
            tenant.BillingCycle = billingCycle.Value switch
            {
                BillingCycle.Annual => "yearly",
                BillingCycle.Lifetime => "lifetime",
                _ => "monthly"
            };
        }

        if (expiresAt.HasValue)
        {
            var utc = expiresAt.Value.Kind == DateTimeKind.Utc
                ? expiresAt.Value
                : DateTime.SpecifyKind(expiresAt.Value, DateTimeKind.Utc);
            tenant.SubscriptionExpiresAt = utc;
            tenant.ExpiresAt = utc;
        }

        tenant.MaxBranches = quotas.MaxBranches ?? 9999;
        tenant.MaxUsers = quotas.MaxUsers ?? 9999;
        tenant.Features = SyncCompanyFeaturesForPlan(tenant.Features, plan);

        if (plan == SubscriptionPlan.Enterprise)
        {
            // Enterprise unlocks 100% of features unconditionally; clear any leftover UI visibility locks
            tenant.UiVisibility = new Dictionary<string, bool>(StringComparer.Ordinal);
        }
        else if (tenant.UiVisibility != null && tenant.UiVisibility.Count > 0)
        {
            var cleaned = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var kv in tenant.UiVisibility)
            {
                var key = NormalizeFeatureKey(kv.Key);
                if (IsEntitled(plan, key))
                {
                    cleaned[key] = kv.Value;
                }
            }
            tenant.UiVisibility = cleaned;
        }

        tenant.UpdatedAt = DateTime.UtcNow;
    }
}
