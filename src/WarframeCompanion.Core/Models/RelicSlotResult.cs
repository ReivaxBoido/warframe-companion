namespace WarframeCompanion.Core.Models;

public sealed record RelicSlotResult(
    int SlotIndex,
    string RawOcrText,
    SlotDisplayStatus Status,
    string DisplayLabel,
    string? MatchedItemName = null,
    int? MedianPlatinum = null,
    string? ErrorMessage = null);
