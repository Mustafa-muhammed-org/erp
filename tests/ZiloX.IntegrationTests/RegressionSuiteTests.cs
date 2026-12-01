using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ZiloX.IntegrationTests;

public class RegressionSuiteTests
{
    private sealed class StubTenantProvider : ITenantProvider
    {
        public Guid? CurrentTenantId { get; set; }
        public string? CurrentTenantSlug { get; set; }
        public bool IsPlatformSuperAdmin => false;
        public void SetCurrentTenant(Guid tenantId, string? tenantSlug = null)
        {
            CurrentTenantId = tenantId;
            CurrentTenantSlug = tenantSlug;
        }
    }

    private static AppDbContext CreateModelOnlyDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=zilox_test;Username=postgres;Password=postgres")
            .Options;
        return new AppDbContext(options, new StubTenantProvider { CurrentTenantId = tenantId });
    }

    [Fact]
    public void MultiTenantIsolation_EveryTenantEntityHasGlobalQueryFilter()
    {
        using var db = CreateModelOnlyDbContext(Guid.NewGuid());
        var tenantEntities = db.Model.GetEntityTypes()
            .Where(et => typeof(ITenantEntity).IsAssignableFrom(et.ClrType))
            .ToList();

        Assert.NotEmpty(tenantEntities);
        foreach (var entityType in tenantEntities)
        {
            Assert.NotNull(entityType.GetQueryFilter());
        }
    }

    [Fact]
    public void EnterpriseEntitlements_UnlockAllFeaturesAndUnlimitedQuotasRegardlessOfStaleVisibility()
    {
        using var db = CreateModelOnlyDbContext(Guid.NewGuid());
        var resolver = new PlanEntitlementResolver(db);

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Enterprise Store",
            Slug = "ent-store",
            Plan = "باقة المؤسسات",
            PlanType = SubscriptionPlan.Enterprise,
            MaxBranches = 1,
            MaxUsers = 5,
            UiVisibility = new Dictionary<string, bool>
            {
                [PlanFeatureKeys.MultiBranch] = false,
                [PlanFeatureKeys.FloorPlan2D] = false,
                [PlanFeatureKeys.LoyaltyPoints] = false,
                [PlanFeatureKeys.AuditLog] = false
            }
        };

        var result = resolver.ResolveForTenant(tenant);

        Assert.Equal("Enterprise", result.PlanTier);
        Assert.Equal(-1, result.Quotas.MaxBranches);
        Assert.Equal(-1, result.Quotas.MaxUsers);
        Assert.Equal(-1, result.Quotas.MaxWarehouses);

        foreach (var key in PlanFeatureKeys.AllKeys)
        {
            Assert.True(result.Features.TryGetValue(key, out var enabled) && enabled, $"Expected {key} to be enabled for Enterprise");
        }

        var canonicalKeys = new[]
        {
            PlanFeatureKeys.MultiBranch,
            PlanFeatureKeys.MultiWarehouse,
            PlanFeatureKeys.Warehouse2DLayout,
            PlanFeatureKeys.CustomerLoyalty,
            PlanFeatureKeys.LoyaltyPushNotifications,
            PlanFeatureKeys.InstallmentSales,
            PlanFeatureKeys.PartnerProfitSharing,
            PlanFeatureKeys.FullAuditLog,
            PlanFeatureKeys.AdvancedReports,
            PlanFeatureKeys.ThermalAndA4Printing
        };

        foreach (var key in canonicalKeys)
        {
            Assert.True(result.Features.TryGetValue(key, out var enabled) && enabled, $"Expected canonical key {key} to be enabled for Enterprise");
        }
    }

    [Fact]
    public void ApplyPlanToTenant_EnterpriseClearsStaleUiVisibilityLocks()
    {
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Upgraded Store",
            Slug = "upgraded",
            Plan = "Starter",
            PlanType = SubscriptionPlan.Starter,
            UiVisibility = new Dictionary<string, bool>
            {
                [PlanFeatureKeys.Installments] = false,
                [PlanFeatureKeys.LoyaltyPoints] = false
            }
        };

        var parsed = PlanEntitlementsRegistry.ParsePlan("باقة المؤسسات");
        Assert.Equal(SubscriptionPlan.Enterprise, parsed);

        PlanEntitlementsRegistry.ApplyPlanToTenant(tenant, parsed);

        Assert.Equal("Enterprise", tenant.Plan);
        Assert.Equal(SubscriptionPlan.Enterprise, tenant.PlanType);
        Assert.NotNull(tenant.UiVisibility);
        Assert.Empty(tenant.UiVisibility!);
        Assert.True(tenant.Features.MultiWarehouse);
        Assert.True(tenant.Features.EnableInstallments);
    }

    [Fact]
    public void LoyaltyPinHashing_And_InstallmentFreezeDefaults_AreValid()
    {
        var pinHash = PasswordHasher.Hash("4829");
        Assert.True(PasswordHasher.Verify("4829", pinHash));
        Assert.False(PasswordHasher.Verify("1234", pinHash));

        var settings = new LoyaltySettings();
        Assert.Equal("FreezeUntilPaid", settings.InstallmentPointsPolicy);

        var customer = new Customer();
        Assert.Equal(0m, customer.PendingLoyaltyPointsBalance);

        var tx = new LoyaltyTransaction();
        Assert.Equal("Active", tx.Status);
    }

    [Fact]
    public void InvoiceReturnAndEditDefaults_AreConsistent()
    {
        var invoice = new SalesInvoice();
        Assert.Equal("NONE", invoice.ReturnStatus);
        Assert.Equal(0m, invoice.ReturnedAmount);

        var returnReq = new StructuredInvoiceReturnRequestDto();
        Assert.Equal("CashBoxRefund", returnReq.RefundSettlement);

        var editReq = new EditSalesInvoiceRequestDto();
        Assert.Empty(editReq.Items);
    }

    [Fact]
    public void PngIconGenerator_ProducesValidPngWithMonogram()
    {
        var bytes = PngIconGenerator.GenerateMonogramPng(192, "#00B8FF", "M STORE", "m", opaqueSquare: true);
        Assert.True(bytes.Length > 100);
        Assert.Equal(137, bytes[0]);
        Assert.Equal(80, bytes[1]);
        Assert.Equal(78, bytes[2]);
        Assert.Equal(71, bytes[3]);
    }
}
