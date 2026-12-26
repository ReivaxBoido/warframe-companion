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

    public Task<IReadOnlyList<RelicSlotResult>> LookupSlotsAsync(
        IReadOnlyList<string?> slotTexts,
        string platform = AppConfig.DefaultPlatform,
        CancellationToken cancellationToken = default,
        bool crossplay = AppConfig.DefaultCrossplay) =>
        LookupSlotsAsync(slotTexts, platform, onSlotResolved: null, cancellationToken, crossplay);

    public async Task<IReadOnlyList<RelicSlotResult>> LookupSlotsAsync(
        IReadOnlyList<string?> slotTexts,
        string platform,
        Action<RelicSlotResult>? onSlotResolved,
        CancellationToken cancellationToken = default,
        bool crossplay = AppConfig.DefaultCrossplay)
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
            var errors = BuildCatalogErrorResults(slotTexts, catalogError ?? "Failed to load item catalog.");
            EmitAll(errors, onSlotResolved);
            return errors;
        }

        var results = new RelicSlotResult[slotTexts.Count];
        var pendingByKey = new Dictionary<string, (MarketItem Item, List<int> SlotIndices)>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < slotTexts.Count; index++)
        {
            var rawText = slotTexts[index] ?? string.Empty;
            var match = matcher.Match(rawText);

            if (match.Status == MatchStatus.Untradeable)
            {
                results[index] = new RelicSlotResult(index, rawText, SlotDisplayStatus.Untradeable, "Forma");
                onSlotResolved?.Invoke(results[index]);
                continue;
            }

            if (match.Status != MatchStatus.Matched || match.MatchedItem is null)
            {
                results[index] = new RelicSlotResult(index, rawText, SlotDisplayStatus.Unmatched, "?");
                onSlotResolved?.Invoke(results[index]);
                continue;
            }

            var item = match.MatchedItem;
            if (_priceCache.TryGet(item.ItemKey, normalizedPlatform, crossplay, out var cached) && cached is not null)
            {
                results[index] = MapMatchedSlot(index, rawText, item, cached);
                onSlotResolved?.Invoke(results[index]);
                continue;
            }

            if (!pendingByKey.TryGetValue(item.ItemKey, out var group))
            {
                group = (item, []);
                pendingByKey[item.ItemKey] = group;
            }

            group.SlotIndices.Add(index);
        }

        if (pendingByKey.Count > 0)
        {
            var fetchTasks = pendingByKey.Values
                .Select(group => FetchAndEmitGroupAsync(
                    group.Item,
                    group.SlotIndices,
                    slotTexts,
                    normalizedPlatform,
                    crossplay,
                    results,
                    onSlotResolved,
                    cancellationToken))
                .ToArray();

            await Task.WhenAll(fetchTasks).ConfigureAwait(false);
        }

        return results;
    }

    public async Task<ItemMatchResult> MatchTextAsync(
        string? rawOcrText,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (matcher, _) = await EnsureMatcherAsync(cancellationToken).ConfigureAwait(false);
        if (matcher is null)
        {
            return new ItemMatchResult(MatchStatus.Unmatched, null, 0.0, string.Empty);
        }

        return matcher.Match(rawOcrText);
    }

    public async Task<ScreenSlotPlan?> PlanScreenLookupAsync(
        IReadOnlyList<OcrWordBox> fullViewportWords,
        int viewportWidth,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var candidateRows = RewardRowLocator.LocateCandidateRows(
            fullViewportWords,
            viewportWidth,
            InventoryGridDetector.MaxSlotsPerRow);

        if (candidateRows.Count == 0)
        {
            return null;
        }

        var (matcher, _) = await EnsureMatcherAsync(cancellationToken).ConfigureAwait(false);
        if (matcher is null)
        {
            return null;
        }

        var matchingRows = candidateRows
            .Select(row => EvaluateRow(row, matcher))
            .Where(evaluation => evaluation.RecognizedCount > 0)
            .ToArray();

        if (matchingRows.Length == 0)
        {
            return null;
        }

        var isInventoryGrid =
            matchingRows.Length >= 2 ||
            matchingRows.Any(evaluation => evaluation.RecognizedCount > RewardSlotClusterer.DefaultMaxSlots) ||
            InventoryGridDetector.HasInventoryHeader(fullViewportWords);

        if (isInventoryGrid)
        {
            var flattened = FlattenRows(matchingRows);
            return new ScreenSlotPlan(ScreenLayoutMode.InventoryGrid, flattened);
        }

        var winningEvaluation = SelectBestEvaluation(matchingRows);
        var relicSlots = CapToRelicRowSlots(winningEvaluation, RewardSlotClusterer.DefaultMaxSlots);
        return new ScreenSlotPlan(ScreenLayoutMode.RelicReward, relicSlots);
    }

    public async Task<CandidateRowLookupResult?> LookupBestRowAsync(
        IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> candidateRows,
        string platform = AppConfig.DefaultPlatform,
        CancellationToken cancellationToken = default,
        bool crossplay = AppConfig.DefaultCrossplay)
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

        var matchingRows = nonEmptyRows
            .Select(row => EvaluateRow(row, matcher))
            .Where(evaluation => evaluation.RecognizedCount > 0)
            .ToArray();

        if (matchingRows.Length == 0)
        {
            return null;
        }

        var winningRow = SelectBestEvaluation(matchingRows).Row;
        var texts = winningRow.Select(slot => (string?)slot.RawOcrText).ToArray();
        var results = await LookupSlotsAsync(texts, platform, cancellationToken, crossplay).ConfigureAwait(false);
        return new CandidateRowLookupResult(winningRow, results);
    }

    private static RowEvaluation EvaluateRow(IReadOnlyList<DetectedRewardSlot> row, ItemCatalogMatcher matcher)
    {
        var recognizedCount = 0;
        var confidenceSum = 0.0;
        var isRecognizedFlags = new bool[row.Count];

        for (var index = 0; index < row.Count; index++)
        {
            var match = matcher.Match(row[index].RawOcrText);
            if (match.Status is MatchStatus.Matched or MatchStatus.Untradeable)
            {
                recognizedCount++;
                confidenceSum += match.Confidence;
                isRecognizedFlags[index] = true;
            }
        }

        var averageConfidence = recognizedCount == 0 ? -1.0 : confidenceSum / recognizedCount;
        return new RowEvaluation(row, recognizedCount, averageConfidence, isRecognizedFlags);
    }

    private static RowEvaluation SelectBestEvaluation(IReadOnlyList<RowEvaluation> evaluations)
    {
        var best = evaluations[0];
        for (var index = 1; index < evaluations.Count; index++)
        {
            var candidate = evaluations[index];
            if (candidate.RecognizedCount > best.RecognizedCount ||
                (candidate.RecognizedCount == best.RecognizedCount &&
                 candidate.AverageConfidence > best.AverageConfidence))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static IReadOnlyList<DetectedRewardSlot> FlattenRows(IReadOnlyList<RowEvaluation> rows)
    {
        var flattened = new List<DetectedRewardSlot>();
        foreach (var evaluation in rows)
        {
            foreach (var slot in evaluation.Row)
            {
                flattened.Add(new DetectedRewardSlot(flattened.Count, slot.RawOcrText, slot.RelativeBounds));
            }
        }

        return flattened;
    }

    private static IReadOnlyList<DetectedRewardSlot> CapToRelicRowSlots(RowEvaluation evaluation, int maxSlots)
    {
        IEnumerable<int> selectedIndices = Enumerable.Range(0, evaluation.Row.Count);
        if (evaluation.Row.Count > maxSlots)
        {
            selectedIndices = selectedIndices
                .OrderByDescending(index => evaluation.IsRecognized[index])
                .ThenByDescending(index => evaluation.Row[index].RawOcrText.Trim().Length)
                .ThenBy(index => evaluation.Row[index].RelativeBounds.X)
                .Take(maxSlots)
                .OrderBy(index => evaluation.Row[index].RelativeBounds.X);
        }

        return selectedIndices
            .Select((originalIndex, slotIndex) =>
            {
                var slot = evaluation.Row[originalIndex];
                return new DetectedRewardSlot(slotIndex, slot.RawOcrText, slot.RelativeBounds);
            })
            .ToArray();
    }

    private sealed record RowEvaluation(
        IReadOnlyList<DetectedRewardSlot> Row,
        int RecognizedCount,
        double AverageConfidence,
        bool[] IsRecognized);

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

    private async Task FetchAndEmitGroupAsync(
        MarketItem item,
        IReadOnlyList<int> slotIndices,
        IReadOnlyList<string?> slotTexts,
        string platform,
        bool crossplay,
        RelicSlotResult[] results,
        Action<RelicSlotResult>? onSlotResolved,
        CancellationToken cancellationToken)
    {
        var quote = await _priceProvider.GetItemPriceAsync(item.ItemKey, platform, crossplay, cancellationToken)
            .ConfigureAwait(false);
        _priceCache.Set(quote.ItemKey, platform, crossplay, quote);

        foreach (var slotIndex in slotIndices)
        {
            var slotResult = MapMatchedSlot(slotIndex, slotTexts[slotIndex] ?? string.Empty, item, quote);
            results[slotIndex] = slotResult;
            onSlotResolved?.Invoke(slotResult);
        }
    }

    private static void EmitAll(IReadOnlyList<RelicSlotResult> results, Action<RelicSlotResult>? onSlotResolved)
    {
        if (onSlotResolved is null)
        {
            return;
        }

        foreach (var result in results)
        {
            onSlotResolved(result);
        }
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

    private static RelicSlotResult MapMatchedSlot(
        int index,
        string rawText,
        MarketItem item,
        MarketPriceQuote quote) =>
        quote.Status switch
        {
            PriceQuoteStatus.Available
                when quote.LowestPlatinum is not null && quote.LowerQuartilePlatinum is not null =>
                new RelicSlotResult(
                    index,
                    rawText,
                    SlotDisplayStatus.Priced,
                    $"{quote.LowestPlatinum.Value}p | {quote.LowerQuartilePlatinum.Value}p",
                    item.DisplayName,
                    quote.LowestPlatinum,
                    quote.LowerQuartilePlatinum),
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

    public void Dispose()
    {
        _catalogGate.Dispose();
    }
}
