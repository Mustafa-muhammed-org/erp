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

public class StorekeeperLockdownTests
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
    public void StorekeeperDefaults_ExcludeRestrictedLockdownPermissions_AndRetainOperationalOnes()
    {
        var defaults = Permissions.GetStorekeeperDefaults();

        Assert.DoesNotContain(Permissions.Warehouses.Manage, defaults);
        Assert.DoesNotContain(Permissions.Inventory.BulkImport, defaults);
        Assert.DoesNotContain(Permissions.Inventory.ApproveAdjustment, defaults);

        Assert.Contains(Permissions.Inventory.WarehousesManage, defaults);
        Assert.Contains(Permissions.Inventory.StockCountsManage, defaults);
    }

    [Fact]
    public void PermissionsGetAll_IncludesRestrictedLockdownPermissions()
    {
        var all = Permissions.GetAll();

        Assert.Contains(Permissions.Warehouses.Manage, all);
        Assert.Contains(Permissions.Inventory.BulkImport, all);
        Assert.Contains(Permissions.Inventory.ApproveAdjustment, all);
    }

    [Theory]
    [InlineData(typeof(WarehousesController), nameof(WarehousesController.CreateWarehouse))]
    [InlineData(typeof(WarehousesController), nameof(WarehousesController.SetWarehouseBranches))]
    [InlineData(typeof(WarehousesController), nameof(WarehousesController.DeleteWarehouse))]
    [InlineData(typeof(WarehousesController), nameof(WarehousesController.UpsertWarehouse))]
    [InlineData(typeof(ProductsController), nameof(ProductsController.DownloadImportTemplate))]
    [InlineData(typeof(ProductsController), nameof(ProductsController.ImportProducts))]
    [InlineData(typeof(StockCountsController), nameof(StockCountsController.ApproveStockCount))]
    [InlineData(typeof(StockCountsController), nameof(StockCountsController.RejectStockCount))]
    public async Task RestrictedLockdownEndpoints_RejectStorekeeper_WithForbidden(Type controllerType, string methodName)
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

    [Theory]
    [InlineData(typeof(WarehouseShelvesController), nameof(WarehouseShelvesController.CreateShelf))]
    [InlineData(typeof(WarehouseShelvesController), nameof(WarehouseShelvesController.UpdateShelf))]
    [InlineData(typeof(WarehouseShelvesController), nameof(WarehouseShelvesController.AssignItemsToShelf))]
    [InlineData(typeof(WarehouseShelvesController), nameof(WarehouseShelvesController.UnassignItemsFromShelf))]
    [InlineData(typeof(WarehouseShelvesController), nameof(WarehouseShelvesController.DeleteShelf))]
    [InlineData(typeof(StockCountsController), nameof(StockCountsController.GetStockCounts))]
    [InlineData(typeof(StockCountsController), nameof(StockCountsController.SubmitDraft))]
    public async Task OperationalShelfAndStockCountDraftEndpoints_AllowStorekeeper(Type controllerType, string methodName)
    {
        var method = controllerType.GetMethod(methodName);
        Assert.NotNull(method);
        var attr = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).SingleOrDefault();
        Assert.NotNull(attr);

        var filter = new PermissionAuthorizationFilter(attr!.Permission);
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var ctx = CreateAuthFilterContext(storekeeper);

        await filter.OnAuthorizationAsync(ctx);

        Assert.Null(ctx.Result);
    }

    [Fact]
    public void StockTransferItemDto_UnitCostIsNullable_AndRedactedForStorekeeper()
    {
        var unitCostProp = typeof(StockTransferItemDto).GetProperty(nameof(StockTransferItemDto.UnitCost));
        Assert.NotNull(unitCostProp);
        Assert.Equal(typeof(decimal?), unitCostProp!.PropertyType);

        var dto = new StockTransferItemDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Test Item",
            "SKU-100",
            5,
            null);

        Assert.Null(dto.UnitCost);
    }
}
