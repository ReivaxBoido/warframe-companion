using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Pricing;

public static class PriceCalculator
{
    public static (int? LowestPlatinum, int? LowerQuartilePlatinum, int SampleCount) CalculateInGameSellPrices(
        IEnumerable<MarketOrder> orders)
    {
        var prices = orders
            .Where(IsEligibleSellOrder)
            .Select(order => order.Platinum)
            .OrderBy(platinum => platinum)
            .ToArray();

        if (prices.Length == 0)
        {
            return (null, null, 0);
        }

        var lowest = prices[0];
        var lowerHalfCount = Math.Max(1, prices.Length / 2);
        var lowerQuartile = CalculateMedian(prices.AsSpan(0, lowerHalfCount));

        return (lowest, lowerQuartile, prices.Length);
    }

    private static int CalculateMedian(ReadOnlySpan<int> sortedPrices)
    {
        var middleIndex = sortedPrices.Length / 2;
        if (sortedPrices.Length % 2 == 1)
        {
            return sortedPrices[middleIndex];
        }

        return (int)Math.Round(
            (sortedPrices[middleIndex - 1] + sortedPrices[middleIndex]) / 2.0,
            MidpointRounding.AwayFromZero);
    }

    private static bool IsEligibleSellOrder(MarketOrder order) =>
        order.Visible &&
        order.Type == OrderType.Sell &&
        order.SellerStatus == SellerStatus.InGame;
}
