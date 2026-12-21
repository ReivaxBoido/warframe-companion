using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Config;
using WarframeCompanion.Core.Matching;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Ports;
using WarframeCompanion.Core.Pricing;

namespace WarframeCompanion.Core.Services;

public sealed class RelicPriceLookupService : IDisposable
{
    private readonly IMarketPriceProvider _priceProvider;
    private readonly InMemoryPriceCache _priceCache;
    private readonly double _minimumMatchConfidence;
    private readonly SemaphoreSlim _catalogGate = new(1, 1);
    private ItemCatalogMatcher? _matcher;

    public RelicPriceLookupService(
        IMarketPriceProvider priceProvider,
        InMemoryPriceCache? priceCache = null,
        TimeProvider? timeProvider = null,
        double minimumMatchConfidence = ItemCatalogMatcher.DefaultMinimumConfidence)
    {
        _priceProvider = priceProvider;
        _priceCache = priceCache ?? new InMemoryPriceCache(timeProvider: timeProvider);
        _minimumMatchConfidence = minimumMatchConfidence;
    }

    public async Task<IReadOnlyList<RelicSlotResult>> LookupSlotsAsync(
        IReadOnlyList<string?> slotTexts,
        string platform = AppConfig.DefaultPlatform,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (slotTexts.Count == 0)
        {
            return [];
        }

        var normalizedPlatform = AppConfig.NormalizePlatform(platform);
        var (matcher, catalogError) = await EnsureMatcherAsync(cancellationToken).ConfigureAwait(false);
        if (matcher is null)
        {
            return BuildCatalogErrorResults(slotTexts, catalogError ?? "Failed to load item catalog.");
        }

        var matches = slotTexts
            .Select(text => matcher.Match(text))
            .ToArray();

        var quotes = await FetchQuotesAsync(matches, normalizedPlatform, cancellationToken)
            .ConfigureAwait(false);

        return MapSlotResults(slotTexts, matches, quotes);
    }

    public async Task<CandidateRowLookupResult?> LookupBestRowAsync(
        IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> candidateRows,
        string platform = AppConfig.DefaultPlatform,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var nonEmptyRows = candidateRows.Where(row => row.Count > 0).ToArray();
        if (nonEmptyRows.Length == 0)
        {
            return null;
        }

        var (matcher, catalogError) = await EnsureMatcherAsync(cancellationToken).ConfigureAwait(false);
        if (matcher is null)
        {
            var fallbackRow = nonEmptyRows[0];
            var errorTexts = fallbackRow.Select(slot => (string?)slot.RawOcrText).ToArray();
            return new CandidateRowLookupResult(
                fallbackRow,
                BuildCatalogErrorResults(errorTexts, catalogError ?? "Failed to load item catalog."));
        }

        var winningRow = SelectBestMatchingRow(nonEmptyRows, matcher);
        if (winningRow is null)
        {
            return null;
        }

        var texts = winningRow.Select(slot => (string?)slot.RawOcrText).ToArray();
        var results = await LookupSlotsAsync(texts, platform, cancellationToken).ConfigureAwait(false);
        return new CandidateRowLookupResult(winningRow, results);
    }

    private static IReadOnlyList<DetectedRewardSlot>? SelectBestMatchingRow(
        IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> rows,
        ItemCatalogMatcher matcher)
    {
        IReadOnlyList<DetectedRewardSlot>? bestRow = null;
        var bestRecognizedCount = 0;
        var bestAverageConfidence = -1.0;

        foreach (var row in rows)
        {
            var recognizedCount = 0;
            var confidenceSum = 0.0;

            foreach (var slot in row)
            {
                var match = matcher.Match(slot.RawOcrText);
                if (match.Status is MatchStatus.Matched or MatchStatus.Untradeable)
                {
                    recognizedCount++;
                    confidenceSum += match.Confidence;
                }
            }

            if (recognizedCount == 0)
            {
                continue;
            }

            var averageConfidence = confidenceSum / recognizedCount;
            if (recognizedCount > bestRecognizedCount ||
                (recognizedCount == bestRecognizedCount && averageConfidence > bestAverageConfidence))
            {
                bestRow = row;
                bestRecognizedCount = recognizedCount;
                bestAverageConfidence = averageConfidence;
            }
        }

        return bestRow;
    }

    public async Task ClearAllCachesAsync(CancellationToken cancellationToken = default)
    {
        _priceCache.Clear();

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _matcher = null;
        }
        finally
        {
            _catalogGate.Release();
        }

        await _priceProvider.ClearCatalogCacheAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<(ItemCatalogMatcher? Matcher, string? ErrorMessage)> EnsureMatcherAsync(
        CancellationToken cancellationToken)
    {
        var current = Volatile.Read(ref _matcher);
        if (current is not null)
        {
            return (current, null);
        }

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_matcher is not null)
            {
                return (_matcher, null);
            }

