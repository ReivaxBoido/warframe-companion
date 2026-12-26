using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Config;
using WarframeCompanion.Core.Matching;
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
                new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 40, 45, 5)),
            "ash_prime_systems_blueprint" => Task.FromResult(
                new MarketPriceQuote(itemKey, PriceQuoteStatus.NoInGameSellers, null, null, 0)),
            _ => Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.NotFound, null, null, 0))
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
        Assert.Equal("40p | 45p", results[0].DisplayLabel);
        Assert.Equal(40, results[0].LowestPlatinum);
        Assert.Equal(45, results[0].LowerQuartilePlatinum);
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
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 40, 45, 5));

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "WISP PRIME CHASSIS",
            "Wisp Prime Chassis Blueprint"
        ]);

        Assert.Equal(1, _provider.PriceCallCount);
        Assert.All(results, slot =>
        {
            Assert.Equal(SlotDisplayStatus.Priced, slot.Status);
            Assert.Equal("40p | 45p", slot.DisplayLabel);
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
            return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 25, 30, 5);
        };

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Ash Prime Systems Blueprint"
        ]);

        Assert.Equal(2, _provider.PriceCallCount);
        Assert.All(results, slot => Assert.Equal("25p | 30p", slot.DisplayLabel));
    }

    [Fact]
    public async Task LookupSlotsAsync_WhenOneItemErrors_StillReturnsPricesForOtherSlots()
    {
        _provider.PriceResponder = (itemKey, _, _) => itemKey switch
        {
            "wisp_prime_chassis_blueprint" => Task.FromResult(
                new MarketPriceQuote(itemKey, PriceQuoteStatus.Error, null, null, 0, "Timeout")),
            _ => Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 18, 22, 4))
        };

        var results = await _service.LookupSlotsAsync([
            "Wisp Prime Chassis Blueprint",
            "Volt Prime Neuroptics Blueprint"
        ]);

        Assert.Equal(SlotDisplayStatus.Error, results[0].Status);
        Assert.Equal("Err", results[0].DisplayLabel);
        Assert.Equal("Timeout", results[0].ErrorMessage);
        Assert.Equal(SlotDisplayStatus.Priced, results[1].Status);
        Assert.Equal("18p | 22p", results[1].DisplayLabel);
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
                return Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 40, 45, 5));
            }

            ashCalls++;
            return ashCalls == 1
                ? Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Error, null, null, 0, "HTTP 500"))
                : Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 70, 80, 3));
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

        Assert.Equal("40p | 45p", first[0].DisplayLabel);
        Assert.Equal("Err", first[1].DisplayLabel);
        Assert.Equal("40p | 45p", second[0].DisplayLabel);
        Assert.Equal("70p | 80p", second[1].DisplayLabel);
        Assert.Equal("40p | 45p", third[0].DisplayLabel);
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
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 50, 5));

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
        Assert.Equal("45p | 50p", recovered[0].DisplayLabel);
        Assert.Equal(2, _provider.CatalogCallCount);
    }

    [Fact]
    public async Task ClearAllCachesAsync_ClearsMemoryCacheMatcherAndProviderDiskCache()
    {
        _provider.PriceResponder = (itemKey, _, _) =>
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 40, 45, 5));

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
            Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 12, 15, 5));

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
        Assert.All(result.Results, slot => Assert.Equal("12p | 15p", slot.DisplayLabel));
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

    [Fact]
    public async Task PlanScreenLookupAsync_WithMultiRowInventoryGrid_ReturnsInventoryGridSkippingHeaderAndClippedBottomRow()
    {
        var items = new MarketItem[]
        {
            new("akjagara_prime_barrel", "Akjagara Prime Barrel", ["prime"]),
            new("baza_prime_stock", "Baza Prime Stock", ["prime"]),
            new("cobra_crane_prime_guard", "Cobra & Crane Prime Guard", ["prime"]),
            new("dethcube_prime_blueprint", "Dethcube Prime Blueprint", ["prime"]),
            new("dual_zoren_prime_blade", "Dual Zoren Prime Blade", ["prime"]),
            new("glaive_prime_blueprint", "Glaive Prime Blueprint", ["prime"]),
            new("kronen_prime_blade", "Kronen Prime Blade", ["prime"]),
            new("pandero_prime_receiver", "Pandero Prime Receiver", ["prime"]),
            new("rhino_prime_blueprint", "Rhino Prime Blueprint", ["prime"]),
            new("saryn_prime_blueprint", "Saryn Prime Blueprint", ["prime"])
        };
        _provider.CatalogResponder = _ => Task.FromResult(new MarketCatalogResult(true, items));

        var words = new List<OcrWordBox>
        {
            new("PRIME", 40, 10, 80, 22),
            new("PARTS", 130, 10, 82, 22),
            new("SELL", 1090, 54, 52, 22),
            new("PRICE", 1150, 54, 62, 22)
        };
        words.AddRange(CreateWordRow(["Akjagara Prime Barrel", "Baza Prime Stock", "Cobra & Crane Prime Guard", "Dethcube Prime Blueprint", "Dual Zoren Prime Blade", "Glaive Prime Blueprint"], 280));
        words.AddRange(CreateWordRow(["Kronen Prime Blade", "Pandero Prime Receiver"], 580));
        words.AddRange(CreateWordRow(["Rhino Prime", "Saryn Prime"], 880));

        var plan = await _service.PlanScreenLookupAsync(words, viewportWidth: 1751);

        Assert.NotNull(plan);
        Assert.Equal(ScreenLayoutMode.InventoryGrid, plan.Mode);
        Assert.Equal(8, plan.Slots.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], plan.Slots.Select(s => s.SlotIndex).ToArray());
        Assert.Equal("Akjagara Prime Barrel", plan.Slots[0].RawOcrText);
        Assert.Equal("Glaive Prime Blueprint", plan.Slots[5].RawOcrText);
        Assert.Equal("Kronen Prime Blade", plan.Slots[6].RawOcrText);
        Assert.Equal("Pandero Prime Receiver", plan.Slots[7].RawOcrText);
    }

    [Fact]
    public async Task PlanScreenLookupAsync_WithSingleRowHavingMoreThanFourPrimeItems_ReturnsInventoryGridWithoutFourSlotCap()
    {
        var items = new MarketItem[]
        {
            new("akjagara_prime_barrel", "Akjagara Prime Barrel", ["prime"]),
            new("baza_prime_stock", "Baza Prime Stock", ["prime"]),
            new("dethcube_prime_blueprint", "Dethcube Prime Blueprint", ["prime"]),
            new("glaive_prime_blueprint", "Glaive Prime Blueprint", ["prime"]),
            new("kronen_prime_blade", "Kronen Prime Blade", ["prime"]),
            new("pandero_prime_receiver", "Pandero Prime Receiver", ["prime"])
        };
        _provider.CatalogResponder = _ => Task.FromResult(new MarketCatalogResult(true, items));

        var words = CreateWordRow(
        [
            "Akjagara Prime Barrel",
            "Baza Prime Stock",
            "Dethcube Prime Blueprint",
            "Glaive Prime Blueprint",
            "Kronen Prime Blade",
            "Pandero Prime Receiver"
        ], 300);

        var plan = await _service.PlanScreenLookupAsync(words, viewportWidth: 1751);

        Assert.NotNull(plan);
        Assert.Equal(ScreenLayoutMode.InventoryGrid, plan.Mode);
        Assert.Equal(6, plan.Slots.Count);
    }

    [Fact]
    public async Task PlanScreenLookupAsync_WithPrimePartsHeaderAndSingleSmallRow_ReturnsInventoryGrid()
    {
        var words = new List<OcrWordBox>
        {
            new("PRIME", 40, 10, 80, 22),
            new("PARTS", 130, 10, 82, 22)
        };
        words.AddRange(CreateWordRow(["Wisp Prime Chassis Blueprint", "Ash Prime Systems Blueprint"], 280));

        var plan = await _service.PlanScreenLookupAsync(words, viewportWidth: 1751);

        Assert.NotNull(plan);
        Assert.Equal(ScreenLayoutMode.InventoryGrid, plan.Mode);
        Assert.Equal(2, plan.Slots.Count);
    }

    [Fact]
    public async Task PlanScreenLookupAsync_WithSingleRowOfUpToFourRewardsAndNoHeader_ReturnsRelicRewardCappedAtFour()
    {
        var words = CreateWordRow(
        [
            "Wisp Prime Chassis Blueprint",
            "Ash Prime Systems Blueprint",
            "Volt Prime Neuroptics Blueprint",
            "Forma Blueprint",
            "NoiseText"
        ], 360);

        var plan = await _service.PlanScreenLookupAsync(words, viewportWidth: 1751);

        Assert.NotNull(plan);
        Assert.Equal(ScreenLayoutMode.RelicReward, plan.Mode);
        Assert.Equal(4, plan.Slots.Count);
        Assert.Equal([0, 1, 2, 3], plan.Slots.Select(s => s.SlotIndex).ToArray());
    }

    [Fact]
    public async Task PlanScreenLookupAsync_WithNoRecognizedItems_ReturnsNull()
    {
        var words = CreateWordRow(["SELL PRICE", "SEARCH"], 60);

        var plan = await _service.PlanScreenLookupAsync(words, viewportWidth: 1751);

        Assert.Null(plan);
    }

    [Fact]
    public async Task MatchTextAsync_LazilyLoadsCatalogAndReturnsExpectedMatchStatuses()
    {
        var matched = await _service.MatchTextAsync("Wisp Prime Chassis Blueprint");
        var untradeable = await _service.MatchTextAsync("Forma Blueprint");
        var unmatched = await _service.MatchTextAsync("Unknown HUD Noise");

        Assert.Equal(MatchStatus.Matched, matched.Status);
        Assert.Equal("wisp_prime_chassis_blueprint", matched.MatchedItem?.ItemKey);
        Assert.Equal(MatchStatus.Untradeable, untradeable.Status);
        Assert.Equal(MatchStatus.Unmatched, unmatched.Status);
        Assert.Equal(1, _provider.CatalogCallCount);
    }

    [Fact]
    public async Task MatchTextAsync_WhenCatalogLoadFails_ReturnsUnmatchedWithoutThrowing()
    {
        _provider.CatalogResponder = _ =>
            Task.FromResult(new MarketCatalogResult(false, [], false, "Offline"));

        var result = await _service.MatchTextAsync("Wisp Prime Chassis Blueprint");

        Assert.Equal(MatchStatus.Unmatched, result.Status);
        Assert.Null(result.MatchedItem);
    }

    [Fact]
    public async Task LookupSlotsAsync_WithProgressCallback_EmitsCachedFormaAndUnmatchedImmediatelyBeforeSlowUncachedCompletes()
    {
        var releaseSlow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _provider.PriceResponder = async (itemKey, _, ct) =>
        {
            if (itemKey == "wisp_prime_chassis_blueprint")
            {
                return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 40, 45, 5);
            }

            slowStarted.TrySetResult();
            await releaseSlow.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
            return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 60, 70, 4);
        };

        await _service.LookupSlotsAsync(["Wisp Prime Chassis Blueprint"]);

        var emitted = new List<RelicSlotResult>();
        var lookupTask = _service.LookupSlotsAsync(
            [
                "Wisp Prime Chassis Blueprint",
                "Forma Blueprint",
                "NOISE TEXT",
                "Ash Prime Systems Blueprint"
            ],
            AppConfig.DefaultPlatform,
            result =>
            {
                lock (emitted)
                {
                    emitted.Add(result);
                }
            });

        await slowStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        int[] immediateIndices;
        lock (emitted)
        {
            immediateIndices = emitted.Select(r => r.SlotIndex).OrderBy(i => i).ToArray();
        }

        Assert.Equal([0, 1, 2], immediateIndices);

        releaseSlow.SetResult();
        var finalResults = await lookupTask;

        Assert.Equal(4, finalResults.Count);
        Assert.Equal("40p | 45p", finalResults[0].DisplayLabel);
        Assert.Equal("Forma", finalResults[1].DisplayLabel);
        Assert.Equal("?", finalResults[2].DisplayLabel);
        Assert.Equal("60p | 70p", finalResults[3].DisplayLabel);
        lock (emitted)
        {
            Assert.Equal(4, emitted.Count);
            Assert.Contains(emitted, r => r.SlotIndex == 3 && r.DisplayLabel == "60p | 70p");
        }
    }

    [Fact]
    public async Task LookupSlotsAsync_WithProgressCallback_EmitsFasterUncachedItemBeforeSlowerAndDeduplicatesDuplicateSlots()
    {
        var releaseSlow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fastEmitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var emittedOrder = new List<int>();

        _provider.PriceResponder = async (itemKey, _, ct) =>
        {
            if (itemKey == "wisp_prime_chassis_blueprint")
            {
                await releaseSlow.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
                return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 45, 50, 5);
            }

            return new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 20, 25, 3);
        };

        var lookupTask = _service.LookupSlotsAsync(
            [
                "Wisp Prime Chassis Blueprint",
                "Ash Prime Systems Blueprint",
                "Wisp Prime Chassis"
            ],
            AppConfig.DefaultPlatform,
            result =>
            {
                lock (emittedOrder)
                {
                    emittedOrder.Add(result.SlotIndex);
                }

                if (result.SlotIndex == 1)
                {
                    fastEmitted.TrySetResult();
                }
            });

        await fastEmitted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        lock (emittedOrder)
        {
            Assert.Equal([1], emittedOrder);
        }

        releaseSlow.SetResult();
        var results = await lookupTask;

        Assert.Equal(2, _provider.PriceCallCount);
        Assert.Equal("45p | 50p", results[0].DisplayLabel);
        Assert.Equal("20p | 25p", results[1].DisplayLabel);
        Assert.Equal("45p | 50p", results[2].DisplayLabel);
        lock (emittedOrder)
        {
            Assert.Equal(1, emittedOrder[0]);
            Assert.Contains(0, emittedOrder);
            Assert.Contains(2, emittedOrder);
            Assert.Equal(3, emittedOrder.Count);
        }
    }

    [Fact]
    public async Task LookupSlotsAsync_WithProgressCallback_WhenCatalogFails_EmitsErrorForAllSlots()
    {
        _provider.CatalogResponder = _ =>
            Task.FromResult(new MarketCatalogResult(false, [], false, "Offline"));

        var emitted = new List<RelicSlotResult>();
        var results = await _service.LookupSlotsAsync(
            ["Wisp Prime Chassis Blueprint", "Forma Blueprint"],
            AppConfig.DefaultPlatform,
            emitted.Add);

        Assert.Equal(2, results.Count);
        Assert.Equal(2, emitted.Count);
        Assert.All(emitted, slot =>
        {
            Assert.Equal(SlotDisplayStatus.Error, slot.Status);
            Assert.Equal("Err", slot.DisplayLabel);
        });
    }

    [Fact]
    public async Task LookupSlotsAsync_ForwardsCrossplayAndIsolatesCacheBetweenCrossplayModes()
    {
        var callNumber = 0;
        _provider.PriceResponder = (itemKey, _, _) =>
        {
            callNumber++;
            return callNumber == 1
                ? Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 30, 34, 6))
                : Task.FromResult(new MarketPriceQuote(itemKey, PriceQuoteStatus.Available, 38, 41, 4));
        };

        var crossplayFirst = await _service.LookupSlotsAsync(
            ["Wisp Prime Chassis Blueprint"],
            "pc",
            crossplay: true);
        var pcOnlyFirst = await _service.LookupSlotsAsync(
            ["Wisp Prime Chassis Blueprint"],
            "pc",
            crossplay: false);
        var crossplaySecond = await _service.LookupSlotsAsync(
            ["Wisp Prime Chassis Blueprint"],
            "pc",
            crossplay: true);
        var pcOnlySecond = await _service.LookupSlotsAsync(
            ["Wisp Prime Chassis Blueprint"],
            "pc",
            crossplay: false);

        Assert.Equal("30p | 34p", crossplayFirst[0].DisplayLabel);
        Assert.Equal("38p | 41p", pcOnlyFirst[0].DisplayLabel);
        Assert.Equal("30p | 34p", crossplaySecond[0].DisplayLabel);
        Assert.Equal("38p | 41p", pcOnlySecond[0].DisplayLabel);
        Assert.Equal(2, _provider.PriceCallCount);
        Assert.Equal(
            [
                ("wisp_prime_chassis_blueprint", "pc", true),
                ("wisp_prime_chassis_blueprint", "pc", false)
            ],
            _provider.CapturedLookups);
    }

    private static List<OcrWordBox> CreateWordRow(IReadOnlyList<string> labels, double topY)
    {
        var words = new List<OcrWordBox>();
        var currentX = 40.0;

        foreach (var label in labels)
        {
            var parts = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var width = Math.Max(20.0, part.Length * 9.0);
                words.Add(new OcrWordBox(part, currentX, topY, width, 20));
                currentX += width + 8.0;
            }

            currentX += 80.0;
        }

        return words;
    }

    public void Dispose()
    {
        _service.Dispose();
    }
}
