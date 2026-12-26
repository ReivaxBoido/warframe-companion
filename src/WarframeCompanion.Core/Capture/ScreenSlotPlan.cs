namespace WarframeCompanion.Core.Capture;

public sealed record ScreenSlotPlan(
    ScreenLayoutMode Mode,
    IReadOnlyList<DetectedRewardSlot> Slots);
