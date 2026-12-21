using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Pricing;
using WarframeCompanion.Core.Services;
using WarframeCompanion.Core.Tests.Fakes;

namespace WarframeCompanion.Core.Tests.Services;

public sealed class RelicPriceLookupServiceTests : IDisposable
{
    private static readonly MarketItem WispChassis = new(
        "wisp_prime_chassis_blueprint",
        "Wisp Prime Chassis Blueprint",
        ["prime", "blueprint"]);

    private static readonly MarketItem AshSystems = new(
        "ash_prime_systems_blueprint",
        "Ash Prime Systems Blueprint",
        ["prime", "blueprint"]);

    private static readonly MarketItem VoltNeuroptics = new(
        "volt_prime_neuroptics_blueprint",
        "Volt Prime Neuroptics Blueprint",
        ["prime", "blueprint"]);

    private readonly FakeTimeProvider _timeProvider;
    private readonly FakeMarketPriceProvider _provider;
    private readonly InMemoryPriceCache _cache;
    private readonly RelicPriceLookupService _service;

    public RelicPriceLookupServiceTests()
    {
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        _provider = new FakeMarketPriceProvider
        {
            CatalogResponder = _ => Task.FromResult(
                new MarketCatalogResult(true, [WispChassis, AshSystems, VoltNeuroptics]))
        };
        _cache = new InMemoryPriceCache(TimeSpan.FromSeconds(90), _timeProvider);
        _service = new RelicPriceLookupService(_provider, _cache, _timeProvider);
    }

    [Fact]
    public async Task LookupSlotsAsync_WithEmptySlots_ReturnsEmptyWithoutCallingProvider()
    {
        var results = await _service.LookupSlotsAsync([]);

        Assert.Empty(results);
        Assert.Equal(0, _provider.CatalogCallCount);
        Assert.Equal(0, _provider.PriceCallCount);
    }

