namespace Uicheck.Core.Tests.Plan;

// A clock that moves only by hand, and whose timers fire at once, moving the clock by their wait: a retry of 250 ms
// takes no real time.
//
// The timer of a CancellationTokenSource (a bound the code arms around a call) is lazy: it never fires on the pool, so
// it cannot cancel a send that finishes on its own thread. It fires at the first clock operation (a read or an advance)
// after it was armed, moving the clock to its due time, unless it was disposed first (a bound the call outlived is
// disposed, and never fires). Every other timer (a Task.Delay, which nothing but its own firing wakes) fires on the
// pool at once, as it always did.
internal sealed class AutoClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<LazyTimer> _pending = [];
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        Fire();
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public void Advance(TimeSpan by)
    {
        Fire();
        lock (_gate)
        {
            _now += by;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (state is CancellationTokenSource)
        {
            LazyTimer lazy = new(this, callback, state);
            _ = lazy.Change(dueTime, period);
            return lazy;
        }

        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            Move(dueTime);
            _ = ThreadPool.UnsafeQueueUserWorkItem(_ => callback(state), state: null);
        }

        return new NoTimer();
    }

    private void Move(TimeSpan by)
    {
        lock (_gate)
        {
            _now += by;
        }
    }

    // The lazy timers armed so far fire, in the order they were armed, and the clock moves by each one's wait.
    private void Fire()
    {
        while (true)
        {
            LazyTimer? next;
            lock (_gate)
            {
                if (_pending.Count is 0)
                {
                    return;
                }

                next = _pending[0];
                _pending.RemoveAt(0);
                _now += next.Wait;
            }

            next.Run();
        }
    }

    private sealed class LazyTimer(AutoClock owner, TimerCallback callback, object? state) : ITimer
    {
        public TimeSpan Wait { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                _ = owner._pending.Remove(this);
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    return true;
                }

                Wait = dueTime;
                owner._pending.Add(this);
                return true;
            }
        }

        public void Run() => callback(state);

        public void Dispose()
        {
            lock (owner._gate)
            {
                _ = owner._pending.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            lock (owner._gate)
            {
                _ = owner._pending.Remove(this);
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
