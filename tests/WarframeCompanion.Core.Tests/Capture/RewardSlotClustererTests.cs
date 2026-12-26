using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.Core.Tests.Capture;

public sealed class RewardSlotClustererTests
{
    [Fact]
    public void ClusterWords_WithEmptyOrInvalidWords_ReturnsEmptyList()
    {
        var words = new[]
        {
            new OcrWordBox("   ", 10, 10, 40, 20),
            new OcrWordBox("Wisp", 10, 10, 0, 20),
            new OcrWordBox("Prime", 50, 10, 40, -5)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1300);

        Assert.Empty(slots);
    }

    [Fact]
    public void ClusterWords_WithSinglePlayerReward_ReturnsOneSlot()
    {
        var words = new[]
        {
            new OcrWordBox("WISP", 540, 30, 50, 20),
            new OcrWordBox("PRIME", 598, 30, 62, 20),
            new OcrWordBox("CHASSIS", 550, 56, 85, 20)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1300);

        var slot = Assert.Single(slots);
        Assert.Equal(0, slot.SlotIndex);
        Assert.Equal("WISP PRIME CHASSIS", slot.RawOcrText);
        Assert.Equal(new ScreenRect(540, 30, 120, 46), slot.RelativeBounds);
    }

    [Fact]
    public void ClusterWords_WithFourPlayerSlots_OrdersLeftToRightAndReconstructsLines()
    {
        var words = new[]
        {
            new OcrWordBox("BLUEPRINT", 960, 58, 90, 20),
            new OcrWordBox("FORMA", 970, 30, 65, 20),
            new OcrWordBox("PRIME", 110, 30, 58, 20),
            new OcrWordBox("WISP", 55, 30, 48, 20),
            new OcrWordBox("CHASSIS", 65, 58, 82, 20),
            new OcrWordBox("ASH", 360, 30, 42, 20),
            new OcrWordBox("SYSTEMS", 360, 58, 88, 20),
            new OcrWordBox("VOLT", 670, 30, 52, 20),
            new OcrWordBox("NEUROPTICS", 660, 58, 110, 20)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1300);

        Assert.Equal(4, slots.Count);
        Assert.Equal("WISP PRIME CHASSIS", slots[0].RawOcrText);
        Assert.Equal("ASH SYSTEMS", slots[1].RawOcrText);
        Assert.Equal("VOLT NEUROPTICS", slots[2].RawOcrText);
        Assert.Equal("FORMA BLUEPRINT", slots[3].RawOcrText);
        Assert.Equal([0, 1, 2, 3], slots.Select(s => s.SlotIndex).ToArray());
    }

    [Fact]
    public void ClusterWords_WhenMoreThanFourClustersExist_KeepsFourLargestOrderedLeftToRight()
    {
        var words = new[]
        {
            new OcrWordBox("A", 10, 30, 10, 20),
            new OcrWordBox("WISP PRIME", 140, 30, 110, 20),
            new OcrWordBox("ASH PRIME", 420, 30, 100, 20),
            new OcrWordBox("VOLT PRIME", 700, 30, 110, 20),
            new OcrWordBox("FORMA BLUEPRINT", 980, 30, 150, 20)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1300, maxSlots: 4);

        Assert.Equal(4, slots.Count);
        Assert.Equal("WISP PRIME", slots[0].RawOcrText);
        Assert.Equal("ASH PRIME", slots[1].RawOcrText);
        Assert.Equal("VOLT PRIME", slots[2].RawOcrText);
        Assert.Equal("FORMA BLUEPRINT", slots[3].RawOcrText);
    }

    [Fact]
    public void ClusterWords_WithinSameLine_SortsOutOfOrderWordsByLeftCoordinate()
    {
        var words = new[]
        {
            new OcrWordBox("CHASSIS", 240, 34, 80, 20),
            new OcrWordBox("PRIME", 160, 30, 62, 20),
            new OcrWordBox("WISP", 100, 32, 50, 20)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1300);

        var slot = Assert.Single(slots);
        Assert.Equal("WISP PRIME CHASSIS", slot.RawOcrText);
    }

    [Fact]
    public void ClusterWords_WithWideAdjacentCardsSeparatedByFortyOnePixels_KeepsThemDistinct()
    {
        var words = new[]
        {
            new OcrWordBox("Wukong", 663, 21, 71, 22),
            new OcrWordBox("Prime", 742, 22, 50, 17),
            new OcrWordBox("Systems", 798, 22, 76, 21),
            new OcrWordBox("Blueprint", 727, 43, 81, 22),
            new OcrWordBox("Mirage", 915, 21, 60, 22),
            new OcrWordBox("Prime", 981, 22, 51, 17),
            new OcrWordBox("Chassis", 1038, 22, 69, 18),
            new OcrWordBox("Blueprint", 972, 43, 79, 22)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1298);

        Assert.Equal(2, slots.Count);
        Assert.Equal("Wukong Prime Systems Blueprint", slots[0].RawOcrText);
        Assert.Equal("Mirage Prime Chassis Blueprint", slots[1].RawOcrText);
    }

    [Fact]
    public void ClusterWords_DiscardsSquadNamesBelowVerticalDividerGap()
    {
        var words = new[]
        {
            new OcrWordBox("Wukong", 663, 21, 71, 22),
            new OcrWordBox("Prime", 742, 22, 50, 17),
            new OcrWordBox("Systems", 798, 22, 76, 21),
            new OcrWordBox("Blueprint", 727, 43, 81, 22),
            new OcrWordBox("Zyphron", 731, 110, 73, 22),
            new OcrWordBox("NeuPhate", 723, 137, 86, 18)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1298);

        var slot = Assert.Single(slots);
        Assert.Equal("Wukong Prime Systems Blueprint", slot.RawOcrText);
        Assert.Equal(new ScreenRect(663, 21, 211, 44), slot.RelativeBounds);
    }

    [Fact]
    public void ClusterWords_SkipsLeadingOwnedCountNoiseAboveInventoryCardLabel()
    {
        var words = new[]
        {
            new OcrWordBox("11", 408, 806, 20, 14),
            new OcrWordBox("Lavos'", 412, 841, 60, 20),
            new OcrWordBox("Prime", 478, 841, 52, 20),
            new OcrWordBox("Systems", 376, 874, 78, 20),
            new OcrWordBox("Blueprint", 460, 874, 82, 20)
        };

        var slots = RewardSlotClusterer.ClusterWords(words, bandWidth: 1751, maxSlots: 12);

        var slot = Assert.Single(slots);
        Assert.Equal("Lavos' Prime Systems Blueprint", slot.RawOcrText);
        Assert.Equal(new ScreenRect(376, 841, 166, 53), slot.RelativeBounds);
    }
}
