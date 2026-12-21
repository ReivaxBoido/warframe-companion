using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Pricing;

namespace WarframeCompanion.Core.Tests.Pricing;

public sealed class PriceCalculatorTests
{
    [Fact]
    public void CalculateMedianPlatinum_WithSingleInGameSellOrder_ReturnsThatPrice()
    {
        var orders = new[] { InGameSell(42) };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(42, median);
        Assert.Equal(1, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithThreeInGameSellOrders_ReturnsMiddlePrice()
    {
        var orders = new[] { InGameSell(50), InGameSell(15), InGameSell(30) };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(30, median);
        Assert.Equal(3, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithFiveInGameSellOrders_ReturnsMiddlePrice()
    {
        var orders = new[]
        {
            InGameSell(25),
            InGameSell(10),
            InGameSell(18),
            InGameSell(20),
            InGameSell(15)
        };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(18, median);
        Assert.Equal(5, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithTwoOrders_RoundsHalfwayAwayFromZero()
    {
        var orders = new[] { InGameSell(15), InGameSell(16) };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(16, median);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithFourOrders_ReturnsExactAverageOfMiddleTwo()
    {
        var orders = new[] { InGameSell(10), InGameSell(12), InGameSell(14), InGameSell(30) };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(13, median);
        Assert.Equal(4, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithMoreThanFiveOrders_UsesOnlyLowestFive()
    {
        var orders = new[]
        {
            InGameSell(500),
            InGameSell(100),
            InGameSell(22),
            InGameSell(18),
            InGameSell(19),
            InGameSell(20),
            InGameSell(21)
        };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(20, median);
        Assert.Equal(5, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithOneExtremeBaitOrderAndFourNormalOrders_ResistsOutlier()
    {
        var orders = new[]
        {
            InGameSell(1),
            InGameSell(40),
            InGameSell(41),
            InGameSell(42),
            InGameSell(43)
        };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(41, median);
        Assert.Equal(5, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_ExcludesBuyOrdersHiddenOrdersAndNonInGameSellers()
    {
        var orders = new[]
        {
            new MarketOrder(5, OrderType.Buy, SellerStatus.InGame, Visible: true),
            new MarketOrder(8, OrderType.Sell, SellerStatus.InGame, Visible: false),
            new MarketOrder(10, OrderType.Sell, SellerStatus.Online, Visible: true),
            new MarketOrder(12, OrderType.Sell, SellerStatus.Offline, Visible: true),
            new MarketOrder(14, OrderType.Sell, SellerStatus.Unknown, Visible: true),
            InGameSell(25),
            InGameSell(30),
            InGameSell(35)
        };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Equal(30, median);
        Assert.Equal(3, count);
    }

    [Fact]
    public void CalculateMedianPlatinum_WithNoEligibleOrders_ReturnsNullAndZeroCount()
    {
        var orders = new[]
        {
            new MarketOrder(10, OrderType.Buy, SellerStatus.InGame, Visible: true),
            new MarketOrder(15, OrderType.Sell, SellerStatus.Online, Visible: true),
            new MarketOrder(20, OrderType.Sell, SellerStatus.Offline, Visible: true),
            new MarketOrder(25, OrderType.Sell, SellerStatus.InGame, Visible: false)
        };

        var (median, count) = PriceCalculator.CalculateMedianPlatinum(orders);

        Assert.Null(median);
        Assert.Equal(0, count);
    }

    private static MarketOrder InGameSell(int platinum) =>
        new(platinum, OrderType.Sell, SellerStatus.InGame, Visible: true);
}
