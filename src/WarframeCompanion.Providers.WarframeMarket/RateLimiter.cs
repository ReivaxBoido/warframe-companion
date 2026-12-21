namespace WarframeCompanion.Providers.WarframeMarket;

internal sealed class RateLimiter : IDisposable
{
    private readonly int _maxRequests;
    private readonly TimeSpan _window;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<DateTimeOffset> _timestamps = new();

    public RateLimiter(int maxRequests = 3, TimeSpan? window = null, TimeProvider? timeProvider = null)
    {
        _maxRequests = maxRequests;
        _window = window ?? TimeSpan.FromSeconds(1);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                var now = _timeProvider.GetUtcNow();
                EvictExpiredTimestamps(now);

                if (_timestamps.Count < _maxRequests)
                {
                    _timestamps.Enqueue(now);
                    return;
                }

                var oldest = _timestamps.Peek();
                var waitDuration = _window - (now - oldest);
                if (waitDuration <= TimeSpan.Zero)
                {
                    continue;
                }

                await Task.Delay(waitDuration, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EvictExpiredTimestamps(DateTimeOffset now)
    {
        while (_timestamps.Count > 0 && now - _timestamps.Peek() >= _window)
        {
            _timestamps.Dequeue();
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }
}
