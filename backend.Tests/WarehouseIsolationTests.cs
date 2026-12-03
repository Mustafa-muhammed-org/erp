using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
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

public class WarehouseIsolationTests
{
    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    private static ClaimsPrincipal CreatePrincipal(string role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new("tenant_id", Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, role)
        };

        foreach (var perm in permissions)
        {
            claims.Add(new Claim("permissions", perm));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Fact]
    public void WarehousesController_ExposesApiAndV1Routes_AndAuthorize()
    {
        var type = typeof(WarehousesController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());

        var routes = type.GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ToArray();
        Assert.Contains("api/[controller]", routes);
        Assert.Contains("api/v1/[controller]", routes);
    }

    [Fact]
    public void GetWarehouseInventory_HasExpectedHttpGetRouteAndItemsViewPermission()
    {
        var method = typeof(WarehousesController).GetMethod(nameof(WarehousesController.GetWarehouseInventory));
        Assert.NotNull(method);

        var httpGet = method!.GetCustomAttribute<HttpGetAttribute>();
        Assert.NotNull(httpGet);
        Assert.Equal("{id}/inventory", httpGet!.Template);

        var permissionAttr = method.GetCustomAttribute<HasPermissionAttribute>();
        Assert.NotNull(permissionAttr);
        Assert.Equal(Permissions.Inventory.ItemsView, permissionAttr!.Permission);

        var parameters = method.GetParameters();
        Assert.Equal(2, parameters.Length);
        Assert.Equal("id", parameters[0].Name);
        Assert.Equal(typeof(string), parameters[0].ParameterType);
        Assert.Equal("includeZero", parameters[1].Name);
        Assert.Equal(typeof(bool), parameters[1].ParameterType);
    }

    [Theory]
    [InlineData(UserRole.Storekeeper, true)]
    [InlineData(UserRole.SuperAdmin, true)]
    [InlineData(UserRole.PlatformSuperAdmin, true)]
    public async Task ItemsViewPermissionFilter_AllowsAuthorizedInventoryRoles(UserRole role, bool expectedAllowed)
    {
        var defaults = Permissions.GetDefaultsByRoleName(role.ToString());
        var filter = new PermissionAuthorizationFilter(Permissions.Inventory.ItemsView);
        var context = CreateAuthFilterContext(CreatePrincipal(role.ToString(), defaults));

        await filter.OnAuthorizationAsync(context);

        if (expectedAllowed)
        {
            Assert.Null(context.Result);
        }
        else
        {
            var objectResult = Assert.IsType<ObjectResult>(context.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
        }
    }

    [Fact]
    public void HasCostPriceAndPriceViewPermissions_HideCostFromStorekeeper()
    {
        var storekeeper = CreatePrincipal(
            UserRole.Storekeeper.ToString(),
            Permissions.GetDefaultsByRoleName(UserRole.Storekeeper.ToString()));
        var owner = CreatePrincipal(
            UserRole.SuperAdmin.ToString(),
            Permissions.GetDefaultsByRoleName(UserRole.SuperAdmin.ToString()));

        Assert.False(ProductsController.HasCostPricePermission(storekeeper));
        Assert.True(ProductsController.HasCostPricePermission(owner));
        Assert.True(ProductsController.HasPriceViewPermission(owner));
    }
}
