namespace WarframeCompanion.Core.Models;

public sealed record MarketItem(string ItemKey, string DisplayName, IReadOnlyList<string> Tags);
