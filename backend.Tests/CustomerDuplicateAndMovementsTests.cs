using System.Reflection;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ERP.Warehouse.Tests;

public class CustomerDuplicateAndMovementsTests
{
    [Theory]
    [InlineData("باسم   مثقال ", "باسم مثقال")]
    [InlineData("  Ali  Hassan  ", "ali hassan")]
    [InlineData(null, "")]
    public void NormalizeCustomerName_CollapsesWhitespaceAndLowercases(string? input, string expected)
    {
        Assert.Equal(expected, CustomersController.NormalizeCustomerName(input));
    }

    [Fact]
    public void CustomersController_UpdateCustomer_HasAuthorizePutAndCustomersManagePermission()
    {
        var type = typeof(CustomersController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());

        var updateMethod = type.GetMethod(nameof(CustomersController.UpdateCustomer));
        Assert.NotNull(updateMethod);

        var httpPut = updateMethod!.GetCustomAttribute<HttpPutAttribute>();
        Assert.NotNull(httpPut);
        Assert.Equal("{id:guid}", httpPut!.Template);

        var permAttr = updateMethod.GetCustomAttribute<HasPermissionAttribute>();
        Assert.NotNull(permAttr);
        Assert.Equal(Permissions.Sales.CustomersManage, permAttr!.Permission);
    }

    [Theory]
    [InlineData("Inbound_Purchase_Receipt", "Inbound")]
    [InlineData("Warehouse Dispatch Release", "Outbound")]
    [InlineData("Sales Invoice", "Outbound")]
    [InlineData("POS Sale", "Outbound")]
    [InlineData("Purchase_Cancellation", "Outbound")]
    [InlineData("OpeningBalance", "Inbound")]
    [InlineData("SalesReturn", "Inbound")]
    [InlineData("Transfer", "Transfer")]
    public void NormalizeDashboardMovementType_MapsRawMovementStrings(string rawType, string expectedNormalized)
    {
        Assert.Equal(expectedNormalized, InventoryController.NormalizeDashboardMovementType(rawType));
    }

    [Fact]
    public void ResolveMovementOperatorDisplayName_MasksUuidsAndEmailsAndResolvesUsers()
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["3ec1a870-494b-915b-b7a1-e9d525330001"] = "علوان",
            ["aloan@mustafa-store0"] = "علوان",
            ["mustafa@mustafa-store0"] = "MUSTAFA"
        };

        Assert.Equal("علوان", InventoryController.ResolveMovementOperatorDisplayName("3ec1a870-494b-915b-b7a1-e9d525330001", lookup));
        Assert.Equal("علوان", InventoryController.ResolveMovementOperatorDisplayName("aloan@mustafa-store0", lookup));
        Assert.Equal("MUSTAFA", InventoryController.ResolveMovementOperatorDisplayName("mustafa@mustafa-store0", lookup));
        Assert.Equal("النظام", InventoryController.ResolveMovementOperatorDisplayName("System", lookup));
        Assert.Equal("النظام", InventoryController.ResolveMovementOperatorDisplayName(null, lookup));
        Assert.Equal("النظام", InventoryController.ResolveMovementOperatorDisplayName("99999999-1111-2222-3333-444444444444", lookup));
        Assert.Equal("النظام", InventoryController.ResolveMovementOperatorDisplayName("unknown@store0", lookup));
    }

    [Fact]
    public void ResolveMovementRoute_PreventsSelfReferentialRoutesForSalesAndDispatch()
    {
        var salesRoute = InventoryController.ResolveMovementRoute("Sales Invoice", "Outbound", "مخزن بغداد", null);
        Assert.Equal("مخزن بغداد", salesRoute.FromLocation);
        Assert.Equal("عميل (مبيعات)", salesRoute.ToLocation);

        var selfSameSalesRoute = InventoryController.ResolveMovementRoute("Sales Invoice", "Outbound", "مخزن بغداد", "مخزن بغداد");
        Assert.Equal("مخزن بغداد", selfSameSalesRoute.FromLocation);
        Assert.Equal("عميل (مبيعات)", selfSameSalesRoute.ToLocation);

        var dispatchRoute = InventoryController.ResolveMovementRoute("Warehouse Dispatch Release", "Outbound", "مخزن بغداد", null);
        Assert.Equal("مخزن بغداد", dispatchRoute.FromLocation);
        Assert.Equal("صرف وتجهيز", dispatchRoute.ToLocation);

        var inboundRoute = InventoryController.ResolveMovementRoute("Inbound_Purchase_Receipt", "Inbound", null, "مخزن بغداد");
        Assert.Equal("مورد معتمد", inboundRoute.FromLocation);
        Assert.Equal("مخزن بغداد", inboundRoute.ToLocation);
    }

    [Fact]
    public void CustomerLedgerTransactionTypes_MatchPostgresCheckConstraint()
    {
        Assert.Equal("CREDIT_SALE", CustomerLedgerTransactionTypes.CreditSale);
        Assert.Equal("RECEIPT_VOUCHER", CustomerLedgerTransactionTypes.ReceiptVoucher);
        Assert.Equal("CREDIT_NOTE", CustomerLedgerTransactionTypes.CreditNote);
        Assert.Equal("OPENING_BALANCE", CustomerLedgerTransactionTypes.OpeningBalance);

        Assert.Contains(CustomerLedgerTransactionTypes.CreditSale, CustomerLedgerTransactionTypes.Allowed);
        Assert.Contains(CustomerLedgerTransactionTypes.ReceiptVoucher, CustomerLedgerTransactionTypes.Allowed);
        Assert.Contains(CustomerLedgerTransactionTypes.CreditNote, CustomerLedgerTransactionTypes.Allowed);
        Assert.Contains(CustomerLedgerTransactionTypes.OpeningBalance, CustomerLedgerTransactionTypes.Allowed);
        Assert.DoesNotContain("CREDIT_INVOICE", CustomerLedgerTransactionTypes.Allowed);
        Assert.DoesNotContain("SALES_RETURN", CustomerLedgerTransactionTypes.Allowed);
        Assert.DoesNotContain("INSTALLMENT_PAYMENT", CustomerLedgerTransactionTypes.Allowed);
    }
}
