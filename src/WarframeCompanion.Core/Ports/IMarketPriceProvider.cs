using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Ports;

public interface IMarketPriceProvider
{
    Task<MarketCatalogResult> GetItemCatalogAsync(CancellationToken cancellationToken = default);

    Task<MarketPriceQuote> GetItemPriceAsync(
        string itemKey,
        string platform = "pc",
        CancellationToken cancellationToken = default);

    Task ClearCatalogCacheAsync(CancellationToken cancellationToken = default);
}
