using System.Net;
using System.Net.Http.Json;
using ERP.Warehouse.IntegrationTests.Infrastructure;
using Xunit;

namespace ERP.Warehouse.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class FinanceFlowTests
{
    private readonly ErpApiFixture _fixture;

    public FinanceFlowTests(ErpApiFixture fixture) => _fixture = fixture;

    /// <summary>Balance of the cash box that took the first money in for this company (the sale or down payment).</summary>
    private static Task<decimal> DefaultCashBoxBalanceAsync(TenantSession tenant) =>
        tenant.ScalarAsync<decimal>(
            @"SELECT current_balance FROM cash_boxes WHERE id =
                (SELECT cash_box_id FROM treasury_transactions WHERE tenant_id = @tenant ORDER BY created_at LIMIT 1)",
            ("tenant", tenant.TenantId));

    [Fact]
    public async Task QuickExpense_PaysFromTheCashBox_AndIsRefusedWhenTheBoxIsShort()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("EXP-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 5);
        await HttpAssert.ReadAsync(await tenant.SellCashAsync(product, 2), HttpStatusCode.Created);
        Assert.Equal(100000m, await DefaultCashBoxBalanceAsync(tenant));

        var expense = await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync("/api/finance/expenses/quick", new
        {
            amount = 30000m,
            currency = "IQD",
            expenseCategoryId = "TRANSPORT"
        }), HttpStatusCode.OK);

        Assert.Equal(70000m, expense.GetProperty("balanceAfter").GetDecimal());
        Assert.Equal(70000m, await DefaultCashBoxBalanceAsync(tenant));

        var tooMuch = await tenant.Client.PostAsJsonAsync("/api/finance/expenses/quick", new
        {
            amount = 70000.01m,
            currency = "IQD",
            expenseCategoryId = "TRANSPORT"
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Equal("ERR_INSUFFICIENT_TREASURY_BALANCE", await HttpAssert.ErrorCodeAsync(tooMuch));
        Assert.Equal(70000m, await DefaultCashBoxBalanceAsync(tenant));
    }

    [Fact]
    public async Task InstallmentSale_CreatesTheContractAndDebt_AndAPaymentLowersBoth()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("INS-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 5);
        var customer = await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync("/api/customers", new
        {
            name = "Installment Customer",
            phone = "07701234567"
        }), HttpStatusCode.OK);
        var customerId = customer.GetProperty("id").GetGuid();

        await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync("/api/pos/invoices", new
        {
            warehouseId = tenant.WarehouseId,
            customerId,
            paymentMethod = "INSTALLMENT",
            installmentPlan = new { months = 3, downPayment = 30000m, guarantorName = "Guarantor", guarantorPhone = "07707654321" },
            items = new[] { new { productId = product, quantity = 3 } }
        }), HttpStatusCode.Created);

        // 3 × 50,000 = 150,000; 30,000 down; 120,000 owed in three payments of 40,000.
        Assert.Equal(120000m, await tenant.ScalarAsync<decimal>(
            "SELECT current_balance FROM customers WHERE id = @id", ("id", customerId)));
        var contractId = await tenant.ScalarAsync<Guid>(
            "SELECT id FROM installment_contracts WHERE customer_id = @id", ("id", customerId));
        Assert.Equal(120000m, await tenant.ScalarAsync<decimal>(
            "SELECT remaining_amount FROM installment_contracts WHERE id = @id", ("id", contractId)));
        Assert.Equal(3L, await tenant.ScalarAsync<long>(
            "SELECT COUNT(*) FROM installment_schedule_items WHERE contract_id = @id AND amount = 40000", ("id", contractId)));
        Assert.Equal(30000m, await DefaultCashBoxBalanceAsync(tenant));

        var firstItem = await tenant.ScalarAsync<Guid>(
            "SELECT id FROM installment_schedule_items WHERE contract_id = @id AND installment_number = 1", ("id", contractId));
        await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync("/api/installments/pay", new
        {
            scheduleItemId = firstItem,
            paidAmount = 40000m,
            paymentMethod = "CASH"
        }), HttpStatusCode.OK);

        Assert.Equal(80000m, await tenant.ScalarAsync<decimal>(
            "SELECT current_balance FROM customers WHERE id = @id", ("id", customerId)));
        Assert.Equal(80000m, await tenant.ScalarAsync<decimal>(
            "SELECT remaining_amount FROM installment_contracts WHERE id = @id", ("id", contractId)));
        Assert.Equal(40000m, await tenant.ScalarAsync<decimal>(
            "SELECT paid_amount FROM installment_schedule_items WHERE id = @id", ("id", firstItem)));
        Assert.Equal(70000m, await DefaultCashBoxBalanceAsync(tenant));
    }
}
