using System.Collections.Concurrent;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Ports;

namespace WarframeCompanion.Core.Tests.Fakes;

internal sealed class FakeMarketPriceProvider : IMarketPriceProvider
{
    private int _catalogCallCount;
    private int _priceCallCount;
    private int _clearCacheCallCount;

    public Func<CancellationToken, Task<MarketCatalogResult>> CatalogResponder { get; set; } =
        _ => Task.FromResult(new MarketCatalogResult(true, []));

    public Func<string, string, CancellationToken, Task<MarketPriceQuote>> PriceResponder { get; set; } =
        (itemKey, _, _) => Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 15, 20, 5));

    public ConcurrentDictionary<string, int> PriceCallsByKey { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string ItemKey, string Platform, bool Crossplay)> CapturedLookups { get; } = [];

    public int CatalogCallCount => Volatile.Read(ref _catalogCallCount);
    public int PriceCallCount => Volatile.Read(ref _priceCallCount);
    public int ClearCacheCallCount => Volatile.Read(ref _clearCacheCallCount);

    public Task<MarketCatalogResult> GetItemCatalogAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _catalogCallCount);
        return CatalogResponder(cancellationToken);
    }

    public Task<MarketPriceQuote> GetItemPriceAsync(
        string itemKey,
        string platform = "pc",
        bool crossplay = true,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _priceCallCount);
        PriceCallsByKey.AddOrUpdate(itemKey, 1, (_, existing) => existing + 1);
        lock (CapturedLookups)
        {
            CapturedLookups.Add((itemKey, platform, crossplay));
        }

        return PriceResponder(itemKey, platform, cancellationToken);
    }

    public Task ClearCatalogCacheAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _clearCacheCallCount);
        return Task.CompletedTask;
    }
}
