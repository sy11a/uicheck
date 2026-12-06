namespace Uicheck.Host.Tests;

// A clock of the host whose time moves only when the test steps it: the time and the timestamps follow Step, so the
// time of the last request the host noted (HostContext.SinceLastRequest) tells the test whether the host read a request
// since the last step. Its timers are those of the system: the host's own waits run as they do in production.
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

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, dueTime, period);

    // Moves the time on by one second.
    public void Step()
    {
        lock (_gate)
        {
            _now += TimeSpan.FromSeconds(1);
        }
    }
}
