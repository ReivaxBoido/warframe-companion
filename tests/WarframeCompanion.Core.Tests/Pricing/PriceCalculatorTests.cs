using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Pricing;

namespace WarframeCompanion.Core.Tests.Pricing;

public sealed class PriceCalculatorTests
{
    [Fact]
    public void CalculateInGameSellPrices_WithSingleInGameSellOrder_ReturnsSameLowestAndLowerQuartile()
    {
        var orders = new[] { InGameSell(42) };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(42, lowest);
        Assert.Equal(42, lowerQuartile);
        Assert.Equal(1, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithTwoOrders_UsesLowerHalfSingleOrderForLowerQuartile()
    {
        var orders = new[] { InGameSell(16), InGameSell(15) };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(15, lowest);
        Assert.Equal(15, lowerQuartile);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithFourOrders_ReturnsAverageOfLowerHalf()
    {
        var orders = new[] { InGameSell(30), InGameSell(10), InGameSell(14), InGameSell(12) };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(10, lowest);
        Assert.Equal(11, lowerQuartile);
        Assert.Equal(4, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithFiveOrders_RoundsLowerHalfHalfwayAwayFromZero()
    {
        var orders = new[]
        {
            InGameSell(150),
            InGameSell(44),
            InGameSell(29),
            InGameSell(45),
            InGameSell(38)
        };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(29, lowest);
        Assert.Equal(34, lowerQuartile);
        Assert.Equal(5, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithSixOrders_ReturnsMiddleOfLowerThree()
    {
        var orders = new[]
        {
            InGameSell(50),
            InGameSell(38),
            InGameSell(30),
            InGameSell(25),
            InGameSell(31),
            InGameSell(29)
        };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(25, lowest);
        Assert.Equal(29, lowerQuartile);
        Assert.Equal(6, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithEightOrdersAndExtremeBait_KeepsLowestAndResistsBaitInLowerQuartile()
    {
        var orders = new[]
        {
            InGameSell(100),
            InGameSell(42),
            InGameSell(1),
            InGameSell(45),
            InGameSell(40),
            InGameSell(50),
            InGameSell(43),
            InGameSell(41)
        };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(1, lowest);
        Assert.Equal(41, lowerQuartile);
        Assert.Equal(8, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_UsesAllEligibleInGameSellOrdersAndExcludesOthers()
    {
        var orders = new[]
        {
            new MarketOrder(5, OrderType.Buy, SellerStatus.InGame, Visible: true),
            new MarketOrder(8, OrderType.Sell, SellerStatus.InGame, Visible: false),
            new MarketOrder(10, OrderType.Sell, SellerStatus.Online, Visible: true),
            new MarketOrder(12, OrderType.Sell, SellerStatus.Offline, Visible: true),
            new MarketOrder(14, OrderType.Sell, SellerStatus.Unknown, Visible: true),
            InGameSell(20),
            InGameSell(22),
            InGameSell(24),
            InGameSell(26),
            InGameSell(28),
            InGameSell(30),
            InGameSell(32),
            InGameSell(34)
        };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Equal(20, lowest);
        Assert.Equal(23, lowerQuartile);
        Assert.Equal(8, count);
    }

    [Fact]
    public void CalculateInGameSellPrices_WithNoEligibleOrders_ReturnsNullsAndZeroCount()
    {
        var orders = new[]
        {
            new MarketOrder(10, OrderType.Buy, SellerStatus.InGame, Visible: true),
            new MarketOrder(15, OrderType.Sell, SellerStatus.Online, Visible: true),
            new MarketOrder(20, OrderType.Sell, SellerStatus.Offline, Visible: true),
            new MarketOrder(25, OrderType.Sell, SellerStatus.InGame, Visible: false)
        };

        var (lowest, lowerQuartile, count) = PriceCalculator.CalculateInGameSellPrices(orders);

        Assert.Null(lowest);
        Assert.Null(lowerQuartile);
        Assert.Equal(0, count);
    }

    private static MarketOrder InGameSell(int platinum) =>
        new(platinum, OrderType.Sell, SellerStatus.InGame, Visible: true);
}
