namespace WarframeCompanion.Core.Models;

public sealed record MarketPriceQuote(
    string ItemKey,
    PriceQuoteStatus Status,
    int? LowestPlatinum,
    int? LowerQuartilePlatinum,
    int SampleCount,
    string? ErrorMessage = null);