    [Fact]
    public async Task LookupSlotsAsync_FormatsAllSlotStatesAndSkipsProviderForFormaAndUnmatched()
    {
        _provider.PriceResponder = (itemKey, _, _) => itemKey switch
        {
            "wisp_prime_chassis_blueprint" => Task.FromResult(
                new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 5)),
            "ash_prime_systems_blueprint" => Task.FromResult(
                new MarketPriceQuote(itemKey, PriceQuoteStatus.NoInGameSellers, null, 0)),
            _ => Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.NotFound, null, 0))
        };

        var results = await _service.LookupSlotsAsync([
            "WISP PRIME\nCHASSIS BLUEPRINT",
            "2x FORMA BLUEPRINT",
            "SELECT A REWARD",
            "ASH PRIME SYSTEMS BLUEPRINT"
        ]);

        Assert.Equal(4, results.Count);
        Assert.Equal(0, results[0].SlotIndex);
        Assert.Equal(SlotDisplayStatus.Priced, results[0].Status);
        Assert.Equal("45p", results[0].DisplayLabel);
        Assert.Equal(45, results[0].MedianPlatinum);
        Assert.Equal(1, results[1].SlotIndex);
        Assert.Equal(SlotDisplayStatus.Untradeable, results[1].Status);
        Assert.Equal("Forma", results[1].DisplayLabel);
        Assert.Equal(2, results[2].SlotIndex);
        Assert.Equal(SlotDisplayStatus.Unmatched, results[2].Status);
        Assert.Equal("?", results[2].DisplayLabel);
        Assert.Equal(3, results[3].SlotIndex);
        Assert.Equal(SlotDisplayStatus.NoSellers, results[3].Status);
        Assert.Equal("N/A", results[3].DisplayLabel);
        Assert.Equal(2, _provider.PriceCallCount);
    }

    [Fact]
    public async Task LookupSlotsAsync_DeduplicatesIdenticalItemsWithinSingleCapture()
    {
        _provider.PriceResponder = (itemKey, _, _) =>
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 5));

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "WISP PRIME CHASSIS",
            "Wisp Prime Chassis Blueprint"
        ]);

        Assert.Equal(1, _provider.PriceCallCount);
        Assert.All(results, slot =>
        {
            Assert.Equal(SlotDisplayStatus.Priced, slot.Status);
            Assert.Equal("45p", slot.DisplayLabel);
        });
    }

    [Fact]
    public async Task LookupSlotsAsync_LooksUpDistinctUncachedItemsConcurrently()
    {
        var enteredCount = 0;
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _provider.PriceResponder = async (itemKey, _, ct) =>
        {
            if (Interlocked.Increment(ref enteredCount) == 2)
            {
                bothEntered.TrySetResult();
            }

            await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
            return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 30, 5);
        };

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Ash Prime Systems Blueprint"
        ]);

        Assert.Equal(2, _provider.PriceCallCount);
        Assert.All(results, slot => Assert.Equal("30p", slot.DisplayLabel));
    }

    [Fact]
    public async Task LookupSlotsAsync_WhenOneItemErrors_StillReturnsPricesForOtherSlots()
    {
        _provider.PriceResponder = (itemKey, _, _) => itemKey switch
        {
            "wisp_prime_chassis_blueprint" => Task.FromResult(
                new MarketPriceQuote(itemKey, PriceQuoteStatus.Error, null, 0, "Timeout")),
            _ => Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 22, 4))
        };

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Volt Prime Neuroptics Blueprint"
        ]);

        Assert.Equal(SlotDisplayStatus.Error, results[0].Status);
        Assert.Equal("Err", results[0].DisplayLabel);
        Assert.Equal("Timeout", results[0].ErrorMessage);
        Assert.Equal(SlotDisplayStatus.Priced, results[1].Status);
        Assert.Equal("22p", results[1].DisplayLabel);
    }

    [Fact]
    public async Task LookupSlotsAsync_CachesAvailablePricesForNinetySecondsAndRetriesNonAvailableImmediately()
    {
        var wispCalls = 0;
        var ashCalls = 0;
        _provider.PriceResponder = (itemKey, _, _) =>
        {
            if (itemKey == "wisp_prime_chassis_blueprint")
            {
                wispCalls++;
                return Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 5));
            }

            ashCalls++;
            return ashCalls == 1
                ? Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Error, null, 0, "HTTP 500"))
                : Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 80, 3));
        };

        var first = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Ash Prime Systems Blueprint"
        ]);
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        var second = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Ash Prime Systems Blueprint"
        ]);
        _timeProvider.Advance(TimeSpan.FromSeconds(61));
        var third = await _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"]);

        Assert.Equal("45p", first[0].DisplayLabel);
        Assert.Equal("Err", first[1].DisplayLabel);
        Assert.Equal("45p", second[0].DisplayLabel);
        Assert.Equal("80p", second[1].DisplayLabel);
        Assert.Equal("45p", third[0].DisplayLabel);
        Assert.Equal(2, wispCalls);
        Assert.Equal(2, ashCalls);
        Assert.Equal(1, _provider.CatalogCallCount);
    }

    [Fact]
    public async Task LookupSlotsAsync_WhenCatalogLoadFails_ReturnsErrForAllSlotsAndRetriesNextLookup()
    {
        var attempt = 0;
        _provider.CatalogResponder = _ =>
        {
            attempt++;
            return attempt == 1
                ? Task.FromResult(new MarketCatalogResult(false, [], false, "Offline"))
                : Task.FromResult(new MarketCatalogResult(true, [WispChassis]));
        };
        _provider.PriceResponder = (itemKey, _, _) =>
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 50, 5));

        var failed = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Forma Blueprint"
        ]);
        var recovered = await _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"]);

        Assert.All(failed, slot =>
        {
            Assert.Equal(SlotDisplayStatus.Error, slot.Status);
            Assert.Equal("Err", slot.DisplayLabel);
            Assert.Equal("Offline", slot.ErrorMessage);
        });
        Assert.Equal(SlotDisplayStatus.Priced, recovered[0].Status);
        Assert.Equal("50p", recovered[0].DisplayLabel);
        Assert.Equal(2, _provider.CatalogCallCount);
    }

    [Fact]
    public async Task ClearAllCachesAsync_ClearsMemoryCacheMatcherAndProviderDiskCache()
    {
        _provider.PriceResponder = (itemKey, _, _) =>
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 5));

        await _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"]);
        await _service.ClearAllCachesAsync();
        await _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"]);

        Assert.Equal(1, _provider.ClearCacheCallCount);
        Assert.Equal(2, _provider.CatalogCallCount);
        Assert.Equal(2, _provider.PriceCallCount);
    }

    [Fact]
    public async Task LookupSlotsAsync_WhenCallerCancels_PropagatesOperationCanceledException()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"], cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task LookupBestRowAsync_SelectsRowWithMostMatchedRewardsWithoutExtraApiCalls()
    {
        var sevagoth = new MarketItem("sevagoth_prime_systems_blueprint", "Sevagoth Prime Systems Blueprint", ["prime"]);
        var braton = new MarketItem("braton_prime_stock", "Braton Prime Stock", ["prime"]);
        var rubico = new MarketItem("rubico_prime_stock", "Rubico Prime Stock", ["prime"]);
        var alternox = new MarketItem("alternox_prime_barrel", "Alternox Prime Barrel", ["prime"]);

        _provider.CatalogResponder = _ => Task.FromResult(
            new MarketCatalogResult(true, [sevagoth, braton, rubico, alternox]));
        _provider.PriceResponder = (itemKey, _, _) =>
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 15, 5));

        IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> rows =
        [
            [new DetectedRewardSlot(0, "No rewards detected", new ScreenRect(744, 85, 144, 11))],
            [
                new DetectedRewardSlot(0, "Sevagoth Prime Systems Blueprint", new ScreenRect(231, 359, 241, 51)),
                new DetectedRewardSlot(1, "Braton Prime Stock", new ScreenRect(554, 384, 199, 22)),
                new DetectedRewardSlot(2, "Rubico Prime Stock", new ScreenRect(843, 384, 200, 22)),
                new DetectedRewardSlot(3, "Alternox Prime Barrel", new ScreenRect(1124, 384, 220, 22))
            ],
            [new DetectedRewardSlot(0, "RUBICO PRIME STOCK", new ScreenRect(711, 445, 234, 22))]
        ];

        var result = await _service.LookupBestRowAsync(rows);

        Assert.NotNull(result);
        Assert.Equal(4, result.WinningSlots.Count);
        Assert.Equal(4, result.Results.Count);
        Assert.All(result.Results, slot => Assert.Equal("15p", slot.DisplayLabel));
        Assert.Equal(4, _provider.PriceCallCount);
    }

    [Fact]
    public async Task LookupBestRowAsync_WhenNoRowMatchesAnyReward_ReturnsNullWithoutPriceCalls()
    {
        IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> rows =
        [
            [new DetectedRewardSlot(0, "No rewards detected", new ScreenRect(744, 85, 144, 11))],
            [new DetectedRewardSlot(0, "Tradeable", new ScreenRect(753, 510, 120, 22))]
        ];

        var result = await _service.LookupBestRowAsync(rows);

        Assert.Null(result);
        Assert.Equal(0, _provider.PriceCallCount);
    }

    public void Dispose()
    {
        _service.Dispose();
    }
}
