using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using Xunit;

namespace ERP.Warehouse.Tests;

public class SettingsRbacAndProfileTests
{
    private static AuthorizationFilterContext CreateAuthFilterContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    private static ClaimsPrincipal CreateCashierPrincipal() =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim("tenant_id", Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Name, "ali"),
            new Claim(ClaimTypes.Role, nameof(UserRole.Cashier)),
            new Claim("permissions", Permissions.POS.TerminalAccess),
            new Claim("permissions", Permissions.Sales.InvoicesCreate),
            new Claim("permissions", Permissions.POS.ShiftsManage),
        }, "Bearer"));

    private static ClaimsPrincipal CreateSuperAdminPrincipal() =>
        new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim("tenant_id", Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Name, "owner"),
            new Claim(ClaimTypes.Role, nameof(UserRole.SuperAdmin)),
        }, "Bearer"));

    [Theory]
    [InlineData(Permissions.System.SettingsManage)]
    [InlineData(Permissions.System.UsersManage)]
    public async Task PermissionFilter_RejectsCashier_With403ErrForbidden(string requiredPermission)
    {
        var filter = new PermissionAuthorizationFilter(requiredPermission);
        var context = CreateAuthFilterContext(CreateCashierPrincipal());

        await filter.OnAuthorizationAsync(context);

        var objResult = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objResult.StatusCode);

        var errorCodeProp = objResult.Value?.GetType().GetProperty("errorCode")?.GetValue(objResult.Value)?.ToString();
        Assert.Equal("ERR_FORBIDDEN_PERMISSION_DENIED", errorCodeProp);
    }

    [Theory]
    [InlineData(Permissions.System.SettingsManage)]
    [InlineData(Permissions.System.UsersManage)]
    public async Task PermissionFilter_AllowsSuperAdmin(string requiredPermission)
    {
        var filter = new PermissionAuthorizationFilter(requiredPermission);
        var context = CreateAuthFilterContext(CreateSuperAdminPrincipal());

        await filter.OnAuthorizationAsync(context);

        Assert.Null(context.Result);
    }

    [Fact]
    public void SystemSettingsAndStaffEndpoints_EnforceRequiredPermissions()
    {
        static string[] GetRequiredPermissions(Type controllerType, string methodName)
        {
            var method = controllerType.GetMethod(methodName);
            Assert.NotNull(method);
            return method!
                .GetCustomAttributes<HasPermissionAttribute>(inherit: true)
                .Select(a => a.Permission)
                .ToArray();
        }

        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(CompanySettingsController), nameof(CompanySettingsController.UpdateSettings)));

        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyController), nameof(LoyaltyController.UpdateSettings)));
        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyController), nameof(LoyaltyController.ToggleSettings)));

        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyRewardsController), nameof(LoyaltyRewardsController.CreateReward)));
        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyRewardsController), nameof(LoyaltyRewardsController.UpdateReward)));
        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyRewardsController), nameof(LoyaltyRewardsController.ToggleReward)));
        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(LoyaltyRewardsController), nameof(LoyaltyRewardsController.DeleteReward)));

        Assert.Contains(Permissions.System.UsersManage,
            GetRequiredPermissions(typeof(UsersController), nameof(UsersController.GetUsers)));

        Assert.Contains(Permissions.System.UsersManage,
            GetRequiredPermissions(typeof(AuthController), nameof(AuthController.GetAllUsers)));
        Assert.Contains(Permissions.System.UsersManage,
            GetRequiredPermissions(typeof(AuthController), nameof(AuthController.CreateUserAccount)));
        Assert.Contains(Permissions.System.UsersManage,
            GetRequiredPermissions(typeof(AuthController), nameof(AuthController.ToggleUserStatus)));
        Assert.Contains(Permissions.System.UsersManage,
            GetRequiredPermissions(typeof(AuthController), nameof(AuthController.ResetUserPassword)));

        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(TenantSubscriptionController), nameof(TenantSubscriptionController.UpdateTaxSettings)));

        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(BranchesController), nameof(BranchesController.CreateBranch)));
        Assert.Contains(Permissions.System.SettingsManage,
            GetRequiredPermissions(typeof(BranchesController), nameof(BranchesController.UpdateBranch)));
    }

    [Fact]
    public void SelfServiceProfileAndPasswordEndpoints_AllowAnyAuthenticatedUser()
    {
        var updateProfileMethod = typeof(AuthController).GetMethod(nameof(AuthController.UpdateCurrentUserProfile));
        var changePasswordMethod = typeof(AuthController).GetMethod(nameof(AuthController.ChangeCurrentUserPassword));

        Assert.NotNull(updateProfileMethod);
        Assert.NotNull(changePasswordMethod);

        Assert.NotNull(updateProfileMethod!.GetCustomAttribute<AuthorizeAttribute>());
        Assert.NotNull(changePasswordMethod!.GetCustomAttribute<AuthorizeAttribute>());

        Assert.Empty(updateProfileMethod.GetCustomAttributes<HasPermissionAttribute>(inherit: true));
        Assert.Empty(changePasswordMethod.GetCustomAttributes<HasPermissionAttribute>(inherit: true));
    }

    [Fact]
    public void GenerateJwtToken_EmbedsUpdatedSecurityStamp_SoOldTokensAreInvalidated()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = "TestSigningKey_AtLeast32BytesLong_2026!!",
                ["Jwt:Issuer"] = "ZiloX.ERP.Api",
                ["Jwt:Audience"] = "ZiloX.ERP.Clients"
            })
            .Build();

        var newStamp = Guid.NewGuid().ToString("N");
        var profile = new UserProfileDto
        {
            Id = Guid.NewGuid().ToString(),
            Username = "ali@m",
            FullName = "Ali Cashier",
            Email = "ali@m.zilox.com",
            Role = UserRole.Cashier,
            TenantId = Guid.NewGuid().ToString(),
            TenantSlug = "m",
            BranchId = Guid.NewGuid().ToString(),
            SecurityStamp = newStamp,
            TenantSecurityStamp = Guid.NewGuid().ToString("N"),
            PermissionsList = new List<string> { Permissions.POS.TerminalAccess }
        };

        var jwtString = AuthController.GenerateJwtToken(profile, config);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwtString);

        Assert.Equal(newStamp, parsed.Claims.FirstOrDefault(c => c.Type == "security_stamp")?.Value);
        Assert.Equal("Cashier", parsed.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role || c.Type == "role")?.Value);
    }
}
