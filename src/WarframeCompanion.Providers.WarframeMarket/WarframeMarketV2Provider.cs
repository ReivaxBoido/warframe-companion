using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Ports;
using WarframeCompanion.Core.Pricing;
using WarframeCompanion.Providers.WarframeMarket.Dtos;

namespace WarframeCompanion.Providers.WarframeMarket;

public sealed class WarframeMarketV2Provider : IMarketPriceProvider, IDisposable
{
    public const string BaseUrl = "https://api.warframe.market/v2/";
    public const string DefaultPlatform = "pc";
    public const string DefaultUserAgent = "WarframeRelicOverlay/1.0";
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    private static readonly Uri BaseUri = new(BaseUrl);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly ItemCatalogDiskCache _catalogCache;
    private readonly RateLimiter _rateLimiter;
    private readonly TimeSpan _requestTimeout;
    private readonly bool _ownsHttpClient;

    public WarframeMarketV2Provider(
        HttpClient? httpClient = null,
        string? cacheDirectory = null,
        TimeSpan? catalogTtl = null,
        TimeSpan? requestTimeout = null,
        TimeProvider? timeProvider = null)
    {
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient();
        _catalogCache = new ItemCatalogDiskCache(cacheDirectory, catalogTtl, timeProvider);
        _rateLimiter = new RateLimiter(maxRequests: 3, TimeSpan.FromSeconds(1), timeProvider);
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    public async Task<MarketCatalogResult> GetItemCatalogAsync(CancellationToken cancellationToken = default)
    {
        var freshItems = await _catalogCache.TryReadFreshAsync(cancellationToken).ConfigureAwait(false);
        if (freshItems is not null)
        {
            return new MarketCatalogResult(IsSuccess: true, freshItems);
        }

        var (fetchedItems, errorMessage) = await FetchCatalogFromApiAsync(cancellationToken).ConfigureAwait(false);
        if (fetchedItems is not null)
        {
            await _catalogCache.WriteAsync(fetchedItems, cancellationToken).ConfigureAwait(false);
            return new MarketCatalogResult(IsSuccess: true, fetchedItems);
        }

        var staleItems = await _catalogCache.TryReadAnyAsync(cancellationToken).ConfigureAwait(false);
        if (staleItems is not null)
        {
            return new MarketCatalogResult(IsSuccess: true, staleItems, IsStale: true, errorMessage);
        }

        return new MarketCatalogResult(IsSuccess: false, [], IsStale: false, errorMessage);
    }

    public async Task<MarketPriceQuote> GetItemPriceAsync(
        string itemKey,
        string platform = DefaultPlatform,
        bool crossplay = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemKey))
        {
            return new MarketPriceQuote(itemKey ?? string.Empty, PriceQuoteStatus.NotFound, null, null, 0);
        }

        var trimmedKey = itemKey.Trim();
        var normalizedPlatform = string.IsNullOrWhiteSpace(platform)
            ? DefaultPlatform
            : platform.Trim().ToLowerInvariant();
        var escapedKey = Uri.EscapeDataString(trimmedKey);

        using var request = CreateRequest($"orders/item/{escapedKey}", normalizedPlatform, crossplay);
        using var timeoutCts = CreateTimeoutCancellation(cancellationToken);

        try
        {
            await _rateLimiter.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return MapHttpErrorQuote(trimmedKey, response.StatusCode);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            var envelope = await JsonSerializer
                .DeserializeAsync<WfmV2Envelope<List<WfmV2OrderDto>>>(stream, JsonOptions, timeoutCts.Token)
                .ConfigureAwait(false);

            if (envelope?.Data is null)
            {
                return new MarketPriceQuote(
                    trimmedKey,
                    PriceQuoteStatus.Error,
                    null,
                    null,
                    0,
                    "Market API response body was empty or invalid.");
            }

            var orders = MapOrders(envelope.Data);
            var (lowestPlatinum, lowerQuartilePlatinum, sampleCount) = PriceCalculator.CalculateInGameSellPrices(orders);

            return lowestPlatinum is null || lowerQuartilePlatinum is null
                ? new MarketPriceQuote(trimmedKey, PriceQuoteStatus.NoInGameSellers, null, null, 0)
                : new MarketPriceQuote(
                    trimmedKey,
                    PriceQuoteStatus.Available,
                    lowestPlatinum,
                    lowerQuartilePlatinum,
                    sampleCount);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new MarketPriceQuote(
                trimmedKey,
                PriceQuoteStatus.Error,
                null,
                null,
                0,
                "Market API request timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return new MarketPriceQuote(trimmedKey, PriceQuoteStatus.Error, null, null, 0, ex.Message);
        }
    }

