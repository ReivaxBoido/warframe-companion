using WarframeCompanion.Core.Config;
using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Pricing;

public sealed class InMemoryPriceCache
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(90);

    private readonly object _lock = new();
    private readonly Dictionary<CacheKey, CacheEntry> _entries = [];
    private readonly TimeSpan _ttl;
    private readonly TimeProvider _timeProvider;

    public InMemoryPriceCache(TimeSpan? ttl = null, TimeProvider? timeProvider = null)
    {
        _ttl = ttl ?? DefaultTtl;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool TryGet(string itemKey, string platform, out MarketPriceQuote? quote) =>
        TryGet(itemKey, platform, AppConfig.DefaultCrossplay, out quote);

    public bool TryGet(string itemKey, string platform, bool crossplay, out MarketPriceQuote? quote)
    {
        var key = CreateKey(itemKey, platform, crossplay);
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (_timeProvider.GetUtcNow() - entry.StoredAtUtc <= _ttl)
                {
                    quote = entry.Quote;
                    return true;
                }

                _entries.Remove(key);
            }
        }

        quote = null;
        return false;
    }

    public void Set(string itemKey, string platform, MarketPriceQuote quote) =>
        Set(itemKey, platform, AppConfig.DefaultCrossplay, quote);

    public void Set(string itemKey, string platform, bool crossplay, MarketPriceQuote quote)
    {
        if (quote.Status != PriceQuoteStatus.Available ||
            quote.LowestPlatinum is null ||
            quote.LowerQuartilePlatinum is null)
        {
            return;
        }

        var key = CreateKey(itemKey, platform, crossplay);
        lock (_lock)
        {
            _entries[key] = new CacheEntry(quote, _timeProvider.GetUtcNow());
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private static CacheKey CreateKey(string itemKey, string platform, bool crossplay) =>
        new(
            (itemKey ?? string.Empty).Trim().ToLowerInvariant(),
            (platform ?? string.Empty).Trim().ToLowerInvariant(),
            crossplay);

    private readonly record struct CacheKey(string ItemKey, string Platform, bool Crossplay);
    private sealed record CacheEntry(MarketPriceQuote Quote, DateTimeOffset StoredAtUtc);
}
