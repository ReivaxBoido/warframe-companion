namespace WarframeCompanion.Providers.WarframeMarket.Tests.Fakes;

internal sealed class FakeTimeProvider : TimeProvider
{
    private readonly object _lock = new();
    private readonly List<ScheduledTimer> _timers = [];
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset startUtc)
    {
        _utcNow = startUtc.ToUniversalTime();
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public void Advance(TimeSpan delta)
    {
        List<ScheduledTimer> dueTimers = [];

        lock (_lock)
        {
            _utcNow += delta;
            for (var index = _timers.Count - 1; index >= 0; index--)
            {
                var timer = _timers[index];
                if (timer.IsDisposed)
                {
                    _timers.RemoveAt(index);
                    continue;
                }

                if (timer.DueAtUtc <= _utcNow)
                {
                    dueTimers.Add(timer);
                    _timers.RemoveAt(index);
                }
            }
        }

        foreach (var timer in dueTimers)
        {
            timer.Fire();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ScheduledTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private void Register(ScheduledTimer timer)
    {
        bool fireImmediately;
        lock (_lock)
        {
            _timers.Remove(timer);
            if (timer.IsDisposed || timer.DueAtUtc is null)
            {
                return;
            }

            if (timer.DueAtUtc <= _utcNow)
            {
                fireImmediately = true;
            }
            else
            {
                fireImmediately = false;
                _timers.Add(timer);
            }
        }

        if (fireImmediately)
        {
            timer.Fire();
        }
    }

    private void Unregister(ScheduledTimer timer)
    {
        lock (_lock)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class ScheduledTimer : ITimer
    {
        private readonly FakeTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public ScheduledTimer(FakeTimeProvider owner, TimerCallback callback, object? state)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
        }

        public DateTimeOffset? DueAtUtc { get; private set; }
        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (IsDisposed)
            {
                return false;
            }

            DueAtUtc = dueTime == Timeout.InfiniteTimeSpan
                ? null
                : _owner.GetUtcNow() + dueTime;

            _owner.Register(this);
            return true;
        }

        public void Fire()
        {
            if (!IsDisposed)
            {
                _callback(_state);
            }
        }

        public void Dispose()
        {
            IsDisposed = true;
            _owner.Unregister(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
