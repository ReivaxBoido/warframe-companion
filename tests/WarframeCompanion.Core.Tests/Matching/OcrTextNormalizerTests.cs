using WarframeCompanion.Core.Matching;

namespace WarframeCompanion.Core.Tests.Matching;

public sealed class OcrTextNormalizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    public void Normalize_WithNullOrWhitespace_ReturnsEmptyString(string? input)
    {
        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void Normalize_WithMultiLineUppercaseAndExtraWhitespace_ReturnsSingleLineLowercase()
    {
        const string input = "  WISP\t\tPRIME \r\n  CHASSIS\n   BLUEPRINT  ";

        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal("wisp prime chassis blueprint", result);
    }

    [Fact]
    public void Normalize_StripsStrayPunctuationAndStandalonePipeWithoutLeavingStrayI()
    {
        const string input = "Wisp! Prime | [Chassis], Blueprint...";

        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal("wisp prime chassis blueprint", result);
    }

    [Theory]
    [InlineData("2x Forma Blueprint", "forma blueprint")]
    [InlineData("1x Wisp Prime Chassis", "wisp prime chassis")]
    [InlineData("3× Forma Blueprint", "forma blueprint")]
    [InlineData("2 x Ash Prime Systems", "ash prime systems")]
    public void Normalize_StripsLeadingQuantityPrefixes(string input, string expected)
    {
        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Normalize_StripsStandaloneStatusTokensButPreservesSubstrings()
    {
        const string input = "OWNED CRAFTED CROWNED PRIME EQUIPPED BLUEPRINT";

        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal("crowned prime blueprint", result);
    }

    [Fact]
    public void Normalize_AppliesCommonOcrGlyphSubstitutions()
    {
        const string input = "F0RrnA B|UEPR1NT 5Y5TErn vv0Rld";

        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal("forma biueprint system world", result);
    }

    [Fact]
    public void Normalize_ReplacesPipeAdjacentToAlphanumericWithI()
    {
        const string input = "W|SP PR|ME B|UEPRINT CHASS|S";

        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal("wisp prime biueprint chassis", result);
    }

    [Theory]
    [InlineData("NÅgåntaka Prime Receiver", "nagantaka prime receiver")]
    [InlineData("Miragå Prime", "miraga prime")]
    public void Normalize_FoldsUnicodeDiacriticsFromOcrNoise(string input, string expected)
    {
        var result = OcrTextNormalizer.Normalize(input);

        Assert.Equal(expected, result);
    }
}
