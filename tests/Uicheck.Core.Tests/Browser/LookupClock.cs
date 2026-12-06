namespace Uicheck.Core.Tests.Browser;

// A virtual clock for a frame lookup and the fakes it calls: its time moves only when it fires a timer. RunAsync runs the
// work in steps on one thread at a time: the start of the work, then the firing of the timer due first (at its due time;
// timers due at one moment fire in the order they were set). A step ends when the work waits again: the work that
// waited on a timer goes on inline, on the thread of the step, to its next wait, before the firing returns. So a timer
// never fires while the work runs. Any use of the clock outside a step while the work runs (the work went on on another
// thread, where it could set a timer the next step should have seen) fails the run at once: it never fires a timer
// early in silence. A timer of an infinite due time never fires. Nothing of the clock reads the system clock or waits
// real time.
internal sealed class LookupClock : TimeProvider
{
    // The looks in a row without a timer to fire, while the work ends off a step, after which a work that never ends
    // fails the test.
    private const int Stuck = 100_000;

    private static readonly DateTimeOffset _epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Lock _gate = new();
    private readonly List<VirtualTimer> _pending = [];
    private long _now;
    private long _order;

    // Whether a run is on and its work has not ended, the thread of the step under way (none between steps), and the
    // first use of the clock outside a step during the run.
    private bool _running;
    private int _stepThread = -1;
    private string? _outside;

    // The time of the clock since its start.
    public TimeSpan Now
    {
        get
        {
            lock (_gate)
            {
                return TimeSpan.FromTicks(_now);
            }
        }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            Touch("a read of the time");
            return _now;
        }
    }

    public override DateTimeOffset GetUtcNow() => _epoch + TimeSpan.FromTicks(GetTimestamp());

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        VirtualTimer timer = new(this, callback, state);
        _ = timer.Change(dueTime, period);
        return timer;
    }

    // The time of the clock when the last work run on it ended: a timer the work left behind may fire after it ended,
    // and moves Now on, never this.
    public TimeSpan Ended { get; private set; }

    // Runs the work on the clock until it ends, and gives its answer; the time it took is Ended. The work and the timers
    // run on threads of the pool, without the context of the test.
    public async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        T answer = await Task.Run(async () => await PumpAsync(work), cancellationToken);
        return answer;
    }

    // Starts the work in a step, then fires the timer due first in a step each time the work waits, until it ends. A
    // work that ends off a step (its last continuation ran elsewhere) is waited for with yields; it must not use the
    // clock meanwhile.
    private async Task<T> PumpAsync<T>(Func<Task<T>> work)
    {
        lock (_gate)
        {
            _running = true;
            _outside = null;
        }

        Task<T> running = Step(StartOf(work));
        int idle = 0;
        while (!running.IsCompleted)
        {
            Outside();
            if (Step(() => FireNext()))
            {
                idle = 0;
                continue;
            }

            if (++idle > Stuck)
            {
                throw new InvalidOperationException("the work waits on nothing of the clock");
            }

            await Task.Yield();
        }

        Outside();
        return await running;
    }

    // Runs one step on this thread.
    private TResult Step<TResult>(Func<TResult> step)
    {
        lock (_gate)
        {
            _stepThread = Environment.CurrentManagedThreadId;
        }

        try
        {
            return step();
        }
        finally
        {
            lock (_gate)
            {
                _stepThread = -1;
            }
        }
    }

    // Fails the run when the work used the clock outside a step.
    private void Outside()
    {
        lock (_gate)
        {
            if (_outside is { } what)
            {
                throw new InvalidOperationException("the work used the clock outside a step of the run: " + what);
            }
        }
    }

    // The work, which notes the time of the clock when it ends; the run is over then.
    private async Task<T> EndedAsync<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        finally
        {
            lock (_gate)
            {
                Ended = TimeSpan.FromTicks(_now);
                _running = false;
            }
        }
    }

    // The start of the work as a step.
    private Func<Task<T>> StartOf<T>(Func<Task<T>> work) => async () => await EndedAsync(work);

    // Notes a use of the clock: one outside a step while the work runs is noted once. Called under the gate.
    private void Touch(string what)
    {
        if (!_running || _stepThread == Environment.CurrentManagedThreadId)
        {
            return;
        }

        _outside ??= what;
    }

    // Fires the timer due first, its time the time of the clock; false when no timer is set.
    private bool FireNext()
    {
        VirtualTimer? next;
        lock (_gate)
        {
            next = _pending.OrderBy(timer => timer.Due).ThenBy(timer => timer.Order).FirstOrDefault();
            if (next is null)
            {
                return false;
            }

            _ = _pending.Remove(next);
            _now = Math.Max(_now, next.Due);
            if (next.Period > 0)
            {
                next.Due = _now + next.Period;
                next.Order = ++_order;
                _pending.Add(next);
            }
        }

        next.Fire();
        return true;
    }

    // Sets a timer: due after the time given from now, then every period (none when zero or infinite).
    private void Set(VirtualTimer timer, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            Touch("a timer set");
            _ = _pending.Remove(timer);
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            timer.Due = _now + Math.Max(dueTime.Ticks, 0);
            timer.Period = period == Timeout.InfiniteTimeSpan ? 0 : Math.Max(period.Ticks, 0);
            timer.Order = ++_order;
            _pending.Add(timer);
        }
    }

    private void Drop(VirtualTimer timer)
    {
        lock (_gate)
        {
            Touch("a timer dropped");
            _ = _pending.Remove(timer);
        }
    }

    // A timer of the clock.
    private sealed class VirtualTimer(LookupClock clock, TimerCallback callback, object? state) : ITimer
    {
        public long Due { get; set; }

        public long Period { get; set; }

        public long Order { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            clock.Set(this, dueTime, period);
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose() => clock.Drop(this);

        public ValueTask DisposeAsync()
        {
            clock.Drop(this);
            return ValueTask.CompletedTask;
        }
    }
}
