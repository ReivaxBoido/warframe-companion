namespace WarframeCompanion.Core.Capture;

public sealed record DetectedRewardSlot(int SlotIndex, string RawOcrText, ScreenRect RelativeBounds);
