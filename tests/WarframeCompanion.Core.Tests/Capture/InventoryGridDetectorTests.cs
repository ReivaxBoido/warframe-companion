using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.Core.Tests.Capture;

public sealed class InventoryGridDetectorTests
{
    [Theory]
    [InlineData("PRIME", "PARTS")]
    [InlineData("Prime", "Parts")]
    [InlineData("PRIME:", "PARTS")]
    public void HasInventoryHeader_WithPrimePartsWordsOnSameLine_ReturnsTrue(string firstWord, string secondWord)
    {
        var words = new[]
        {
            new OcrWordBox(firstWord, 40, 12, 82, 22),
            new OcrWordBox(secondWord, 132, 13, 84, 21)
        };

        Assert.True(InventoryGridDetector.HasInventoryHeader(words));
    }

    [Fact]
    public void HasInventoryHeader_WithVoidFissureOrNonHeaderText_ReturnsFalse()
    {
        var words = new[]
        {
            new OcrWordBox("VOID", 200, 10, 60, 24),
            new OcrWordBox("FISSURE/REWARDS", 270, 10, 210, 24),
            new OcrWordBox("SELL", 1090, 54, 52, 22),
            new OcrWordBox("PRICE", 1150, 54, 62, 22),
            new OcrWordBox("Wisp", 300, 380, 50, 20),
            new OcrWordBox("Prime", 358, 380, 56, 20),
            new OcrWordBox("Chassis", 422, 380, 74, 20)
        };

        Assert.False(InventoryGridDetector.HasInventoryHeader(words));
    }

    [Fact]
    public void HasInventoryHeader_WhenPrimeAndPartsAreFarApartVertically_ReturnsFalse()
    {
        var words = new[]
        {
            new OcrWordBox("PRIME", 40, 12, 82, 22),
            new OcrWordBox("PARTS", 132, 120, 84, 21)
        };

        Assert.False(InventoryGridDetector.HasInventoryHeader(words));
    }
}
