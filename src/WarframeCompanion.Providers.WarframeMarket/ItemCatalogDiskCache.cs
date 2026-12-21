using System.Text.Json;
using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Providers.WarframeMarket;

internal sealed class ItemCatalogDiskCache
{
    public const string FileName = "item-catalog.json";
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _cacheDirectory;
    private readonly string _cacheFilePath;
    private readonly TimeSpan _ttl;
    private readonly TimeProvider _timeProvider;

    public ItemCatalogDiskCache(
        string? cacheDirectory = null,
        TimeSpan? ttl = null,
        TimeProvider? timeProvider = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? GetDefaultCacheDirectory()
            : cacheDirectory;
        _cacheFilePath = Path.Combine(_cacheDirectory, FileName);
        _ttl = ttl ?? DefaultTtl;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static string GetDefaultCacheDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WarframeCompanion");

    public async Task<IReadOnlyList<MarketItem>?> TryReadFreshAsync(CancellationToken cancellationToken = default)
    {
        var entry = await TryReadEntryAsync(cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            return null;
        }

        var age = _timeProvider.GetUtcNow() - entry.FetchedAtUtc;
        return age <= _ttl ? entry.Items : null;
    }

    public async Task<IReadOnlyList<MarketItem>?> TryReadAnyAsync(CancellationToken cancellationToken = default)
    {
        var entry = await TryReadEntryAsync(cancellationToken).ConfigureAwait(false);
        return entry?.Items;
    }

    public async Task WriteAsync(IReadOnlyList<MarketItem> items, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_cacheDirectory);
        var entry = new CacheEntry(_timeProvider.GetUtcNow(), items);
        var tempFilePath = Path.Combine(_cacheDirectory, $"item-catalog.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = File.Create(tempFilePath))
            {
                await JsonSerializer.SerializeAsync(stream, entry, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(tempFilePath, _cacheFilePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempFilePath);
            throw;
        }
    }

    public void Clear()
    {
        TryDeleteFile(_cacheFilePath);
    }

    private async Task<CacheEntry?> TryReadEntryAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_cacheFilePath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(_cacheFilePath);
            var entry = await JsonSerializer.DeserializeAsync<CacheEntry>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            return entry?.Items is null ? null : entry;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record CacheEntry(DateTimeOffset FetchedAtUtc, IReadOnlyList<MarketItem> Items);
}
