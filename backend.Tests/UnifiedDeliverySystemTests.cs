using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using ERP.Warehouse.Api.Services.Delivery;
using Xunit;

namespace ERP.Warehouse.Tests;

public class UnifiedDeliverySystemTests
{
    private sealed class StubTenantProvider : ITenantProvider
    {
        public Guid? CurrentTenantId { get; private set; } = Guid.NewGuid();
        public string? CurrentTenantSlug { get; private set; } = "test-tenant";
        public bool IsPlatformSuperAdmin => false;

        public void SetCurrentTenant(Guid tenantId, string? tenantSlug = null)
        {
            CurrentTenantId = tenantId;
            if (!string.IsNullOrWhiteSpace(tenantSlug)) CurrentTenantSlug = tenantSlug;
        }
    }

    private static ClaimsPrincipal BuildPrincipal(Guid userId, Guid tenantId, UserRole role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("sub", userId.ToString()),
            new("tenant_id", tenantId.ToString()),
            new(ClaimTypes.Role, role.ToString()),
            new("full_name", $"{role} User")
        };
        foreach (var p in permissions)
        {
            claims.Add(new Claim("permissions", p));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    [Fact]
    public void DriverRole_Defaults_ExcludeCostPricesProfitLedgersAndAdminPermissions()
    {
        var driverPerms = Permissions.GetDriverDefaults();

        Assert.Contains(Permissions.Delivery.OrdersViewAssigned, driverPerms);
        Assert.Contains(Permissions.Delivery.OrdersUpdateStatus, driverPerms);
        Assert.Contains(Permissions.Delivery.CodCollect, driverPerms);

        Assert.DoesNotContain(Permissions.Delivery.OrdersViewAll, driverPerms);
        Assert.DoesNotContain(Permissions.Delivery.CodSettle, driverPerms);
        Assert.DoesNotContain(Permissions.Delivery.ProvidersManage, driverPerms);
        Assert.DoesNotContain(Permissions.Inventory.CostPriceView, driverPerms);
        Assert.DoesNotContain(Permissions.Inventory.ValuationView, driverPerms);
        Assert.DoesNotContain(Permissions.Inventory.PricesView, driverPerms);
        Assert.DoesNotContain(Permissions.Treasury.AccountsView, driverPerms);
        Assert.DoesNotContain(Permissions.Reports.FinancialReports, driverPerms);
        Assert.DoesNotContain(Permissions.System.UsersManage, driverPerms);
    }

    [Fact]
    public async Task DriverPermissions_AllowAssignedDeliveryActions_AndDenySettlementOrAdminEndpoints()
    {
        var tenantId = Guid.NewGuid();
        var driverPrincipal = BuildPrincipal(Guid.NewGuid(), tenantId, UserRole.Driver, Permissions.GetDriverDefaults());

        var viewAssignedFilter = new PermissionAuthorizationFilter(Permissions.Delivery.OrdersViewAssigned);
        var viewAssignedCtx = CreateAuthFilterContext(driverPrincipal);
        await viewAssignedFilter.OnAuthorizationAsync(viewAssignedCtx);
        Assert.Null(viewAssignedCtx.Result);

        var updateFilter = new PermissionAuthorizationFilter(Permissions.Delivery.OrdersUpdateStatus);
        var updateCtx = CreateAuthFilterContext(driverPrincipal);
        await updateFilter.OnAuthorizationAsync(updateCtx);
        Assert.Null(updateCtx.Result);

        var settleFilter = new PermissionAuthorizationFilter(Permissions.Delivery.CodSettle);
        var settleCtx = CreateAuthFilterContext(driverPrincipal);
        await settleFilter.OnAuthorizationAsync(settleCtx);
        var settleDenied = Assert.IsType<ObjectResult>(settleCtx.Result);
        Assert.Equal(403, settleDenied.StatusCode);

        var providersFilter = new PermissionAuthorizationFilter(Permissions.Delivery.ProvidersManage);
        var providersCtx = CreateAuthFilterContext(driverPrincipal);
        await providersFilter.OnAuthorizationAsync(providersCtx);
        var providersDenied = Assert.IsType<ObjectResult>(providersCtx.Result);
        Assert.Equal(403, providersDenied.StatusCode);
    }

    [Fact]
    public async Task SensitiveControllers_ExplicitlyForbidDriverRole()
    {
        var tenantId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var driverPrincipal = BuildPrincipal(driverId, tenantId, UserRole.Driver, Permissions.GetDriverDefaults());

        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=zilox_test;Username=postgres;Password=postgres")
            .Options;
        await using var db = new AppDbContext(dbOptions, new StubTenantProvider());

        var dashboardController = new DashboardController(
            db,
            null!,
            null!,
            null!,
            NullLogger<DashboardController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = driverPrincipal } }
        };

