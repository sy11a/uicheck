namespace Uicheck.Core.Tests.Plan;

// A clock that moves only when a wait moves it: a timer of up to a minute fires at once and moves the clock by its wait
// (a within_s retry takes no real time); a longer one (the deadline of an end of a session) never fires.
internal sealed class StepClock : TimeProvider
{
    private readonly Lock _gate = new();
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != Timeout.InfiniteTimeSpan && dueTime <= TimeSpan.FromMinutes(1))
        {
            lock (_gate)
            {
                _now += dueTime;
            }

            _ = ThreadPool.UnsafeQueueUserWorkItem(_ => callback(state), state: null);
        }

        return new NoTimer();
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
