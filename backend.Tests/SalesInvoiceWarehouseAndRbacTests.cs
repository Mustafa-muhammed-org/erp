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

public class SalesInvoiceWarehouseAndRbacTests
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
    public void StorekeeperDefaults_ExcludeSalesInvoiceCreationAndPosAccess()
    {
        var storekeeperDefaults = Permissions.GetStorekeeperDefaults();
        var cashierDefaults = Permissions.GetCashierDefaults();

        Assert.DoesNotContain(Permissions.Sales.InvoicesCreate, storekeeperDefaults);
        Assert.DoesNotContain(Permissions.POS.TerminalAccess, storekeeperDefaults);
        Assert.Contains(Permissions.Sales.InvoicesCreate, cashierDefaults);
    }

    [Fact]
    public async Task CreateStandardInvoice_RejectsStorekeeper_WithForbiddenErrorCode_AndAllowsCashier()
    {
        var method = typeof(InvoicesController).GetMethod(nameof(InvoicesController.CreateStandardInvoice));
        Assert.NotNull(method);
        var attr = method!.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Single();
        Assert.Equal(Permissions.Sales.InvoicesCreate, attr.Permission);

        var filter = new PermissionAuthorizationFilter(attr.Permission);

        var storekeeper = CreatePrincipal(UserRole.Storekeeper, Permissions.GetStorekeeperDefaults());
        var storekeeperCtx = CreateAuthFilterContext(storekeeper);
        await filter.OnAuthorizationAsync(storekeeperCtx);

        var forbidden = Assert.IsType<ObjectResult>(storekeeperCtx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        var payload = JsonSerializer.Serialize(forbidden.Value);
        Assert.Contains("ERR_FORBIDDEN_PERMISSION_DENIED", payload);

        var cashier = CreatePrincipal(UserRole.Cashier, Permissions.GetCashierDefaults());
        var cashierCtx = CreateAuthFilterContext(cashier);
        await filter.OnAuthorizationAsync(cashierCtx);
        Assert.Null(cashierCtx.Result);
    }

    [Fact]
    public void WarehousesEndpoint_ExposesIncludeRealWarehousesQueryParameter()
    {
        var method = typeof(WarehousesController).GetMethod(nameof(WarehousesController.GetWarehouses));
        Assert.NotNull(method);

        var param = method!.GetParameters().FirstOrDefault(p => p.Name == "includeRealWarehouses");
        Assert.NotNull(param);
        Assert.Equal(typeof(bool), param!.ParameterType);
        Assert.True(param.HasDefaultValue);
        Assert.Equal(false, param.DefaultValue);
    }

    [Fact]
    public void SalesInvoiceDtosAndWarehouseTypes_SupportRealWarehouseDispatchTargets()
    {
        var reqWarehouseId = typeof(CreatePosInvoiceRequest).GetProperty(nameof(CreatePosInvoiceRequest.WarehouseId));
        var reqTargetWarehouseId = typeof(CreatePosInvoiceRequest).GetProperty(nameof(CreatePosInvoiceRequest.TargetWarehouseId));
        var reqDispenseMode = typeof(CreatePosInvoiceRequest).GetProperty(nameof(CreatePosInvoiceRequest.DispenseMode));
        var respWarehouseId = typeof(PosInvoiceResponse).GetProperty(nameof(PosInvoiceResponse.WarehouseId));
        var respFulfillmentStatus = typeof(PosInvoiceResponse).GetProperty(nameof(PosInvoiceResponse.FulfillmentStatus));

        Assert.NotNull(reqWarehouseId);
        Assert.NotNull(reqTargetWarehouseId);
        Assert.NotNull(reqDispenseMode);
        Assert.NotNull(respWarehouseId);
        Assert.NotNull(respFulfillmentStatus);

        Assert.True(Enum.IsDefined(typeof(WarehouseLocationType), WarehouseLocationType.RealWarehouse));
        Assert.True(Enum.IsDefined(typeof(WarehouseLocationType), WarehouseLocationType.StoreInternal));

        var hasResolveMethod = typeof(IBranchContextService)
            .GetMethods()
            .Any(m => m.Name == nameof(IBranchContextService.ResolveAccessibleWarehousesAsync));
        Assert.True(hasResolveMethod);
    }
}
