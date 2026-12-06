using System.Net;
using System.Net.Http.Json;
using ERP.Warehouse.IntegrationTests.Infrastructure;
using Xunit;

namespace ERP.Warehouse.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class PurchaseFlowTests
{
    private readonly ErpApiFixture _fixture;

    public PurchaseFlowTests(ErpApiFixture fixture) => _fixture = fixture;

    private static object CreditBill(Guid warehouseId, Guid productId, int quantity, decimal unitCost, decimal clientNetTotal) => new
    {
        supplierId = (Guid?)null,
        newSupplierName = "Integration Supplier",
        supplierRefNo = $"SUP-{Guid.NewGuid():N}"[..12],
        invoiceDate = DateTime.UtcNow,
        targetWarehouseId = warehouseId,
        paymentTerms = "CREDIT",
        paymentType = "CREDIT",
        subtotal = clientNetTotal,
        discountAmount = 0m,
        shippingCost = 0m,
        netTotal = clientNetTotal,
        paidAmount = 0m,
        balanceDue = clientNetTotal,
        items = new[]
        {
            new
            {
                productId,
                sku = "PUR-1",
                name = "Product PUR-1",
                unitOfMeasure = "Piece",
                quantity = (decimal)quantity,
                unitCost,
                sellingPrice = (decimal?)50000m,
                lineTotal = quantity * unitCost,
                isNewProduct = false
            }
        }
    };

    /// <summary>A bill waits for the warehouse to confirm the goods receipt before stock comes in.</summary>
    private static async Task ReceiveAllAsync(TenantSession tenant, System.Text.Json.JsonElement bill)
    {
        var receiptId = bill.GetProperty("goodsReceiptId").GetGuid();
        var list = await HttpAssert.ReadAsync(
            await tenant.Client.GetAsync($"/api/goods-receipts?warehouseId={tenant.WarehouseId}"), HttpStatusCode.OK);
        var receipt = list.GetProperty("data").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == receiptId);
        var items = receipt.GetProperty("items").EnumerateArray()
            .Select(i => new { itemId = i.GetProperty("id").GetGuid(), receivedQuantity = i.GetProperty("orderedQuantity").GetDecimal() })
            .ToArray();
        await HttpAssert.ReadAsync(
            await tenant.Client.PostAsJsonAsync($"/api/goods-receipts/{receiptId}/confirm", new { items }),
            HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreditPurchase_AddsStock_AveragesTheCost_AndOwesTheSupplier()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        var product = await tenant.CreateProductAsync("PUR-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 10);

        var bill = await HttpAssert.ReadAsync(
            await tenant.Client.PostAsJsonAsync("/api/purchases", CreditBill(tenant.WarehouseId, product, 10, 30000m, 300000m)),
            HttpStatusCode.OK);

        Assert.Equal(300000m, bill.GetProperty("netTotal").GetDecimal());
        Assert.Equal(10m, await tenant.StockAsync(product));
        await ReceiveAllAsync(tenant, bill);
        Assert.Equal(20m, await tenant.StockAsync(product));
        // Weighted average: (10 × 40,000 + 10 × 30,000) / 20.
        Assert.Equal(35000m, await tenant.ScalarAsync<decimal>(
            "SELECT cost_price FROM products WHERE id = @id", ("id", product)));
        Assert.Equal(300000m, await tenant.ScalarAsync<decimal>(
            "SELECT current_balance FROM suppliers WHERE tenant_id = @tenant", ("tenant", tenant.TenantId)));
    }

    [Fact]
    public async Task Purchase_WithClientTotalsThatDisagreeWithTheLines_IsRejectedAndChangesNothing()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        var product = await tenant.CreateProductAsync("PUR-1", costPrice: 40000m, sellingPrice: 50000m);
        await tenant.AddStockAsync(product, 10);

        var response = await tenant.Client.PostAsJsonAsync("/api/purchases",
            CreditBill(tenant.WarehouseId, product, 10, 30000m, clientNetTotal: 1m));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("ERR_PURCHASE_TOTAL_MISMATCH", await HttpAssert.ErrorCodeAsync(response));
        Assert.Equal(10m, await tenant.StockAsync(product));
        Assert.Equal(0L, await tenant.ScalarAsync<long>(
            "SELECT COUNT(*) FROM purchase_bills WHERE tenant_id = @tenant", ("tenant", tenant.TenantId)));
    }

    [Fact]
    public async Task PurchaseReturn_OnSupplierCredit_TakesStockOutAndLowersTheSupplierBalanceOnApproval()
    {
        using var tenant = await TenantSession.CreateAsync(_fixture);
        var product = await tenant.CreateProductAsync("PUR-1", costPrice: 30000m, sellingPrice: 50000m);
        var bill = await HttpAssert.ReadAsync(
            await tenant.Client.PostAsJsonAsync("/api/purchases", CreditBill(tenant.WarehouseId, product, 10, 30000m, 300000m)),
            HttpStatusCode.OK);
        var billId = bill.GetProperty("billId").GetGuid();
        await ReceiveAllAsync(tenant, bill);

        var returnable = await HttpAssert.ReadAsync(
            await tenant.Client.GetAsync($"/api/purchases/bills/{billId}/returnable-items"), HttpStatusCode.OK);
        var billItemId = returnable.GetProperty("data").EnumerateArray().Single().GetProperty("purchaseBillItemId").GetGuid();

        var created = await HttpAssert.ReadAsync(await tenant.Client.PostAsJsonAsync("/api/purchases/returns", new
        {
            originalBillId = billId,
            warehouseId = tenant.WarehouseId,
            refundMethod = "SUPPLIER_CREDIT",
            returnReason = "integration test",
            items = new[] { new { purchaseBillItemId = billItemId, productId = product, returnQuantity = 4m } }
        }), HttpStatusCode.Created);
        var returnId = created.GetProperty("data").GetProperty("id").GetGuid();

        // A draft return moves nothing until it is approved.
        Assert.Equal(10m, await tenant.StockAsync(product));
        Assert.Equal(300000m, await tenant.ScalarAsync<decimal>(
            "SELECT current_balance FROM suppliers WHERE tenant_id = @tenant", ("tenant", tenant.TenantId)));

        await HttpAssert.ReadAsync(
            await tenant.Client.PostAsJsonAsync($"/api/purchases/returns/{returnId}/approve", new { notes = "ok" }),
            HttpStatusCode.OK);

        Assert.Equal(6m, await tenant.StockAsync(product));
        Assert.Equal(180000m, await tenant.ScalarAsync<decimal>(
            "SELECT current_balance FROM suppliers WHERE tenant_id = @tenant", ("tenant", tenant.TenantId)));

        var again = await tenant.Client.PostAsJsonAsync($"/api/purchases/returns/{returnId}/approve", new { notes = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(6m, await tenant.StockAsync(product));
    }
}
