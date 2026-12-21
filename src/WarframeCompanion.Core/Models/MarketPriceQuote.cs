namespace WarframeCompanion.Core.Models;

public sealed record MarketPriceQuote(
    string ItemKey,
    PriceQuoteStatus Status,
    int? MedianPlatinum,
    int SampleCount,
    string? ErrorMessage = null);
