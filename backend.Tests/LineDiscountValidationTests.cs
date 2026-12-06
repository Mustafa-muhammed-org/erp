using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class LineDiscountValidationTests
{
    [Theory]
    [InlineData("PERCENT", 0)]
    [InlineData("PERCENT", 10)]
    [InlineData("PERCENT", 100)]
    [InlineData("FIXED", 0)]
    [InlineData("FIXED", 4000)]
    [InlineData("FIXED", 10000)]
    [InlineData("NONE", 0)]
    [InlineData("percent", 25)]
    public void Valid_discount_input_is_accepted(string discountType, decimal discountValue)
    {
        Assert.Null(DiscountEngineService.GetLinePricingInputError(10000m, null, false, discountType, discountValue));
    }

    [Fact]
    public void Missing_discount_type_with_zero_value_is_accepted()
    {
        Assert.Null(DiscountEngineService.GetLinePricingInputError(10000m, null, false, null, 0m));
    }

    [Theory]
    [InlineData("PERCENT", 100.01)]
    [InlineData("PERCENT", 150)]
    [InlineData("FIXED", 10000.01)]
    [InlineData("FIXED", 15000)]
    public void Discount_larger_than_the_price_is_rejected(string discountType, decimal discountValue)
    {
        Assert.Equal("ERR_LINE_DISCOUNT_EXCEEDS_PRICE",
            DiscountEngineService.GetLinePricingInputError(10000m, null, false, discountType, discountValue));
    }

    [Theory]
    [InlineData("PERCENT", -5)]
    [InlineData("FIXED", -1)]
    [InlineData("NONE", 500)]
    [InlineData("COUPON", 10)]
    public void Negative_contradictory_or_unknown_discount_is_rejected(string discountType, decimal discountValue)
    {
        Assert.Equal("ERR_INVALID_DISCOUNT",
            DiscountEngineService.GetLinePricingInputError(10000m, null, false, discountType, discountValue));
    }

    [Fact]
    public void Negative_discount_is_rejected_even_with_an_explicit_unit_price()
    {
        Assert.Equal("ERR_INVALID_DISCOUNT",
            DiscountEngineService.GetLinePricingInputError(10000m, 9000m, true, "FIXED", -1000m));
    }

    [Fact]
    public void Negative_unit_price_is_rejected()
    {
        Assert.Equal("ERR_INVALID_UNIT_PRICE",
            DiscountEngineService.GetLinePricingInputError(10000m, -1m, true, "NONE", 0m));
        Assert.Equal("ERR_INVALID_UNIT_PRICE",
            DiscountEngineService.GetLinePricingInputError(10000m, -1m, false, "PERCENT", 10m));
    }

    [Fact]
    public void Explicit_unit_price_sets_the_price_and_the_discount_fields_are_not_applied()
    {
        // manual_override: the client sends the agreed price with the difference as a FIXED discount.
        Assert.Null(DiscountEngineService.GetLinePricingInputError(10000m, 7000m, true, "FIXED", 3000m));
    }

    [Theory]
    [InlineData("PERCENT", 10, 1000, 9000)]
    [InlineData("PERCENT", 100, 10000, 0)]
    [InlineData("FIXED", 2500, 2500, 7500)]
    [InlineData("FIXED", 10000, 10000, 0)]
    [InlineData("NONE", 0, 0, 10000)]
    public void CalculateDiscount_never_returns_a_discount_above_the_price_for_valid_input(
        string discountType, decimal discountValue, decimal expectedAmount, decimal expectedFinal)
    {
        var (amount, _, finalPrice) = DiscountEngineService.CalculateDiscount(10000m, discountType, discountValue);
        Assert.Equal(expectedAmount, amount);
        Assert.Equal(expectedFinal, finalPrice);
    }
}