        var summaryResult = await dashboardController.GetSummary();
        var summaryObj = Assert.IsType<ObjectResult>(summaryResult.Result);
        Assert.Equal(403, summaryObj.StatusCode);

        var branchesSummaryResult = await dashboardController.GetBranchesComparison();
        var branchesSummaryObj = Assert.IsType<ObjectResult>(branchesSummaryResult.Result);
        Assert.Equal(403, branchesSummaryObj.StatusCode);

        var productsController = new ProductsController(
            db,
            null!,
            null!,
            null!,
            new TenantSequenceGenerator(db),
            null!,
            null!,
            null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = driverPrincipal } }
        };

        var productsResult = await productsController.GetProducts(null, null);
        Assert.IsType<ForbidResult>(productsResult.Result);

        var barcodeResult = await productsController.GetByBarcode("12345");
        Assert.IsType<ForbidResult>(barcodeResult.Result);

        var lowStockResult = await productsController.GetLowStock();
        Assert.IsType<ForbidResult>(lowStockResult);

        var employeesMethod = typeof(EmployeesController).GetMethod(nameof(EmployeesController.GetStatement));
        Assert.NotNull(employeesMethod);
        var permAttr = employeesMethod!.GetCustomAttribute<HasPermissionAttribute>();
        Assert.NotNull(permAttr);
        Assert.Equal(Permissions.System.UsersManage, permAttr!.Permission);
    }

    [Theory]
    [InlineData(50000, true, 5000, "CUSTOMER", null, 55000)]
    [InlineData(50000, true, 5000, "FREE", null, 50000)]
    [InlineData(50000, true, 5000, "MERCHANT", null, 50000)]
    [InlineData(50000, false, 5000, "CUSTOMER", null, 5000)]
    [InlineData(50000, false, 5000, "FREE", null, 0)]
    public void CalculateServerCodAmount_EnforcesFeeBearerAndInvoicePaymentState(
        decimal invoiceTotal,
        bool isUnpaidCod,
        decimal deliveryFee,
        string feeBearer,
        decimal? overrideCod,
        decimal expectedCod)
    {
        var actual = DeliveryService.CalculateServerCodAmount(invoiceTotal, isUnpaidCod, deliveryFee, feeBearer, overrideCod);
        Assert.Equal(expectedCod, actual);
    }

    [Theory]
    [InlineData(DeliveryStatuses.PendingPreparation, DeliveryStatuses.Dispatched, true)]
    [InlineData(DeliveryStatuses.Dispatched, DeliveryStatuses.DeliveredCollected, true)]
    [InlineData(DeliveryStatuses.Dispatched, DeliveryStatuses.Postponed, true)]
    [InlineData(DeliveryStatuses.Postponed, DeliveryStatuses.Returned, true)]
    [InlineData(DeliveryStatuses.DeliveredCollected, DeliveryStatuses.Returned, false)]
    [InlineData(DeliveryStatuses.Returned, DeliveryStatuses.DeliveredCollected, false)]
    public void IsValidStatusTransition_EnforcesStateMachineAndTerminalStates(
        string currentStatus,
        string nextStatus,
        bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, DeliveryService.IsValidStatusTransition(currentStatus, nextStatus));
    }

    [Fact]
    public async Task ExternalProviderAdapters_GenerateSandboxWaybills_VerifySecretsAndMapRegions()
    {
        var alWaseet = new AlWaseetDeliveryProvider(new HttpClient(), NullLogger<AlWaseetDeliveryProvider>.Instance);
        var prime = new PrimeDeliveryProvider(new HttpClient(), NullLogger<PrimeDeliveryProvider>.Instance);

        var provider = new DeliveryProvider
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Code = "AL_WASEET",
            Name = "Al-Waseet",
            IsSandbox = true,
            IsActive = true,
            RegionMappingJson = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["Baghdad"] = "BGW-01",
                ["Mansour"] = "BGW-MNS"
            }),
            WebhookSecretHash = DeliveryProviderHelpers.HashSecret("whsec_live_123")
        };

        var shipment = new DeliveryShipment
        {
            Id = Guid.NewGuid(),
            ShipmentNumber = "DLV-1042",
            CustomerName = "Huda Ali",
            PrimaryPhone = "07701234567",
            Governorate = "Baghdad",
            District = "Mansour",
            Address = "14 Ramadan St",
            CodAmount = 55000m
        };

        var alwRes = await alWaseet.DispatchOrderAsync(provider, shipment);
        Assert.True(alwRes.Success);
        Assert.StartsWith("ALW-", alwRes.TrackingNumber);
        Assert.Equal("BGW-MNS", alwRes.MappedRegionCode);

        var prmRes = await prime.DispatchOrderAsync(provider, shipment);
        Assert.True(prmRes.Success);
        Assert.StartsWith("PRM-", prmRes.TrackingNumber);

        Assert.True(DeliveryProviderHelpers.VerifySecretConstantTime("whsec_live_123", provider.WebhookSecretHash!));
        Assert.False(DeliveryProviderHelpers.VerifySecretConstantTime("wrong_secret", provider.WebhookSecretHash!));

        Assert.Equal(DeliveryStatuses.DeliveredCollected, alWaseet.NormalizeExternalStatus("completed"));
        Assert.Equal(DeliveryStatuses.Returned, prime.NormalizeExternalStatus("return_to_sender"));
        Assert.Equal(DeliveryStatuses.Postponed, prime.NormalizeExternalStatus("delayed"));
    }

    [Fact]
    public void DeliveryController_WebhookEndpoint_AllowsAnonymousAndStatusActionsRequirePermissions()
    {
        var webhookMethod = typeof(DeliveryController).GetMethod(nameof(DeliveryController.ReceiveProviderWebhook));
        Assert.NotNull(webhookMethod);
        Assert.NotNull(webhookMethod!.GetCustomAttribute<AllowAnonymousAttribute>());

        var settleMethod = typeof(DeliveryController).GetMethod(nameof(DeliveryController.SettleDriverCod));
        Assert.NotNull(settleMethod);
        var settlePerm = settleMethod!.GetCustomAttribute<HasPermissionAttribute>();
        Assert.Equal(Permissions.Delivery.CodSettle, settlePerm!.Permission);
    }

    [Fact]
    public void EfModel_AllDeliveryEntitiesImplementTenantFilter()
    {
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=zilox_test;Username=postgres;Password=postgres")
            .Options;
        using var db = new AppDbContext(dbOptions, new StubTenantProvider());

        Type[] deliveryEntityTypes =
        {
            typeof(DeliveryProvider),
            typeof(DeliveryShipment),
            typeof(DeliveryShipmentItem),
            typeof(DeliveryStatusLog),
            typeof(DriverCodSettlement),
            typeof(DeliverySyncOutbox)
        };

        foreach (var clrType in deliveryEntityTypes)
        {
            Assert.True(typeof(ITenantEntity).IsAssignableFrom(clrType));
            var entityType = db.Model.FindEntityType(clrType);
            Assert.NotNull(entityType);
            Assert.NotNull(entityType!.GetQueryFilter());
        }
    }
}
