using System.Reflection;
using System.Security.Claims;
using System.Text;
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
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class OpeningBalanceTests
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
    public void OpeningBalancesController_HasAuthorizeAndOpeningBalanceManagePermission()
    {
        var type = typeof(OpeningBalancesController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());

        var permAttr = type.GetCustomAttribute<HasPermissionAttribute>();
        Assert.NotNull(permAttr);
        Assert.Equal(Permissions.Inventory.OpeningBalanceManage, permAttr!.Permission);

        var routes = type.GetCustomAttributes<RouteAttribute>().Select(r => r.Template).ToArray();
        Assert.Contains("api/inventory/opening-balances", routes);
    }

    [Theory]
    [InlineData(UserRole.Storekeeper, false)]
    [InlineData(UserRole.Cashier, false)]
    [InlineData(UserRole.BranchManager, false)]
    [InlineData(UserRole.Accountant, false)]
    [InlineData(UserRole.SuperAdmin, true)]
    [InlineData(UserRole.PlatformSuperAdmin, true)]
    public async Task PermissionFilter_RejectsNonOwnerRoles_With403(UserRole role, bool expectedAllowed)
    {
        var defaults = Permissions.GetDefaultsByRoleName(role.ToString());
        var filter = new PermissionAuthorizationFilter(Permissions.Inventory.OpeningBalanceManage);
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

    [Theory]
    [InlineData("Storekeeper", new[] { Permissions.Inventory.OpeningBalanceManage }, false)]
    [InlineData("Cashier", new[] { Permissions.Inventory.OpeningBalanceManage }, false)]
    [InlineData("Sales", new[] { Permissions.Inventory.OpeningBalanceManage }, false)]
    [InlineData("BranchManager", new[] { Permissions.Inventory.OpeningBalanceManage }, false)]
    [InlineData("Accountant", new string[0], false)]
    [InlineData("Accountant", new[] { Permissions.Inventory.OpeningBalanceManage }, true)]
    [InlineData("SuperAdmin", new string[0], true)]
    [InlineData("PlatformSuperAdmin", new string[0], true)]
    [InlineData("Owner", new string[0], true)]
    [InlineData("Admin", new string[0], true)]
    public void IsRoleEligibleForOpeningBalance_EnforcesStrictOwnerAdminIsolation(
        string role,
        string[] grantedPermissions,
        bool expectedEligible)
    {
        Assert.Equal(expectedEligible, OpeningBalancesController.IsRoleEligibleForOpeningBalance(role, grantedPermissions));
    }

    [Theory]
    [InlineData(0, 5000, 10, 8000, 8000)]
    [InlineData(10, 1000, 10, 2000, 1500)]
    [InlineData(5, 100, 15, 200, 175)]
    [InlineData(3, 10, 2, 15, 12)]
    public void CalculateWeightedAverageCost_ComputesExactDecimalWeightedCost(
        int existingQty,
        decimal existingCost,
        int addedQty,
        decimal addedCost,
        decimal expectedWeightedCost)
    {
        var result = OpeningBalanceService.CalculateWeightedAverageCost(existingQty, existingCost, addedQty, addedCost);
        Assert.Equal(expectedWeightedCost, result);
    }

    [Fact]
    public void GenerateTemplateXlsx_RoundTripsHeadersCleanly()
    {
        var headers = new[] { "SKU", "Barcode", "Name", "Unit", "Category", "Quantity", "CostPrice", "SellingPrice", "ShelfCode", "MinStockLevel" };
        var bytes = SpreadsheetXmlHelper.GenerateXlsxTemplate("OpeningBalances", headers);

        using var ms = new MemoryStream(bytes);
        var rows = SpreadsheetXmlHelper.ParseXlsxRows(ms);

        Assert.Single(rows);
        Assert.Equal(headers, rows[0]);
    }

    [Fact]
    public async Task GenerateTemplateCsv_RoundTripsHeadersCleanly()
    {
        var headers = new[] { "SKU", "Name", "Quantity", "CostPrice" };
        var bytes = SpreadsheetXmlHelper.GenerateCsvTemplate(headers);

        using var ms = new MemoryStream(bytes);
        var rows = await SpreadsheetXmlHelper.ParseCsvRowsAsync(ms, CancellationToken.None);

        Assert.Single(rows);
        Assert.Equal(headers, rows[0]);
    }

    [Theory]
    [InlineData("15", true, 15)]
    [InlineData("٢٥", true, 25)]
    [InlineData("0", false, 0)]
    [InlineData("-4", false, 0)]
    [InlineData("3.5", false, 0)]
    public void TryParsePositiveInt_EnforcesStrictlyPositiveWholeNumbersAndLatinDigits(
        string raw,
        bool expectedValid,
        int expectedValue)
    {
        var ok = SpreadsheetXmlHelper.TryParsePositiveInt(raw, out var value);
        Assert.Equal(expectedValid, ok);
        Assert.Equal(expectedValue, value);
    }

    [Theory]
    [InlineData("OpeningBalance", "Inbound")]
    [InlineData("OPENING_BALANCE", "Inbound")]
    [InlineData("OPENING_STOCK", "Inbound")]
    [InlineData("Outbound", "Outbound")]
    public void NormalizeDashboardMovementType_MapsOpeningBalanceAsInboundFlow(string raw, string expected)
    {
        Assert.Equal(expected, InventoryController.NormalizeDashboardMovementType(raw));
    }

    [Theory]
    [InlineData("اسم المادة", "name")]
    [InlineData("البيان", "name")]
    [InlineData("Product Name", "name")]
    [InlineData("الموجود", "quantity")]
    [InlineData("الرصيد", "quantity")]
    [InlineData("Opening Stock", "quantity")]
    [InlineData("سعر الشراء", "costprice")]
    [InlineData("الكلفة", "costprice")]
    [InlineData("Unit Cost", "costprice")]
    [InlineData("سعر المفرد", "sellingprice")]
    [InlineData("Retail Price", "sellingprice")]
    [InlineData("الباركود", "barcode")]
    [InlineData("الكود", "sku")]
    [InlineData("المجموعة", "category")]
    [InlineData("وحدة القياس", "unit")]
    [InlineData("الموقع", "shelfcode")]
    public void DetectSpreadsheetColumns_AutoMapsBilingualSynonyms(string header, string expectedField)
    {
        var (fieldMap, detected) = OpeningBalanceService.DetectSpreadsheetColumns(new[] { header });

        Assert.Single(detected);
        Assert.True(detected[0].AutoMatched);
        Assert.Equal(expectedField, detected[0].MappedField);
        Assert.Equal(0, fieldMap[expectedField]);
    }

    [Fact]
    public void DetectSpreadsheetColumns_LeavesUnrecognizedColumnsUnmapped_AndRespectsOverrides()
    {
        var headers = new[] { "اسم الصنف", "عمود غريب", "التكلفة" };

        var (autoMap, autoDetected) = OpeningBalanceService.DetectSpreadsheetColumns(headers);
        Assert.Equal(2, autoMap.Count);
        Assert.Null(autoDetected[1].MappedField);
        Assert.False(autoDetected[1].AutoMatched);

        var overrides = new Dictionary<int, string>
        {
            [0] = "name",
            [1] = "quantity",
            [2] = "costprice"
        };
        var (overrideMap, overrideDetected) = OpeningBalanceService.DetectSpreadsheetColumns(headers, overrides);
        Assert.Equal(1, overrideMap["quantity"]);
        Assert.Equal("quantity", overrideDetected[1].MappedField);
    }
}
