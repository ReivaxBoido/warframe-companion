using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.Core.Tests.Capture;

public sealed class RewardRowLocatorTests
{
    [Fact]
    public void LocateCandidateRows_WithEmptyOrInvalidWords_ReturnsEmptyList()
    {
        var words = new[]
        {
            new OcrWordBox(" ", 10, 10, 20, 12),
            new OcrWordBox("Invalid", 10, 10, 0, 12)
        };

        var rows = RewardRowLocator.LocateCandidateRows(words, viewportWidth: 1624);

        Assert.Empty(rows);
    }

    [Fact]
    public void LocateCandidateRows_SeparatesRewardRowFromNoticeAndHoverTooltip()
    {
        var words = new[]
        {
            new OcrWordBox("No", 744, 85, 22, 11),
            new OcrWordBox("rewards", 772, 85, 58, 11),
            new OcrWordBox("detected", 836, 85, 52, 11),
            new OcrWordBox("Sevagoth", 231, 359, 90, 24),
            new OcrWordBox("Prime", 329, 359, 55, 24),
            new OcrWordBox("Systems", 392, 359, 80, 24),
            new OcrWordBox("Blueprint", 318, 386, 94, 24),
            new OcrWordBox("Braton", 554, 384, 65, 22),
            new OcrWordBox("Prime", 626, 384, 58, 22),
            new OcrWordBox("Stock", 691, 384, 62, 22),
            new OcrWordBox("Rubico", 843, 384, 66, 22),
            new OcrWordBox("Prime", 916, 384, 58, 22),
            new OcrWordBox("Stock", 981, 384, 62, 22),
            new OcrWordBox("Alternox", 1124, 384, 82, 22),
            new OcrWordBox("Prime", 1213, 384, 58, 22),
            new OcrWordBox("Barrel", 1278, 384, 66, 22),
            new OcrWordBox("RUBICO", 711, 445, 78, 22),
            new OcrWordBox("PRIME", 797, 445, 68, 22),
            new OcrWordBox("STOCK", 873, 445, 72, 22),
            new OcrWordBox("Tradeable", 753, 510, 120, 22)
        };

        var rows = RewardRowLocator.LocateCandidateRows(words, viewportWidth: 1624);

        var rewardRow = Assert.Single(rows, row => row.Count == 4);
        Assert.Equal("Sevagoth Prime Systems Blueprint", rewardRow[0].RawOcrText);
        Assert.Equal("Braton Prime Stock", rewardRow[1].RawOcrText);
        Assert.Equal("Rubico Prime Stock", rewardRow[2].RawOcrText);
        Assert.Equal("Alternox Prime Barrel", rewardRow[3].RawOcrText);
        Assert.DoesNotContain(rows, row => row.Count == 4 && row.Any(slot => slot.RawOcrText.Contains("Tradeable")));
    }
}
