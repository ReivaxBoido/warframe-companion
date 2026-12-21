using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.Core.Models;

public sealed record CandidateRowLookupResult(
    IReadOnlyList<DetectedRewardSlot> WinningSlots,
    IReadOnlyList<RelicSlotResult> Results);