            var catalogResult = await _priceProvider.GetItemCatalogAsync(cancellationToken).ConfigureAwait(false);
            if (!catalogResult.IsSuccess)
            {
                return (null, catalogResult.ErrorMessage);
            }

            var matcher = new ItemCatalogMatcher(catalogResult.Items, _minimumMatchConfidence);
            Volatile.Write(ref _matcher, matcher);
            return (matcher, null);
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    private async Task<Dictionary<string, MarketPriceQuote>> FetchQuotesAsync(
        IReadOnlyList<ItemMatchResult> matches,
        string platform,
        CancellationToken cancellationToken)
    {
        var quotes = new Dictionary<string, MarketPriceQuote>(StringComparer.OrdinalIgnoreCase);
        var keysToFetch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var match in matches)
        {
            if (match.Status != MatchStatus.Matched || match.MatchedItem is null)
            {
                continue;
            }

            var itemKey = match.MatchedItem.ItemKey;
            if (_priceCache.TryGet(itemKey, platform, out var cached) && cached is not null)
            {
                quotes[itemKey] = cached;
            }
            else
            {
                keysToFetch.Add(itemKey);
            }
        }

        if (keysToFetch.Count == 0)
        {
            return quotes;
        }

        var fetchTasks = keysToFetch
            .Select(itemKey => FetchSingleQuoteAsync(itemKey, platform, cancellationToken))
            .ToArray();

        var fetchedQuotes = await Task.WhenAll(fetchTasks).ConfigureAwait(false);
        foreach (var quote in fetchedQuotes)
        {
            _priceCache.Set(quote.ItemKey, platform, quote);
            quotes[quote.ItemKey] = quote;
        }

        return quotes;
    }

    private async Task<MarketPriceQuote> FetchSingleQuoteAsync(
        string itemKey,
        string platform,
        CancellationToken cancellationToken)
    {
        return await _priceProvider.GetItemPriceAsync(itemKey, platform, cancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<RelicSlotResult> BuildCatalogErrorResults(
        IReadOnlyList<string?> slotTexts,
        string errorMessage)
    {
        var results = new RelicSlotResult[slotTexts.Count];
        for (var index = 0; index < slotTexts.Count; index++)
        {
            results[index] = new RelicSlotResult(
                index,
                slotTexts[index] ?? string.Empty,
                SlotDisplayStatus.Error,
                "Err",
                ErrorMessage: errorMessage);
        }

        return results;
    }

    private static IReadOnlyList<RelicSlotResult> MapSlotResults(
        IReadOnlyList<string?> slotTexts,
        IReadOnlyList<ItemMatchResult> matches,
        IReadOnlyDictionary<string, MarketPriceQuote> quotes)
    {
        var results = new RelicSlotResult[slotTexts.Count];
        for (var index = 0; index < slotTexts.Count; index++)
        {
            var rawText = slotTexts[index] ?? string.Empty;
            var match = matches[index];
            results[index] = match.Status switch
            {
                MatchStatus.Untradeable => new RelicSlotResult(
                    index,
                    rawText,
                    SlotDisplayStatus.Untradeable,
                    "Forma"),
                MatchStatus.Matched when match.MatchedItem is not null =>
                    MapMatchedSlot(index, rawText, match.MatchedItem, quotes),
                _ => new RelicSlotResult(
                    index,
                    rawText,
                    SlotDisplayStatus.Unmatched,
                    "?")
            };
        }

        return results;
    }

    private static RelicSlotResult MapMatchedSlot(
        int index,
        string rawText,
        MarketItem item,
        IReadOnlyDictionary<string, MarketPriceQuote> quotes)
    {
        if (!quotes.TryGetValue(item.ItemKey, out var quote))
        {
            return new RelicSlotResult(
                index,
                rawText,
                SlotDisplayStatus.Error,
                "Err",
                item.DisplayName,
                ErrorMessage: "Price quote unavailable.");
        }

        return quote.Status switch
        {
            PriceQuoteStatus.Available when quote.MedianPlatinum is not null => new RelicSlotResult(
                index,
                rawText,
                SlotDisplayStatus.Priced,
                $"{quote.MedianPlatinum.Value}p",
                item.DisplayName,
                quote.MedianPlatinum),
            PriceQuoteStatus.NoInGameSellers or PriceQuoteStatus.NotFound => new RelicSlotResult(
                index,
                rawText,
                SlotDisplayStatus.NoSellers,
                "N/A",
                item.DisplayName),
            _ => new RelicSlotResult(
                index,
                rawText,
                SlotDisplayStatus.Error,
                "Err",
                item.DisplayName,
                ErrorMessage: quote.ErrorMessage)
        };
    }

    public void Dispose()
    {
        _catalogGate.Dispose();
    }
}
