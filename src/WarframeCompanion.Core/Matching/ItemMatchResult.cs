using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Matching;

public sealed record ItemMatchResult(
    MatchStatus Status,
    MarketItem? MatchedItem,
    double Confidence,
    string NormalizedInput);
