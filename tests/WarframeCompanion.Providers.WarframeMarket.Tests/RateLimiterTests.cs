using WarframeCompanion.Providers.WarframeMarket.Tests.Fakes;

namespace WarframeCompanion.Providers.WarframeMarket.Tests;

public sealed class RateLimiterTests : IDisposable
{
    private readonly FakeTimeProvider _timeProvider;
    private readonly RateLimiter _limiter;

    public RateLimiterTests()
    {
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        _limiter = new RateLimiter(maxRequests: 3, TimeSpan.FromSeconds(1), _timeProvider);
    }

    [Fact]
    public async Task WaitAsync_AllowsFirstThreeRequestsImmediately()
    {
        var first = _limiter.WaitAsync();
        var second = _limiter.WaitAsync();
        var third = _limiter.WaitAsync();

        await Task.WhenAll(first, second, third);

        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.True(third.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_BlocksFourthRequestUntilOneSecondWindowRollsOver()
    {
        await _limiter.WaitAsync();
        _timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        await _limiter.WaitAsync();
        _timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        await _limiter.WaitAsync();

        var fourth = _limiter.WaitAsync();
        await Task.Yield();
        Assert.False(fourth.IsCompleted);

        _timeProvider.Advance(TimeSpan.FromMilliseconds(599));
        await Task.Yield();
        Assert.False(fourth.IsCompleted);

        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        await fourth.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(fourth.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_WhenCancelledWhileWaiting_ThrowsOperationCanceledException()
    {
        await _limiter.WaitAsync();
        await _limiter.WaitAsync();
        await _limiter.WaitAsync();

        using var cancellation = new CancellationTokenSource();
        var fourth = _limiter.WaitAsync(cancellation.Token);
        await Task.Yield();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fourth);
    }

    public void Dispose()
    {
        _limiter.Dispose();
    }
}
