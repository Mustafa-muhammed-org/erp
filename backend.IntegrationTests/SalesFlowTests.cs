using System.Net;
using System.Net.Http.Json;
using ERP.Warehouse.IntegrationTests.Infrastructure;
using Xunit;

namespace ERP.Warehouse.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SalesFlowTests
{
    private readonly ErpApiFixture _fixture;

    public SalesFlowTests(ErpApiFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task CashSale_DeductsStock_AndPostsTheServerTotalToTheCashBox()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("SALE-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 10);

        var sale = await HttpAssert.ReadAsync(await tenant.SellCashAsync(product, 2), HttpStatusCode.Created);
        var invoiceId = sale.GetProperty("invoiceId").GetGuid();

        Assert.Equal(8m, await tenant.StockAsync(product));
        Assert.Equal(100000m, await tenant.ScalarAsync<decimal>(
            "SELECT total_amount FROM sales_invoices WHERE id = @id", ("id", invoiceId)));
        Assert.Equal(100000m, await tenant.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(amount), 0) FROM treasury_transactions WHERE tenant_id = @tenant AND transaction_type = 'RECEIPT'",
            ("tenant", tenant.TenantId)));
    }

    [Fact]
    public async Task TwoSalesOfTheLastUnitAtOnce_OnlyOneSucceeds_AndStockNeverGoesNegative()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("LAST-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 1);

        var responses = await Task.WhenAll(tenant.SellCashAsync(product, 1), tenant.SellCashAsync(product, 1));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var rejected = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(0m, await tenant.StockAsync(product));
        Assert.Equal(1L, await tenant.ScalarAsync<long>(
            "SELECT COUNT(*) FROM sales_invoices WHERE tenant_id = @tenant", ("tenant", tenant.TenantId)));
    }

    [Fact]
    public async Task Return_RestocksTheItem_RefundsTheSameCashBox_AndMarksTheInvoice()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("RET-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 5);
        var invoiceId = (await HttpAssert.ReadAsync(await tenant.SellCashAsync(product, 2), HttpStatusCode.Created))
            .GetProperty("invoiceId").GetGuid();

        var returnable = await HttpAssert.ReadAsync(
            await tenant.Client.GetAsync($"/api/invoices/{invoiceId}/returnable-items"), HttpStatusCode.OK);
        var lineId = returnable.EnumerateArray().Single().GetProperty("itemId").GetGuid();

        var result = await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync($"/api/sales/invoices/{invoiceId}/return", new
        {
            items = new[] { new { invoiceItemId = lineId, productId = product, quantity = 1 } }
        }), HttpStatusCode.OK);

        Assert.Equal("PARTIAL_RETURN", result.GetProperty("returnStatus").GetString());
        Assert.Equal(50000m, result.GetProperty("returnedAmount").GetDecimal());
        Assert.Equal(4m, await tenant.StockAsync(product));

        var receiptBox = await tenant.ScalarAsync<Guid>(
            "SELECT cash_box_id FROM treasury_transactions WHERE tenant_id = @tenant AND transaction_type = 'RECEIPT'",
            ("tenant", tenant.TenantId));
        var refundBox = await tenant.ScalarAsync<Guid>(
            "SELECT cash_box_id FROM treasury_transactions WHERE tenant_id = @tenant AND transaction_type = 'PAYMENT'",
            ("tenant", tenant.TenantId));
        Assert.Equal(receiptBox, refundBox);
        Assert.Equal(50000m, await tenant.ScalarAsync<decimal>(
            "SELECT amount FROM treasury_transactions WHERE tenant_id = @tenant AND transaction_type = 'PAYMENT'",
            ("tenant", tenant.TenantId)));

        var overReturn = await tenant.Client.PostAsJsonAsync($"/api/sales/invoices/{invoiceId}/return", new
        {
            items = new[] { new { invoiceItemId = lineId, productId = product, quantity = 2 } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, overReturn.StatusCode);
        Assert.Equal("ERR_RETURN_QTY_EXCEEDS_SOLD", await HttpAssert.ErrorCodeAsync(overReturn));
        Assert.Equal(4m, await tenant.StockAsync(product));
    }

    [Fact]
    public async Task Cancel_IsRefusedOnceTheInvoiceHasReturns()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        await tenant.OpenShiftAsync();
        var product = await tenant.CreateProductAsync("CXL-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 5);
        var invoiceId = (await HttpAssert.ReadAsync(await tenant.SellCashAsync(product, 2), HttpStatusCode.Created))
            .GetProperty("invoiceId").GetGuid();
        var returnable = await HttpAssert.ReadAsync(
            await tenant.Client.GetAsync($"/api/invoices/{invoiceId}/returnable-items"), HttpStatusCode.OK);
        var lineId = returnable.EnumerateArray().Single().GetProperty("itemId").GetGuid();
        await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync($"/api/sales/invoices/{invoiceId}/return", new
        {
            items = new[] { new { invoiceItemId = lineId, productId = product, quantity = 1 } }
        }), HttpStatusCode.OK);

        var cancel = await tenant.Client.PostAsJsonAsync($"/api/sales/invoices/{invoiceId}/cancel", new { reason = "integration test" });

        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);
        Assert.Equal("ERR_INVOICE_HAS_RETURNS", await HttpAssert.ErrorCodeAsync(cancel));
        Assert.Equal(4m, await tenant.StockAsync(product));
    }
}
