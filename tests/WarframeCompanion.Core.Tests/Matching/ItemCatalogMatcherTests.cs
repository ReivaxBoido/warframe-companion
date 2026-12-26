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

    [Theory]
    [InlineData("Rhino Prime")]
    [InlineData("Panthera Prime")]
    [InlineData("Saryn Prime")]
    [InlineData("Wisp Prime")]
    public void Match_WithBarePrimeNameMissingPartType_ReturnsUnmatched(string input)
    {
        var catalog = new MarketItem[]
        {
            new("rhino_prime_blueprint", "Rhino Prime Blueprint", ["prime", "blueprint"]),
            new("panthera_prime_blueprint", "Panthera Prime Blueprint", ["prime", "blueprint"]),
            new("saryn_prime_blueprint", "Saryn Prime Blueprint", ["prime", "blueprint"]),
            new("wisp_prime_blueprint", "Wisp Prime Blueprint", ["prime", "blueprint"]),
            WispChassis
        };
        var matcher = new ItemCatalogMatcher(catalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public void Match_WithSellPriceHeaderText_DoesNotFalselyMatchShortPrimeBlueprint()
    {
        var catalog = new MarketItem[]
        {
            new("knell_prime_blueprint", "Knell Prime Blueprint", ["prime", "blueprint"]),
            new("velox_prime_blueprint", "Velox Prime Blueprint", ["prime", "blueprint"]),
            new("volt_prime_blueprint", "Volt Prime Blueprint", ["prime", "blueprint"])
        };
        var matcher = new ItemCatalogMatcher(catalog);

        var result = matcher.Match("SELL PRICE");

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public void Match_WithGarbledWarframePrefixOnChassisBlueprint_ReturnsUnmatchedInsteadOfWrongWarframe()
    {
        var catalog = new MarketItem[]
        {
            new("gara_prime_chassis_blueprint", "Gara Prime Chassis Blueprint", ["prime", "blueprint"]),
            new("ivara_prime_chassis_blueprint", "Ivara Prime Chassis Blueprint", ["prime", "blueprint"]),
            new("saryn_prime_chassis_blueprint", "Saryn Prime Chassis Blueprint", ["prime", "blueprint"])
        };
        var matcher = new ItemCatalogMatcher(catalog);

        var result = matcher.Match("SarßÅrÄme Chassis Blueprint");

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData("Chassis Blueprint")]
    [InlineData("o Plueprint")]
    public void Match_WithOnlyPartSuffixAndNoItemName_ReturnsUnmatched(string input)
    {
        var catalog = new MarketItem[]
        {
            new("saryn_prime_chassis_blueprint", "Saryn Prime Chassis Blueprint", ["prime", "blueprint"]),
            new("khora_prime_blueprint", "Khora Prime Blueprint", ["prime", "blueprint"])
        };
        var matcher = new ItemCatalogMatcher(catalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData("Khora Prine Blueprint", "khora_prime_blueprint")]
    [InlineData("Voit Prime Neuroptics Blueprint", "volt_prime_neuroptics_blueprint")]
    [InlineData("Saryn Pr me Chassis Blueprint", "saryn_prime_chassis_blueprint")]
    public void Match_WithSlightlyNoisyValidWarframePrefix_StillMatchesCorrectPrimePart(
        string input,
        string expectedItemKey)
    {
        var catalog = new MarketItem[]
        {
            new("khora_prime_blueprint", "Khora Prime Blueprint", ["prime", "blueprint"]),
            new("volt_prime_neuroptics_blueprint", "Volt Prime Neuroptics Blueprint", ["prime", "blueprint"]),
            new("saryn_prime_chassis_blueprint", "Saryn Prime Chassis Blueprint", ["prime", "blueprint"]),
            new("gara_prime_chassis_blueprint", "Gara Prime Chassis Blueprint", ["prime", "blueprint"])
        };
        var matcher = new ItemCatalogMatcher(catalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal(expectedItemKey, result.MatchedItem?.ItemKey);
    }

    [Theory]
    [InlineData("Voruna Blueprint")]
    [InlineData("Khora Blueprint")]
    [InlineData("Gara Blueprint")]
    public void Match_WithNonFormaNamePlusBlueprint_DoesNotFalselyReturnUntradeableForma(string input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.NotEqual(MatchStatus.Untradeable, result.Status);
        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Theory]
    [InlineData("Forna Blueprint")]
    [InlineData("F0RMA")]
    public void Match_WithTypoInFormaBlueprint_StillReturnsUntradeable(string input)
    {
        var matcher = new ItemCatalogMatcher(DefaultCatalog);

        var result = matcher.Match(input);

        Assert.Equal(MatchStatus.Untradeable, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public void Match_WithMergedPrimeAndComponentWord_MatchesVorunaPrimeNeuropticsBlueprint()
    {
        var vorunaNeuroptics = new MarketItem(
            "voruna_prime_neuroptics_blueprint",
            "Voruna Prime Neuroptics Blueprint",
            ["prime", "blueprint"]);
        var matcher = new ItemCatalogMatcher([vorunaNeuroptics, WispNeuroptics]);

        var result = matcher.Match("Voruna Primetéuroptics Blueprint");

        Assert.Equal(MatchStatus.Matched, result.Status);
        Assert.Equal("voruna_prime_neuroptics_blueprint", result.MatchedItem?.ItemKey);
    }
}
