using ERP.Warehouse.Api.Controllers;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class SalesReturnPathTests
{
    [Theory]
    [InlineData(null, "PENDING_INSPECTION")]
    [InlineData("", "PENDING_INSPECTION")]
    [InlineData("pending_inspection", "PENDING_INSPECTION")]
    [InlineData(" SENT_TO_MAINTENANCE ", "SENT_TO_MAINTENANCE")]
    public void ReturnRequestDecision_AcceptsInspectionAndMaintenance(string? decision, string expected)
    {
        Assert.Equal(expected, SalesReturnService.NormalizeReturnRequestDecision(decision));
    }

    [Theory]
    [InlineData("APPROVED_RESTOCKED")]
    [InlineData("RESTOCKED")]
    [InlineData("REJECTED")]
    [InlineData("anything")]
    public void ReturnRequestDecision_RejectsImmediateRestockAndUnknownValues(string decision)
    {
        Assert.Null(SalesReturnService.NormalizeReturnRequestDecision(decision));
    }

    [Fact]
    public void ReturnSerials_SerializedLineNeedsOneDistinctSerialPerUnit()
    {
        Assert.Null(SalesReturnService.CheckReturnSerials(true, 2, new[] { "SN-1", "SN-2" }));
        Assert.Equal("ERR_RETURN_SERIALS_REQUIRED", SalesReturnService.CheckReturnSerials(true, 2, new[] { "SN-1" }));
        Assert.Equal("ERR_RETURN_SERIALS_REQUIRED", SalesReturnService.CheckReturnSerials(true, 1, Array.Empty<string>()));
        Assert.Equal("ERR_RETURN_SERIALS_REQUIRED", SalesReturnService.CheckReturnSerials(true, 2, new[] { "SN-1", "sn-1" }));
        Assert.Equal("ERR_RETURN_SERIALS_REQUIRED", SalesReturnService.CheckReturnSerials(true, 1, new[] { "SN-1", "SN-2" }));
    }

    [Fact]
    public void ReturnSerials_LineWithoutTrackingMustNotCarrySerials()
    {
        Assert.Null(SalesReturnService.CheckReturnSerials(false, 3, Array.Empty<string>()));
        Assert.Equal("ERR_INVALID_RETURN_ITEMS", SalesReturnService.CheckReturnSerials(false, 1, new[] { "SN-1" }));
    }

    [Fact]
    public void NormalizeSerials_TrimsAndDropsBlanks()
    {
        Assert.Equal(new[] { "SN-1", "SN-2" }, SalesReturnService.NormalizeSerials(new[] { " SN-1 ", "", "   ", "SN-2" }));
        Assert.Empty(SalesReturnService.NormalizeSerials(null));
    }

    [Fact]
    public void ReturnRequestDto_DoesNotAcceptClientRmaNumberWarrantyOrCurrency()
    {
        var props = typeof(CreateInvoiceReturnRequestDto).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.DoesNotContain("RmaNumber", props);
        Assert.DoesNotContain("WarrantyStatus", props);
        Assert.DoesNotContain("Currency", props);
    }

    [Fact]
    public void StructuredReturnItemDto_CarriesSerialNumbers()
    {
        Assert.NotNull(typeof(StructuredInvoiceReturnItemDto).GetProperty(nameof(StructuredInvoiceReturnItemDto.SerialNumbers)));
    }
}
