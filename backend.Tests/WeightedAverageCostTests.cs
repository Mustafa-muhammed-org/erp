using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class WeightedAverageCostTests
{
    [Fact]
    public void AfterReceipt_AuditExample_100At10Then1At20()
    {
        var average = WeightedAverageCost.AfterReceipt(100m, 10m, 1m, 20m);

        Assert.Equal(10.0990m, average);
        // Selling 50 at the new average costs 504.95, not 1,000 (last price) or 500 (oldest layer).
        Assert.Equal(504.95m, 50m * average);
    }

    [Theory]
    [InlineData(0, 5000, 10, 8000, 8000)]
    [InlineData(10, 1000, 10, 2000, 1500)]
    [InlineData(5, 100, 15, 200, 175)]
    [InlineData(3, 10, 2, 15, 12)]
    public void AfterReceipt_ComputesExactWeightedCost(decimal onHand, decimal average, decimal quantity, decimal unitCost, decimal expected)
    {
        Assert.Equal(expected, WeightedAverageCost.AfterReceipt(onHand, average, quantity, unitCost));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void AfterReceipt_WhenNothingOnHand_TakesIncomingCost(decimal onHand)
    {
        Assert.Equal(7.5m, WeightedAverageCost.AfterReceipt(onHand, 99m, 3m, 7.5m));
    }

    [Fact]
    public void AfterReceipt_RoundsToFourDecimalsAwayFromZero()
    {
        // (2 × 1 + 1 × 1.00005) / 3 = 1.0000166… → 1.0000; (1 × 0 + 1 × 0.00015) / 2 = 0.000075 → 0.0001
        Assert.Equal(1.0000m, WeightedAverageCost.AfterReceipt(2m, 1m, 1m, 1.00005m));
        Assert.Equal(0.0001m, WeightedAverageCost.AfterReceipt(1m, 0m, 1m, 0.00015m));
    }

    [Fact]
    public void AfterReceipt_AtTheCurrentAverage_LeavesItUnchanged()
    {
        Assert.Equal(10.0990m, WeightedAverageCost.AfterReceipt(51m, 10.0990m, 7m, 10.0990m));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, -0.01)]
    public void AfterReceipt_RejectsNonPositiveQuantityAndNegativeCost(decimal quantity, decimal unitCost)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WeightedAverageCost.AfterReceipt(10m, 10m, quantity, unitCost));
    }

    [Fact]
    public void AfterRemovalAtCost_TakesTheReturnedValueOut()
    {
        // 101 units worth 1,020 (average 10.0990); returning the 1 unit bought at 20 leaves 100 worth 1,000.
        var average = WeightedAverageCost.AfterRemovalAtCost(101m, 10.0990m, 1m, 20m);
        Assert.Equal(10.0000m, average);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(5, 8)]
    public void AfterRemovalAtCost_WhenNothingRemains_KeepsTheAverage(decimal onHand, decimal quantity)
    {
        Assert.Equal(12.5m, WeightedAverageCost.AfterRemovalAtCost(onHand, 12.5m, quantity, 40m));
    }

    [Fact]
    public void AfterRemovalAtCost_WhenWorthMoreThanTheStock_ReturnsNull()
    {
        // 10 units worth 100; removing 5 at 25 (125) would leave 5 units worth −25.
        Assert.Null(WeightedAverageCost.AfterRemovalAtCost(10m, 10m, 5m, 25m));
    }

    [Fact]
    public void LandedUnitCosts_ShareDiscountAndShippingByLineValue()
    {
        // Lines 100 × 10 = 1,000 and 50 × 20 = 1,000; discount 200 and shipping 300 split 50/50.
        var costs = WeightedAverageCost.LandedUnitCosts(
            new[] { (100m, 1000m), (50m, 1000m) }, billDiscount: 200m, shippingCost: 300m);

        Assert.Equal(new[] { 10.5m, 21m }, costs);
    }

    [Fact]
    public void LandedUnitCosts_WithoutDiscountOrShipping_EqualsLineUnitCost()
    {
        var costs = WeightedAverageCost.LandedUnitCosts(new[] { (3m, 30m), (7m, 7m) }, 0m, 0m);
        Assert.Equal(new[] { 10m, 1m }, costs);
    }

    [Fact]
    public void LandedUnitCosts_AllFreeLines_ShareShippingByQuantity()
    {
        var costs = WeightedAverageCost.LandedUnitCosts(new[] { (1m, 0m), (3m, 0m) }, 0m, 40m);
        Assert.Equal(new[] { 10m, 10m }, costs);
    }

    [Fact]
    public void LandedUnitCosts_RejectsDiscountAboveSubtotal()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WeightedAverageCost.LandedUnitCosts(new[] { (1m, 10m) }, 11m, 0m));
    }
}
