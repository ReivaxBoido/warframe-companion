using WarframeCompanion.Core.Models;
using WarframeCompanion.Providers.WarframeMarket.Tests.Fakes;

namespace WarframeCompanion.Providers.WarframeMarket.Tests;

public sealed class ItemCatalogDiskCacheTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly FakeTimeProvider _timeProvider;
    private readonly ItemCatalogDiskCache _cache;

    public ItemCatalogDiskCacheTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"wfm-cache-tests-{Guid.NewGuid():N}");
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        _cache = new ItemCatalogDiskCache(_tempDirectory, TimeSpan.FromHours(24), _timeProvider);
    }

    [Fact]
    public async Task TryReadFreshAsync_WhenFileIsMissing_ReturnsNull()
    {
        var items = await _cache.TryReadFreshAsync();

        Assert.Null(items);
    }

    [Fact]
    public async Task TryReadFreshAsync_WithinTtl_ReturnsWrittenItems()
    {
        var expected = new[]
        {
            new MarketItem("wisp_prime_chassis_blueprint", "Wisp Prime Chassis Blueprint", ["prime", "blueprint"]),
            new MarketItem("ash_prime_systems_blueprint", "Ash Prime Systems Blueprint", ["prime"])
        };

        await _cache.WriteAsync(expected);
        _timeProvider.Advance(TimeSpan.FromHours(23));

        var actual = await _cache.TryReadFreshAsync();

        Assert.NotNull(actual);
        Assert.Equal(2, actual.Count);
        Assert.Equal("wisp_prime_chassis_blueprint", actual[0].ItemKey);
        Assert.Equal("Wisp Prime Chassis Blueprint", actual[0].DisplayName);
        Assert.Equal(["prime", "blueprint"], actual[0].Tags);
    }

    [Fact]
    public async Task TryReadFreshAsync_AfterTtlExpires_ReturnsNullWhileTryReadAnyReturnsStaleItems()
    {
        var expected = new[]
        {
            new MarketItem("wisp_prime_chassis_blueprint", "Wisp Prime Chassis Blueprint", ["prime"])
        };

        await _cache.WriteAsync(expected);
        _timeProvider.Advance(TimeSpan.FromHours(24).Add(TimeSpan.FromSeconds(1)));

        var fresh = await _cache.TryReadFreshAsync();
        var stale = await _cache.TryReadAnyAsync();

        Assert.Null(fresh);
        Assert.NotNull(stale);
        Assert.Single(stale);
        Assert.Equal("wisp_prime_chassis_blueprint", stale[0].ItemKey);
    }

    [Fact]
    public async Task ReadMethods_WhenJsonIsCorrupt_ReturnNullWithoutThrowing()
    {
        Directory.CreateDirectory(_tempDirectory);
        var path = Path.Combine(_tempDirectory, ItemCatalogDiskCache.FileName);
        await File.WriteAllTextAsync(path, "{ broken json");

        var fresh = await _cache.TryReadFreshAsync();
        var stale = await _cache.TryReadAnyAsync();

        Assert.Null(fresh);
        Assert.Null(stale);
    }

    [Fact]
    public async Task WriteAsync_WhenOverwritingExistingCache_ReplacesAtomicallyWithNoTempFilesLeft()
    {
        await _cache.WriteAsync([new MarketItem("old_item", "Old Item", [])]);
        await _cache.WriteAsync([new MarketItem("new_item", "New Item", ["prime"])]);

        var actual = await _cache.TryReadFreshAsync();
        var remainingFiles = Directory.GetFiles(_tempDirectory);

        Assert.NotNull(actual);
        Assert.Single(actual);
        Assert.Equal("new_item", actual[0].ItemKey);
        Assert.Single(remainingFiles);
        Assert.Equal(ItemCatalogDiskCache.FileName, Path.GetFileName(remainingFiles[0]));
    }

    [Fact]
    public async Task Clear_RemovesExistingFileAndIsIdempotentWhenMissing()
    {
        await _cache.WriteAsync([new MarketItem("wisp_prime_chassis_blueprint", "Wisp Prime Chassis Blueprint", [])]);

        _cache.Clear();
        _cache.Clear();

        Assert.False(File.Exists(Path.Combine(_tempDirectory, ItemCatalogDiskCache.FileName)));
        Assert.Null(await _cache.TryReadAnyAsync());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
