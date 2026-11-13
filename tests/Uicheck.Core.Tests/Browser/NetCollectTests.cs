using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// Fix #33: a request that failed is over. It is not pending, and the wait of the net for a count of answers counts it
// as answered: the wait ends at once instead of running to the end of the wait of the command (5 s). The clock is a
// virtual one: each read moves it on by a millisecond, and a timer, when the clock fires its timers, moves it on by
// its time and fires, so the time the clock ran is the time the net waited.
public sealed class NetCollectTests
{
    private static readonly Uri _url = new("http://127.0.0.1/api/x?token=secret");

    private static NetEntry Failed() =>
        new("GET", _url, 0, "fetch", Response: null, Task.CompletedTask) { Failed = true };

    private static NetEntry OnItsWay(Task done) =>
        new("GET", _url, 0, "fetch", Response: null, done);

    [Fact]
    public void Entry_ThatFailed_IsNotPending_AndOneWithoutAnAnswerIs()
    {
        NetEntry pending = OnItsWay(new TaskCompletionSource().Task);

        Assert.True(Failed().Failed);
        Assert.False(Failed().Pending);
        Assert.False(pending.Failed);
        Assert.True(pending.Pending);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Collect_AFailedMatch_CountsAsAnsweredAndTheWaitEndsAtOnceAsync(int minimum)
    {
        NetEntry failed = Failed();
        SteppingClock clock = new(firesTimers: true);

        IReadOnlyList<NetEntry> matches = await NetCommand.CollectAsync(
            () => [failed], "*api/x*", minimum, clock, TestContext.Current.CancellationToken);

        Assert.Same(failed, Assert.Single(matches));
        Assert.True(clock.Ran < TimeSpan.FromSeconds(1), "the net waited " + clock.Ran.ToString());
    }

    // The control of the clock: a match on its way holds the net to the end of its wait, and is listed as it is.
    [Fact]
    public async Task Collect_AMatchOnItsWay_HoldsTheNetToTheEndOfItsWaitAsync()
    {
        NetEntry pending = OnItsWay(new TaskCompletionSource().Task);
        SteppingClock clock = new(firesTimers: true);

        IReadOnlyList<NetEntry> matches = await NetCommand.CollectAsync(
            () => [pending], "*api/x*", 1, clock, TestContext.Current.CancellationToken);

        Assert.Same(pending, Assert.Single(matches));
        Assert.True(clock.Ran >= TimeSpan.FromSeconds(5), "the net waited " + clock.Ran.ToString());
    }

    // A match that fails while the net waits for it ends the wait: the net does not go on waiting for its failure.
    [Fact]
    public async Task Collect_AMatchThatFailsWhileTheNetWaits_EndsTheWaitAsync()
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NetEntry onItsWay = OnItsWay(done.Task);
        NetEntry current = onItsWay;
        SteppingClock clock = new(firesTimers: false);

        Task<IReadOnlyList<NetEntry>> collect = NetCommand.CollectAsync(
            () => [Failed(), Volatile.Read(ref current)], "*api/x*", 2, clock, TestContext.Current.CancellationToken);
        Volatile.Write(ref current, onItsWay with { Failed = true });
        done.SetResult();
        IReadOnlyList<NetEntry> matches = await collect;

        Assert.Equal(2, matches.Count);
        Assert.All(matches, match => Assert.True(match.Failed));
        Assert.True(clock.Ran < TimeSpan.FromSeconds(1), "the net waited " + clock.Ran.ToString());
    }

    // A virtual clock: a read moves it on by a millisecond; when the clock fires its timers, a timer moves it on by its
    // time and fires at once, else a timer never fires and the clock does not move for it.
    private sealed class SteppingClock(bool firesTimers) : TimeProvider
    {
        private static readonly DateTimeOffset _start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private long _ticks;

        public TimeSpan Ran => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

        public override DateTimeOffset GetUtcNow() =>
            _start + TimeSpan.FromTicks(Interlocked.Add(ref _ticks, TimeSpan.TicksPerMillisecond));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (firesTimers && dueTime != Timeout.InfiniteTimeSpan)
            {
                _ = Interlocked.Add(ref _ticks, dueTime.Ticks);
                _ = Task.Run(() => callback(state), CancellationToken.None);
            }

            return new IdleTimer();
        }

        private sealed class IdleTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
