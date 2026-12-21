using WarframeCompanion.Core.Matching;
using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Tests.Matching;

public sealed class ItemCatalogMatcherTests
{
    private static readonly MarketItem WispChassis = new(
        "wisp_prime_chassis_blueprint",
        "Wisp Prime Chassis Blueprint",
        ["prime", "warframe", "component", "blueprint"]);

    private static readonly MarketItem WispNeuroptics = new(
        "wisp_prime_neuroptics_blueprint",
        "Wisp Prime Neuroptics Blueprint",
        ["prime", "warframe", "component", "blueprint"]);

    private static readonly MarketItem WispSystems = new(
        "wisp_prime_systems_blueprint",
        "Wisp Prime Systems Blueprint",
        ["prime", "warframe", "component", "blueprint"]);

    private static readonly MarketItem WispSet = new(
        "wisp_prime_set",
        "Wisp Prime Set",
        ["prime", "warframe", "set"]);

    private static readonly MarketItem AshSetUntagged = new(
        "ash_prime_set",
        "Ash Prime Set",
        []);

    private static readonly MarketItem AshSystemsUntagged = new(
        "ash_prime_systems_blueprint",
        "Ash Prime Systems Blueprint",
        []);

    private static readonly MarketItem NeoRelic = new(
        "neo_w1_relic",
        "Neo W1 Relic",
        ["relic"]);

    private static readonly MarketItem SplitChamberMod = new(
        "split_chamber",
        "Split Chamber",
        ["mod", "rare"]);

    private static readonly MarketItem[] DefaultCatalog =
    [
        WispChassis,
        WispNeuroptics,
        WispSystems,
        WispSet,
        AshSetUntagged,
        AshSystemsUntagged,
        NeoRelic,
        SplitChamberMod
    ];

    [Fact]
    public void Match_WithEmptyCatalog_ReturnsUnmatchedForTradeableItem()
    {
        var matcher = new ItemCatalogMatcher([]);

        var result = matcher.Match("Wisp Prime Chassis Blueprint");

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PR")]
    [InlineData("A!")]
    public void Match_WithBlankOrTooShortInput_ReturnsUnmatched(string? input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
        Assert.Equal(0.0, result.Confidence);
    }

    [Theory]
    [InlineData("Forma Blueprint")]
    [InlineData("2x Forma Blueprint")]
    [InlineData("FORMA")]
    [InlineData("3× FORMA\nBLUEPRINT")]
    public void Match_WithFormaReward_ReturnsUntradeable(string input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Untradeable, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData("Wisp Prime Set")]
    [InlineData("Ash Prime Set")]
    [InlineData("Neo W1 Relic")]
    [InlineData("Split Chamber")]
    public void Match_ExcludesPrimeSetsRelicsAndNonPrimeItems(string input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public void Match_WhenItemHasNoTags_StillMatchesPrimePartByName()
    {
        var matcher = new ItemCatalogMatcher([AshSetUntagged, AshSystemsUntagged]);

        var result = matcher.Match("Ash Prime Systems Blueprint");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("ash_prime_systems_blueprint", result.MatchedItem?.ItemKey);
        Assert.Equal(1.0, result.Confidence);
    }

    [Fact]
    public void Match_WithExactMultiLineUppercasePrimePart_ReturnsMatchedWithFullConfidence()
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match("WISP PRIME\nCHASSIS BLUEPRINT");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("wisp_prime_chassis_blueprint", result.MatchedItem?.ItemKey);
        Assert.Equal(1.0, result.Confidence);
    }

    [Fact]
    public void Match_WhenTrailingBlueprintWordIsMissing_MatchesBlueprintCandidate()
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match("WISP PRIME CHASSIS");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("wisp_prime_chassis_blueprint", result.MatchedItem?.ItemKey);
        Assert.Equal(1.0, result.Confidence);
    }

    [Fact]
    public void Match_WithMinorOcrErrors_MatchesIntendedPrimePart()
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match("W1SP PR1rnE\nCHASS1S B|UEPR1NT");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("wisp_prime_chassis_blueprint", result.MatchedItem?.ItemKey);
        Assert.True(result.Confidence >= ItemCatalogMatcher.DefaultMinimumConfidence);
    }

    [Fact]
    public void Match_WithMinorOcrErrorAndMissingBlueprint_MatchesBlueprintCandidate()
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match("Wisp Prme Chasis");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("wisp_prime_chassis_blueprint", result.MatchedItem?.ItemKey);
        Assert.True(result.Confidence >= ItemCatalogMatcher.DefaultMinimumConfidence);
    }

    [Fact]
    public void Match_WithMinorOcrTypoOnForma_ReturnsUntradeable()
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match("F0RMA B1UEPRINT");

        Assert.Equal(MatchStatus.Untradeable, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData("Wisp Pr1me Chassis Bluepr1nt", "wisp_prime_chassis_blueprint")]
    [InlineData("Wisp Pr1me Neuroptcs Bluepr1nt", "wisp_prime_neuroptics_blueprint")]
    [InlineData("Wisp Pr1me Systms Bluepr1nt", "wisp_prime_systems_blueprint")]
    public void Match_DisambiguatesSiblingPrimePartsCorrectly(string ocrText, string expectedItemKey)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(ocrText);

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal(expectedItemKey, result.MatchedItem?.ItemKey);
    }

    [Theory]
    [InlineData("SELECT A REWARD")]
    [InlineData("EXTRACTION READY")]
    [InlineData("WAVE 5 COMPLETE")]
    public void Match_WithUnrelatedHudNoise_ReturnsUnmatched(string input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public void Match_WhenCandidatesTieOnScoreAndLengthDelta_SelectsLowestOrdinalItemKey()
    {
        var itemB = new MarketItem("alpha_b_prime_part", "Alpha Prime Bart", ["prime"]);
        var itemA = new MarketItem("alpha_a_prime_part", "Alpha Prime Cart", ["prime"]);
        var matcher = new ItemCatalogMatcher([itemB, itemA]);

        var result = matcher.Match("Alpha Prime Dart");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("alpha_a_prime_part", result.MatchedItem?.ItemKey);
    }
}