    public Task ClearCatalogCacheAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _catalogCache.Clear();
        return Task.CompletedTask;
    }

    private async Task<(IReadOnlyList<MarketItem>? Items, string? ErrorMessage)> FetchCatalogFromApiAsync(
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest("items", DefaultPlatform);
        using var timeoutCts = CreateTimeoutCancellation(cancellationToken);

        try
        {
            await _rateLimiter.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (null, $"Catalog request failed with HTTP {(int)response.StatusCode}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            var envelope = await JsonSerializer
                .DeserializeAsync<WfmV2Envelope<List<WfmV2ItemDto>>>(stream, JsonOptions, timeoutCts.Token)
                .ConfigureAwait(false);

            if (envelope?.Data is null)
            {
                return (null, "Catalog response body was empty or invalid.");
            }

            return (MapCatalogItems(envelope.Data), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (null, "Catalog request timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return (null, ex.Message);
        }
    }

    private static List<MarketItem> MapCatalogItems(IReadOnlyList<WfmV2ItemDto> dtos)
    {
        var items = new List<MarketItem>(dtos.Count);
        foreach (var dto in dtos)
        {
            if (string.IsNullOrWhiteSpace(dto.Slug))
            {
                continue;
            }

            if (dto.I18n is null ||
                !dto.I18n.TryGetValue("en", out var english) ||
                string.IsNullOrWhiteSpace(english.Name))
            {
                continue;
            }

            IReadOnlyList<string> tags = dto.Tags is null ? [] : dto.Tags.ToArray();
            items.Add(new MarketItem(dto.Slug, english.Name, tags));
        }

        return items;
    }

    private static MarketPriceQuote MapHttpErrorQuote(string itemKey, HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.NotFound => new MarketPriceQuote(itemKey, PriceQuoteStatus.NotFound, null, null, 0),
            HttpStatusCode.TooManyRequests => new MarketPriceQuote(
                itemKey,
                PriceQuoteStatus.Error,
                null,
                null,
                0,
                "Rate limited by Warframe.market API (HTTP 429)."),
            _ => new MarketPriceQuote(
                itemKey,
                PriceQuoteStatus.Error,
                null,
                null,
                0,
                $"Market API request failed with HTTP {(int)statusCode}.")
        };

    private static List<MarketOrder> MapOrders(IReadOnlyList<WfmV2OrderDto> source)
    {
        var orders = new List<MarketOrder>(source.Count);
        foreach (var dto in source)
        {
            orders.Add(new MarketOrder(
                dto.Platinum,
                MapOrderType(dto.Type),
                MapSellerStatus(dto.User?.Status),
                dto.Visible));
        }

        return orders;
    }

    private static OrderType MapOrderType(string? orderType) =>
        string.Equals(orderType, "sell", StringComparison.OrdinalIgnoreCase)
            ? OrderType.Sell
            : OrderType.Buy;

    private static SellerStatus MapSellerStatus(string? status) =>
        status?.ToLowerInvariant() switch
        {
            "ingame" => SellerStatus.InGame,
            "online" => SellerStatus.Online,
            "offline" => SellerStatus.Offline,
            _ => SellerStatus.Unknown
        };

    private static HttpRequestMessage CreateRequest(string relativePath, string platform, bool? crossplay = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri, relativePath));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("Platform", string.IsNullOrWhiteSpace(platform) ? DefaultPlatform : platform);
        if (crossplay is not null)
        {
            request.Headers.Add("Crossplay", crossplay.Value ? "true" : "false");
        }

        request.Headers.Add("Language", "en");
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        return request;
    }

    private CancellationTokenSource CreateTimeoutCancellation(CancellationToken callerToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        linked.CancelAfter(_requestTimeout);
        return linked;
    }

    public void Dispose()
    {
        _rateLimiter.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
