using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Pricing;
using WarframeCompanion.Core.Tests.Fakes;

namespace WarframeCompanion.Core.Tests.Pricing;

public sealed class InMemoryPriceCacheTests
{
    private readonly FakeTimeProvider _timeProvider;
    private readonly InMemoryPriceCache _cache;

    public InMemoryPriceCacheTests()
    {
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        _cache = new InMemoryPriceCache(TimeSpan.FromSeconds(90), _timeProvider);
    }

    [Fact]
    public void TryGet_WhenEmpty_ReturnsFalse()
    {
        var hit = _cache.TryGet("wisp_prime_chassis_blueprint", "pc", out var quote);

        Assert.False(hit);
        Assert.Null(quote);
    }

    [Fact]
    public void TryGet_WithinTtl_ReturnsCachedAvailableQuote()
    {
        var expected = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 30, 35, 5);
        _cache.Set("wisp_prime_chassis_blueprint", "pc", expected);
        _timeProvider.Advance(TimeSpan.FromSeconds(89));

        var hit = _cache.TryGet("WISP_PRIME_CHASSIS_BLUEPRINT", "PC", out var actual);

        Assert.True(hit);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryGet_AfterTtlExpires_ReturnsFalseAndEvictsEntry()
    {
        var expected = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 30, 35, 5);
        _cache.Set("wisp_prime_chassis_blueprint", "pc", expected);
        _timeProvider.Advance(TimeSpan.FromSeconds(91));

        var hit = _cache.TryGet("wisp_prime_chassis_blueprint", "pc", out var actual);

        Assert.False(hit);
        Assert.Null(actual);
    }

    [Fact]
    public void TryGet_IsolatesEntriesByPlatform()
    {
        var pcQuote = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 30, 35, 5);
        var psQuote = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 50, 60, 4);
        _cache.Set("wisp_prime_chassis_blueprint", "pc", pcQuote);
        _cache.Set("wisp_prime_chassis_blueprint", "playstation", psQuote);

        var pcHit = _cache.TryGet("wisp_prime_chassis_blueprint", "pc", out var actualPc);
        var psHit = _cache.TryGet("wisp_prime_chassis_blueprint", "playstation", out var actualPs);
        var xboxHit = _cache.TryGet("wisp_prime_chassis_blueprint", "xbox", out var actualXbox);

        Assert.True(pcHit);
        Assert.Equal(30, actualPc?.LowestPlatinum);
        Assert.Equal(35, actualPc?.LowerQuartilePlatinum);
        Assert.True(psHit);
        Assert.Equal(50, actualPs?.LowestPlatinum);
        Assert.Equal(60, actualPs?.LowerQuartilePlatinum);
        Assert.False(xboxHit);
        Assert.Null(actualXbox);
    }

    [Fact]
    public void TryGet_IsolatesEntriesByCrossplay()
    {
        var crossplayQuote = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 30, 34, 6);
        var pcOnlyQuote = new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 38, 41, 4);
        _cache.Set("wisp_prime_chassis_blueprint", "pc", crossplay: true, crossplayQuote);
        _cache.Set("wisp_prime_chassis_blueprint", "pc", crossplay: false, pcOnlyQuote);

        var crossplayHit = _cache.TryGet("wisp_prime_chassis_blueprint", "pc", crossplay: true, out var actualCrossplay);
        var pcOnlyHit = _cache.TryGet("wisp_prime_chassis_blueprint", "pc", crossplay: false, out var actualPcOnly);

        Assert.True(crossplayHit);
        Assert.Equal(30, actualCrossplay?.LowestPlatinum);
        Assert.Equal(34, actualCrossplay?.LowerQuartilePlatinum);
        Assert.True(pcOnlyHit);
        Assert.Equal(38, actualPcOnly?.LowestPlatinum);
        Assert.Equal(41, actualPcOnly?.LowerQuartilePlatinum);
    }

    [Theory]
    [InlineData(PriceQuoteStatus.NoInGameSellers, null, null)]
    [InlineData(PriceQuoteStatus.NotFound, null, null)]
    [InlineData(PriceQuoteStatus.Error, null, null)]
    [InlineData(PriceQuoteStatus.Available, null, 35)]
    [InlineData(PriceQuoteStatus.Available, 30, null)]
    public void Set_IgnoresNonAvailableOrIncompleteQuotes(PriceQuoteStatus status, int? lowest, int? lowerQuartile)
    {
        var quote = new MarketPriceQuote("wisp_prime_chassis_blueprint", status, lowest, lowerQuartile, 0);

        _cache.Set("wisp_prime_chassis_blueprint", "pc", quote);

        Assert.False(_cache.TryGet("wisp_prime_chassis_blueprint", "pc", out _));
    }

    [Fact]
    public void Clear_RemovesAllEntries()
    {
        _cache.Set(
            "wisp_prime_chassis_blueprint",
            "pc",
            new MarketPriceQuote("wisp_prime_chassis_blueprint", PriceQuoteStatus.Available, 30, 35, 5));

        _cache.Clear();

        Assert.False(_cache.TryGet("wisp_prime_chassis_blueprint", "pc", out _));
    }
}
