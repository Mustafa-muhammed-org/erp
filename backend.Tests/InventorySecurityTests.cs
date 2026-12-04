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
using Xunit;

namespace ERP.Warehouse.Tests;

public class InventorySecurityTests
{
    private static ClaimsPrincipal CreatePrincipal(UserRole role, params string[] permissions)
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
    public void HasCostPricePermission_StripsCostForCashier_AllowsViewCostAndSuperAdmin()
    {
        var cashier = CreatePrincipal(UserRole.Cashier, Permissions.POS.TerminalAccess, Permissions.Inventory.ItemsView);
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.Inventory.ItemsView, Permissions.Inventory.StockAdjust);
        var accountant = CreatePrincipal(UserRole.Accountant, Permissions.Inventory.ViewCost);
        var owner = CreatePrincipal(UserRole.SuperAdmin);

        Assert.False(ProductsController.HasCostPricePermission(cashier));
        Assert.False(ProductsController.HasCostPricePermission(storekeeper));
        Assert.True(ProductsController.HasCostPricePermission(accountant));
        Assert.True(ProductsController.HasCostPricePermission(owner));
    }

    [Fact]
    public void ToRedactedProductDto_OmitsCostAndProfitMargin_WhenCallerLacksViewCost()
    {
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Sku = "PRD-1002",
            Barcode = "6280001002",
            Name = "Sample Product",
            CostPrice = 15000m,
            SellingPrice = 22500m,
            MinProfitMargin = 10m
        };

        var cashierDto = ProductsController.ToRedactedProductDto(product, canViewCost: false);
        var cashierJson = JsonSerializer.Serialize(cashierDto);
        using var cashierDoc = JsonDocument.Parse(cashierJson);

        Assert.Equal(JsonValueKind.Null, cashierDoc.RootElement.GetProperty("CostPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, cashierDoc.RootElement.GetProperty("ProfitMargin").ValueKind);
        Assert.Equal(JsonValueKind.Null, cashierDoc.RootElement.GetProperty("MinProfitMargin").ValueKind);
        Assert.Equal(22500m, cashierDoc.RootElement.GetProperty("SellingPrice").GetDecimal());

        var adminDto = ProductsController.ToRedactedProductDto(product, canViewCost: true);
        var adminJson = JsonSerializer.Serialize(adminDto);
        using var adminDoc = JsonDocument.Parse(adminJson);

        Assert.Equal(15000m, adminDoc.RootElement.GetProperty("CostPrice").GetDecimal());
        Assert.Equal(50.0m, adminDoc.RootElement.GetProperty("ProfitMargin").GetDecimal());
    }

    [Fact]
    public async Task StockAdjustment_EnforcesExplicitStockAdjustPermission_RejectsCashierAndItemsEditOnly()
    {
        var method = typeof(InventoryController).GetMethod(nameof(InventoryController.CreateStockAdjustment));
        Assert.NotNull(method);

        var attrs = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Select(a => a.Permission).ToArray();
        Assert.Contains(Permissions.Inventory.StockAdjust, attrs);

        var filter = new PermissionAuthorizationFilter(Permissions.Inventory.StockAdjust);

        var cashierCtx = new AuthorizationFilterContext(
            new ActionContext(
                new DefaultHttpContext { User = CreatePrincipal(UserRole.Cashier, Permissions.Inventory.ItemsView) },
                new RouteData(),
                new ActionDescriptor()),
            new List<IFilterMetadata>());
        await filter.OnAuthorizationAsync(cashierCtx);
        var cashierObj = Assert.IsType<ObjectResult>(cashierCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, cashierObj.StatusCode);

        var editOnlyCtx = new AuthorizationFilterContext(
            new ActionContext(
                new DefaultHttpContext { User = CreatePrincipal(UserRole.Storekeeper, Permissions.Inventory.ItemsEdit) },
                new RouteData(),
                new ActionDescriptor()),
            new List<IFilterMetadata>());
        await filter.OnAuthorizationAsync(editOnlyCtx);
        var editOnlyObj = Assert.IsType<ObjectResult>(editOnlyCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, editOnlyObj.StatusCode);

        var authorizedCtx = new AuthorizationFilterContext(
            new ActionContext(
                new DefaultHttpContext { User = CreatePrincipal(UserRole.Storekeeper, Permissions.Inventory.StockAdjust) },
                new RouteData(),
                new ActionDescriptor()),
            new List<IFilterMetadata>());
        await filter.OnAuthorizationAsync(authorizedCtx);
        Assert.Null(authorizedCtx.Result);
    }

    [Fact]
    public async Task Categories_EnforcesCategoriesManageOnMutations_AndProtectsDefaultCategory()
    {
        var getMethod = typeof(CategoriesController).GetMethod(nameof(CategoriesController.GetCategories));
        var createMethod = typeof(CategoriesController).GetMethod(nameof(CategoriesController.CreateCategory));
        var updateMethod = typeof(CategoriesController).GetMethod(nameof(CategoriesController.UpdateCategory));
        var deleteMethod = typeof(CategoriesController).GetMethod(nameof(CategoriesController.DeleteCategory));

        Assert.NotNull(getMethod);
        Assert.NotNull(createMethod);
        Assert.NotNull(updateMethod);
        Assert.NotNull(deleteMethod);

        Assert.Empty(getMethod!.GetCustomAttributes<HasPermissionAttribute>(inherit: true));
        Assert.Contains(Permissions.Inventory.CategoriesManage,
            createMethod!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Select(a => a.Permission));
        Assert.Contains(Permissions.Inventory.CategoriesManage,
            updateMethod!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Select(a => a.Permission));
        Assert.Contains(Permissions.Inventory.CategoriesManage,
            deleteMethod!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Select(a => a.Permission));

        var filter = new PermissionAuthorizationFilter(Permissions.Inventory.CategoriesManage);
        var cashierCtx = new AuthorizationFilterContext(
            new ActionContext(
                new DefaultHttpContext { User = CreatePrincipal(UserRole.Cashier, Permissions.Inventory.ItemsView) },
                new RouteData(),
                new ActionDescriptor()),
            new List<IFilterMetadata>());
        await filter.OnAuthorizationAsync(cashierCtx);
        var obj = Assert.IsType<ObjectResult>(cashierCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);

        Assert.True(CategoriesController.IsProtectedDefaultCategory(new Category { Name = "عام", Code = "DEFAULT-GENERAL", IsDefault = true }));
        Assert.True(CategoriesController.IsProtectedDefaultCategory(new Category { Name = "General", Code = "CAT-99", IsDefault = false }));
        Assert.False(CategoriesController.IsProtectedDefaultCategory(new Category { Name = "شاشات", Code = "CAT-102", IsDefault = false }));
    }
}
