using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Pricing;

public static class PriceCalculator
{
    private const int MaxSampleSize = 5;

    public static (int? MedianPlatinum, int SampleCount) CalculateMedianPlatinum(IEnumerable<MarketOrder> orders)
    {
        var lowestPrices = orders
            .Where(IsEligibleSellOrder)
            .Select(order => order.Platinum)
            .OrderBy(platinum => platinum)
            .Take(MaxSampleSize)
            .ToArray();

        if (lowestPrices.Length == 0)
        {
            return (null, 0);
        }

        var middleIndex = lowestPrices.Length / 2;
        var median = lowestPrices.Length % 2 == 1
            ? lowestPrices[middleIndex]
            : (int)Math.Round(
                (lowestPrices[middleIndex - 1] + lowestPrices[middleIndex]) / 2.0,
                MidpointRounding.AwayFromZero);

        return (median, lowestPrices.Length);
    }

    private static bool IsEligibleSellOrder(MarketOrder order) =>
        order.Visible &&
        order.Type == OrderType.Sell &&
        order.SellerStatus == SellerStatus.InGame;
}
