using System.Net;
using System.Text;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Providers.WarframeMarket.Tests.Fakes;

namespace WarframeCompanion.Providers.WarframeMarket.Tests;

public sealed class WarframeMarketV2ProviderTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly FakeTimeProvider _timeProvider;

    public WarframeMarketV2ProviderTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"wfm-provider-tests-{Guid.NewGuid():N}");
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task GetItemCatalogAsync_FetchesV2ItemsWithRequiredHeadersAndSkipsInvalidEntries()
    {
        var itemsJson = await ReadFixtureAsync("v2-items-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(itemsJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var result = await provider.GetItemCatalogAsync();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsStale);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("wisp_prime_chassis_blueprint", result.Items[0].ItemKey);
        Assert.Equal("Wisp Prime Chassis Blueprint", result.Items[0].DisplayName);
        Assert.Equal("ash_prime_systems_blueprint", result.Items[1].ItemKey);

        var request = Assert.Single(handler.CapturedRequests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.warframe.market/v2/items", request.RequestUri?.AbsoluteUri);
        Assert.DoesNotContain("/v1", request.RequestUri?.AbsoluteUri ?? string.Empty);
        AssertHeader(request, "Accept", "application/json");
        AssertHeader(request, "Platform", "pc");
        AssertHeader(request, "Language", "en");
        AssertHeader(request, "User-Agent", WarframeMarketV2Provider.DefaultUserAgent);
    }

    [Fact]
    public async Task GetItemCatalogAsync_WhenFreshDiskCacheExists_DoesNotCallNetwork()
    {
        var itemsJson = await ReadFixtureAsync("v2-items-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(itemsJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var first = await provider.GetItemCatalogAsync();
        _timeProvider.Advance(TimeSpan.FromHours(1));
        var second = await provider.GetItemCatalogAsync();

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.False(second.IsStale);
        Assert.Equal(2, second.Items.Count);
        Assert.Single(handler.CapturedRequests);
    }

    [Fact]
    public async Task GetItemCatalogAsync_WhenCacheExpiredAndRefreshFails_ReturnsStaleCatalog()
    {
        var itemsJson = await ReadFixtureAsync("v2-items-sample.json");
        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(callCount == 1
                ? JsonResponse(itemsJson)
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        await provider.GetItemCatalogAsync();
        _timeProvider.Advance(TimeSpan.FromHours(25));
        var refreshed = await provider.GetItemCatalogAsync();

        Assert.True(refreshed.IsSuccess);
        Assert.True(refreshed.IsStale);
        Assert.Equal(2, refreshed.Items.Count);
        Assert.Equal(2, handler.CapturedRequests.Count);
    }

    [Fact]
    public async Task GetItemCatalogAsync_WhenNetworkFailsWithNoCache_ReturnsFailureWithoutThrowing()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("Network down"));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var result = await provider.GetItemCatalogAsync();

        Assert.False(result.IsSuccess);
        Assert.Empty(result.Items);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task ClearCatalogCacheAsync_ForcesNextCatalogCallToHitNetwork()
    {
        var itemsJson = await ReadFixtureAsync("v2-items-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(itemsJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        await provider.GetItemCatalogAsync();
        await provider.ClearCatalogCacheAsync();
        await provider.GetItemCatalogAsync();

        Assert.Equal(2, handler.CapturedRequests.Count);
    }

    [Fact]
    public async Task GetItemPriceAsync_FetchesV2OrdersWithEscapedKeyAndFiltersToInGameSellers()
    {
        var ordersJson = await ReadFixtureAsync("v2-item-orders-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(ordersJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal("wisp_prime_chassis_blueprint", quote.ItemKey);
        Assert.Equal(PriceQuoteStatus.Available, quote.Status);
        Assert.Equal(29, quote.LowestPlatinum);
        Assert.Equal(34, quote.LowerQuartilePlatinum);
        Assert.Equal(5, quote.SampleCount);
        Assert.Null(quote.ErrorMessage);

        var request = Assert.Single(handler.CapturedRequests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(
            "https://api.warframe.market/v2/orders/item/wisp_prime_chassis_blueprint",
            request.RequestUri?.AbsoluteUri);
        Assert.DoesNotContain("/v1", request.RequestUri?.AbsoluteUri ?? string.Empty);
        AssertHeader(request, "Accept", "application/json");
        AssertHeader(request, "Platform", "pc");
        AssertHeader(request, "Crossplay", "true");
        AssertHeader(request, "Language", "en");
        AssertHeader(request, "User-Agent", WarframeMarketV2Provider.DefaultUserAgent);
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenCrossplayIsDisabled_SendsCrossplayFalseHeader()
    {
        var ordersJson = await ReadFixtureAsync("v2-item-orders-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(ordersJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint", platform: "pc", crossplay: false);

        Assert.Equal(PriceQuoteStatus.Available, quote.Status);
        var request = Assert.Single(handler.CapturedRequests);
        AssertHeader(request, "Platform", "pc");
        AssertHeader(request, "Crossplay", "false");
    }

    [Fact]
    public async Task GetItemPriceAsync_EscapesSpecialCharactersAndSendsCustomPlatformHeader()
    {
        var ordersJson = await ReadFixtureAsync("v2-item-orders-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(ordersJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("item/with space", platform: "playstation");

        Assert.Equal(PriceQuoteStatus.Available, quote.Status);
        var request = Assert.Single(handler.CapturedRequests);
        Assert.Equal(
            "https://api.warframe.market/v2/orders/item/item%2Fwith%20space",
            request.RequestUri?.AbsoluteUri);
        AssertHeader(request, "Platform", "playstation");
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenNoInGameSellOrdersExist_ReturnsNoInGameSellers()
    {
        const string onlineOnlyJson = """
            {
              "apiVersion": "0.25.0",
              "data": [
                {
                  "type": "sell",
                  "platinum": 20,
                  "visible": true,
                  "user": { "status": "online" }
                },
                {
                  "type": "buy",
                  "platinum": 10,
                  "visible": true,
                  "user": { "status": "ingame" }
                }
              ],
              "error": null
            }
            """;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(onlineOnlyJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.NoInGameSellers, quote.Status);
        Assert.Null(quote.LowestPlatinum);
        Assert.Null(quote.LowerQuartilePlatinum);
        Assert.Equal(0, quote.SampleCount);
    }

    [Fact]
    public async Task GetItemPriceAsync_EnforcesRateLimitAcrossRapidRequests()
    {
        var ordersJson = await ReadFixtureAsync("v2-item-orders-sample.json");
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(ordersJson)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        await provider.GetItemPriceAsync("item_1");
        await provider.GetItemPriceAsync("item_2");
        await provider.GetItemPriceAsync("item_3");

        var fourthTask = provider.GetItemPriceAsync("item_4");
        await Task.Yield();
        Assert.False(fourthTask.IsCompleted);
        Assert.Equal(3, handler.CapturedRequests.Count);

        _timeProvider.Advance(TimeSpan.FromSeconds(1));
        var fourthQuote = await fourthTask.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(PriceQuoteStatus.Available, fourthQuote.Status);
        Assert.Equal(4, handler.CapturedRequests.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetItemPriceAsync_WithBlankItemKey_ReturnsNotFoundWithoutNetworkCall(string itemKey)
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call network"));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync(itemKey);

        Assert.Equal(PriceQuoteStatus.NotFound, quote.Status);
        Assert.Null(quote.LowestPlatinum);
        Assert.Null(quote.LowerQuartilePlatinum);
        Assert.Equal(0, quote.SampleCount);
        Assert.Empty(handler.CapturedRequests);
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenApiReturns404_ReturnsNotFound()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("nonexistent_prime_part");

        Assert.Equal(PriceQuoteStatus.NotFound, quote.Status);
        Assert.Null(quote.LowestPlatinum);
        Assert.Null(quote.LowerQuartilePlatinum);
        Assert.Equal(0, quote.SampleCount);
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenApiReturns429_ReturnsRateLimitError()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.Error, quote.Status);
        Assert.Contains("rate limit", quote.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenApiReturns500_ReturnsErrorWithoutThrowing()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.Error, quote.Status);
        Assert.False(string.IsNullOrWhiteSpace(quote.ErrorMessage));
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenNetworkThrows_ReturnsErrorWithoutThrowing()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("Connection reset"));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.Error, quote.Status);
        Assert.Contains("Connection reset", quote.ErrorMessage);
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenRequestTimesOut_ReturnsTimeoutError()
    {
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient, timeout: TimeSpan.FromMilliseconds(50));

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.Error, quote.Status);
        Assert.Contains("timed out", quote.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{ not valid json")]
    [InlineData("""{ "apiVersion": "0.25.0", "data": null, "error": null }""")]
    public async Task GetItemPriceAsync_WhenResponseBodyIsMalformedOrNullData_ReturnsError(string body)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(body)));
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);

        var quote = await provider.GetItemPriceAsync("wisp_prime_chassis_blueprint");

        Assert.Equal(PriceQuoteStatus.Error, quote.Status);
        Assert.False(string.IsNullOrWhiteSpace(quote.ErrorMessage));
    }

    [Fact]
    public async Task GetItemPriceAsync_WhenCallerCancels_PropagatesOperationCanceledException()
    {
        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);
        using var provider = CreateProvider(httpClient);
        using var callerCts = new CancellationTokenSource();
        callerCts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.GetItemPriceAsync("wisp_prime_chassis_blueprint", cancellationToken: callerCts.Token));
    }

    private WarframeMarketV2Provider CreateProvider(HttpClient httpClient, TimeSpan? timeout = null) =>
        new(
            httpClient,
            _tempDirectory,
            TimeSpan.FromHours(24),
            timeout ?? TimeSpan.FromSeconds(5),
            _timeProvider);

    private static Task<string> ReadFixtureAsync(string fileName) =>
        File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName));

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static void AssertHeader(CapturedRequest request, string headerName, string expectedValue)
    {
        Assert.True(request.Headers.TryGetValue(headerName, out var values), $"Missing header: {headerName}");
        Assert.Contains(expectedValue, values);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
