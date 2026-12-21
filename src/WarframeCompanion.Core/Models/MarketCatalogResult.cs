namespace WarframeCompanion.Core.Models;

public sealed record MarketCatalogResult(
    bool IsSuccess,
    IReadOnlyList<MarketItem> Items,
    bool IsStale = false,
    string? ErrorMessage = null);
