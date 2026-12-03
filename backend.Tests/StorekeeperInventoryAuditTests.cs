using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class StorekeeperInventoryAuditTests
{
    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    private static ClaimsPrincipal CreatePrincipal(UserRole role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new("tenant_id", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, role.ToString())
        };
        foreach (var perm in permissions)
        {
            claims.Add(new Claim("permissions", perm));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Fact]
    public void StorekeeperDefaults_ExcludePurchasingCategoriesAndPricingValuation()
    {
        var defaults = Permissions.GetStorekeeperDefaults();

        Assert.DoesNotContain(defaults, p => p.StartsWith("purchases.", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Permissions.Inventory.CategoriesManage, defaults);
        Assert.DoesNotContain(Permissions.Inventory.CostPriceView, defaults);
        Assert.DoesNotContain(Permissions.Inventory.PricesView, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ValuationView, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ItemsCreate, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ItemsEdit, defaults);

        Assert.Contains(Permissions.Inventory.ItemsView, defaults);
        Assert.Contains(Permissions.Inventory.TransfersManage, defaults);
        Assert.Contains(Permissions.Inventory.StockAdjust, defaults);
        Assert.Contains(Permissions.Inventory.StockCountsManage, defaults);
        Assert.Contains(Permissions.Inventory.WarehousesManage, defaults);
        Assert.Contains(Permissions.Inventory.ReceivingManage, defaults);
        Assert.Contains(Permissions.Inventory.SerialsView, defaults);
        Assert.Contains(Permissions.Inventory.SerialsManage, defaults);
    }

    [Theory]
    [InlineData(typeof(PurchaseBillsController), nameof(PurchaseBillsController.GetPurchaseBills))]
    [InlineData(typeof(PurchaseBillsController), nameof(PurchaseBillsController.CreateAndPostPurchaseBill))]
    [InlineData(typeof(PurchaseReturnsController), nameof(PurchaseReturnsController.GetReturns))]
    [InlineData(typeof(PurchaseReturnsController), nameof(PurchaseReturnsController.CreateReturn))]
    [InlineData(typeof(SuppliersController), nameof(SuppliersController.GetSuppliers))]
    [InlineData(typeof(SuppliersController), nameof(SuppliersController.CreateSupplier))]
    [InlineData(typeof(CategoriesController), nameof(CategoriesController.CreateCategory))]
    [InlineData(typeof(CategoriesController), nameof(CategoriesController.DeleteCategory))]
    public async Task PurchasingAndCategoryEndpoints_RejectStorekeeper_WithForbidden(Type controllerType, string methodName)
    {
        var method = controllerType.GetMethod(methodName);
        Assert.NotNull(method);
        var attr = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).SingleOrDefault();
        Assert.NotNull(attr);

        var filter = new PermissionAuthorizationFilter(attr!.Permission);
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var ctx = CreateAuthFilterContext(storekeeper);

        await filter.OnAuthorizationAsync(ctx);

        var forbidden = Assert.IsType<ObjectResult>(ctx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Contains("ERR_FORBIDDEN_PERMISSION_DENIED", JsonSerializer.Serialize(forbidden.Value));
    }

    [Fact]
    public void ProductPriceAndCostRedaction_MasksPricesForStorekeeper_AllowsCashierAndOwner()
    {
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var cashier = CreatePrincipal(UserRole.Cashier, Permissions.GetCashierDefaults());
        var owner = CreatePrincipal(UserRole.SuperAdmin, Permissions.GetAll());

        Assert.False(ProductsController.HasCostPricePermission(storekeeper));
        Assert.False(ProductsController.HasPriceViewPermission(storekeeper));

        Assert.False(ProductsController.HasCostPricePermission(cashier));
        Assert.True(ProductsController.HasPriceViewPermission(cashier));

        Assert.True(ProductsController.HasCostPricePermission(owner));
        Assert.True(ProductsController.HasPriceViewPermission(owner));

        var product = new Product
        {
            Id = Guid.NewGuid(),
            Sku = "SKU-TEST-01",
            Name = "Test Item",
            CostPrice = 10_000m,
            SellingPrice = 15_000m,
            MinSellingPrice = 12_000m,
            MinProfitMargin = 20m
        };

        var storekeeperJson = JsonSerializer.Serialize(
            ProductsController.ToRedactedProductDto(
                product,
                ProductsController.HasCostPricePermission(storekeeper),
                ProductsController.HasPriceViewPermission(storekeeper)));
        using var storekeeperDoc = JsonDocument.Parse(storekeeperJson);
        Assert.Equal(JsonValueKind.Null, storekeeperDoc.RootElement.GetProperty("CostPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, storekeeperDoc.RootElement.GetProperty("ProfitMargin").ValueKind);
        Assert.Equal(JsonValueKind.Null, storekeeperDoc.RootElement.GetProperty("SellingPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, storekeeperDoc.RootElement.GetProperty("RetailPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, storekeeperDoc.RootElement.GetProperty("MinSellingPrice").ValueKind);

        var cashierJson = JsonSerializer.Serialize(
            ProductsController.ToRedactedProductDto(
                product,
                ProductsController.HasCostPricePermission(cashier),
                ProductsController.HasPriceViewPermission(cashier)));
        using var cashierDoc = JsonDocument.Parse(cashierJson);
        Assert.Equal(JsonValueKind.Null, cashierDoc.RootElement.GetProperty("CostPrice").ValueKind);
        Assert.Equal(15_000m, cashierDoc.RootElement.GetProperty("SellingPrice").GetDecimal());
    }

    [Fact]
    public void BranchContextService_ExposesUnlinkedRealWarehouseToggle()
    {
        var method = typeof(IBranchContextService)
            .GetMethods()
            .FirstOrDefault(m =>
                m.Name == nameof(IBranchContextService.ResolveAccessibleWarehousesAsync) &&
                m.GetParameters().Any(p => p.Name == "includeUnlinkedRealWarehouses"));

        Assert.NotNull(method);
    }
}
