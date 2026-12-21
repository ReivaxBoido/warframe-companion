using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.Core.Tests.Capture;

public sealed class RelicRewardBandCalculatorTests
{
    [Fact]
    public void CalculateBand_For1080p_ReturnsExpectedCenteredBand()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 1920, 1080));

        Assert.Equal(new ScreenRect(307, 367, 1306, 173), band);
    }

    [Fact]
    public void CalculateBand_For1440p_ScalesProportionally()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 2560, 1440));

        Assert.Equal(new ScreenRect(410, 490, 1741, 230), band);
    }

    [Fact]
    public void CalculateBand_For4K_ScalesProportionally()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 3840, 2160));

        Assert.Equal(new ScreenRect(614, 734, 2611, 346), band);
    }

    [Fact]
    public void CalculateBand_For16By10_LetterboxesVirtual16By9Hud()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 1920, 1200));

        Assert.Equal(new ScreenRect(307, 427, 1306, 173), band);
    }

    [Fact]
    public void CalculateBand_ForUltrawide21By9_PillarboxesVirtual16By9Hud()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 3440, 1440));

        Assert.Equal(new ScreenRect(850, 490, 1741, 230), band);
    }

    [Fact]
    public void CalculateBand_ForSecondaryMonitorWithNegativeAndPositiveOffset_PreservesOrigin()
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(-1920, 100, 1920, 1080));

        Assert.Equal(new ScreenRect(-1613, 467, 1306, 173), band);
    }

    [Fact]
    public void CalculateBand_CoversRewardTitlesAcrossUiScalesAndAspectRatios()
    {
        const int height = 1080;
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(0, 0, 1920, height));
        var highestTitleTop = (int)Math.Floor(height * 0.380);
        var lowestTitleBottom = (int)Math.Ceiling(height * 0.454);

        Assert.True(band.Y <= highestTitleTop);
        Assert.True(band.Y + band.Height >= lowestTitleBottom);
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(1920, 0)]
    [InlineData(-1920, 1080)]
    public void CalculateBand_WithNonPositiveDimensions_ReturnsEmptyRect(int width, int height)
    {
        var band = RelicRewardBandCalculator.CalculateBand(new ScreenRect(10, 20, width, height));

        Assert.Equal(new ScreenRect(10, 20, 0, 0), band);
    }
}
