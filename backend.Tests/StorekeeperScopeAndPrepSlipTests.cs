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

public class StorekeeperScopeAndPrepSlipTests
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
    public void StorekeeperDefaults_ExcludePosCashboxAndAdminPermissions()
    {
        var defaults = Permissions.GetStorekeeperDefaults();

        Assert.Contains(Permissions.Inventory.WarehousesManage, defaults);
        Assert.Contains(Permissions.Inventory.TransfersManage, defaults);
        Assert.Contains(Permissions.Inventory.StockAdjust, defaults);
        Assert.DoesNotContain(Permissions.POS.TerminalAccess, defaults);
        Assert.DoesNotContain(Permissions.POS.ShiftsManage, defaults);
        Assert.DoesNotContain(Permissions.POS.DrawerOpen, defaults);
        Assert.DoesNotContain(Permissions.Treasury.CashBoxesManage, defaults);
        Assert.DoesNotContain(Permissions.System.UsersManage, defaults);
        Assert.DoesNotContain(Permissions.System.SettingsManage, defaults);
    }

    [Fact]
    public async Task PosCheckout_RejectsStorekeeper_AllowsCashier()
    {
        var method = typeof(PosTerminalController).GetMethod(nameof(PosTerminalController.CreateInvoice));
        Assert.NotNull(method);
        var attr = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Single();
        var filter = new PermissionAuthorizationFilter(attr.Permission);

        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var storekeeperCtx = CreateAuthFilterContext(storekeeper);
        await filter.OnAuthorizationAsync(storekeeperCtx);
        var forbidden = Assert.IsType<ObjectResult>(storekeeperCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        var cashier = CreatePrincipal(UserRole.Cashier, Permissions.GetCashierDefaults());
        var cashierCtx = CreateAuthFilterContext(cashier);
        await filter.OnAuthorizationAsync(cashierCtx);
        Assert.Null(cashierCtx.Result);
    }

    [Fact]
    public async Task UsersManagementEndpoints_RequireUsersManage_AndRejectStorekeeper()
    {
        var createAttr = typeof(UsersController).GetMethod(nameof(UsersController.CreateUser))!
            .GetCustomAttributes<HasPermissionAttribute>(inherit: true).Single();
        var updateAttr = typeof(UsersController).GetMethod(nameof(UsersController.UpdateUser))!
            .GetCustomAttributes<HasPermissionAttribute>(inherit: true).Single();

        Assert.Equal(Permissions.System.UsersManage, createAttr.Permission);
        Assert.Equal(Permissions.System.UsersManage, updateAttr.Permission);

        var filter = new PermissionAuthorizationFilter(updateAttr.Permission);
        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var ctx = CreateAuthFilterContext(storekeeper);
        await filter.OnAuthorizationAsync(ctx);
        var forbidden = Assert.IsType<ObjectResult>(ctx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task WarehouseDispatchQueue_AllowsStorekeeper_RejectsCashier()
    {
        var controllerAttr = typeof(WarehouseDispatchController)
            .GetCustomAttributes<HasPermissionAttribute>(inherit: true).Single();
        var filter = new PermissionAuthorizationFilter(controllerAttr.Permission);

        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var skCtx = CreateAuthFilterContext(storekeeper);
        await filter.OnAuthorizationAsync(skCtx);
        Assert.Null(skCtx.Result);

        var cashier = CreatePrincipal(UserRole.Cashier, Permissions.GetCashierDefaults());
        var cashierCtx = CreateAuthFilterContext(cashier);
        await filter.OnAuthorizationAsync(cashierCtx);
        var forbidden = Assert.IsType<ObjectResult>(cashierCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public void CompanyFeatures_PrepSlipDefaultsFalse_AndCloneAndPlanSyncPreserveSettings()
    {
        var features = new CompanyFeatures();
        Assert.False(features.EnablePrepSlipPrint);
        Assert.Null(features.PrepPrinterName);
        Assert.Equal("80mm", features.PrepSlipPaperWidth);

        features.EnablePrepSlipPrint = true;
        features.PrepPrinterName = "Warehouse-Printer-01";
        features.PrepSlipPaperWidth = "58mm";

        var cloned = features.Clone();
        Assert.True(cloned.EnablePrepSlipPrint);
        Assert.Equal("Warehouse-Printer-01", cloned.PrepPrinterName);
        Assert.Equal("58mm", cloned.PrepSlipPaperWidth);

        var synced = PlanEntitlementsRegistry.SyncCompanyFeaturesForPlan(features, SubscriptionPlan.Pro);
        Assert.True(synced.EnablePrepSlipPrint);
        Assert.Equal("Warehouse-Printer-01", synced.PrepPrinterName);
        Assert.Equal("58mm", synced.PrepSlipPaperWidth);

        var json = JsonSerializer.Serialize(synced);
        Assert.Contains("\"enablePrepSlipPrint\":true", json);
        Assert.Contains("\"prepPrinterName\":\"Warehouse-Printer-01\"", json);
        Assert.Contains("\"prepSlipPaperWidth\":\"58mm\"", json);
    }

    [Fact]
    public void EntityAndDtoContracts_ExposeWarehouseScopeAndDailyPrepSlipFields()
    {
        var whId = Guid.NewGuid();
        var userDto = new UserAccountDto
        {
            AssignedWarehouseIds = new List<Guid> { whId }
        };
        Assert.Single(userDto.AssignedWarehouseIds);
        Assert.Equal(whId, userDto.AssignedWarehouseIds[0]);

        var invoice = new SalesInvoice
        {
            DailyPrepNumber = 7,
            PrepNotes = "Fragile bay B2"
        };
        Assert.Equal(7, invoice.DailyPrepNumber);
        Assert.Equal("Fragile bay B2", invoice.PrepNotes);

        var posResponse = new PosInvoiceResponse
        {
            BranchName = "فرع بغداد",
            WarehouseName = "مخزن الكرخ",
            DailyPrepNumber = 7,
            DailyPrepNumberFormatted = "#07",
            PrepNotes = "Fragile bay B2",
            Items = new List<PosInvoiceItemResponse>
            {
                new() { ProductName = "Router", Sku = "PRD-1001", ShelfLocation = "R-04", Quantity = 2 }
            }
        };
        Assert.Equal("#07", posResponse.DailyPrepNumberFormatted);
        Assert.Equal("R-04", posResponse.Items[0].ShelfLocation);
        Assert.Equal("PRD-1001", posResponse.Items[0].Sku);
    }
}
