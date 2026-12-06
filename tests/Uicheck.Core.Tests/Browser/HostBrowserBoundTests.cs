using System.Collections;
using System.Diagnostics;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Tests.Run;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The bounds of the browser of the host on fake drivers and a clock the test moves. The close of the old browser on a
// restart is given up after 5 s and the new browser launches with a new driver. A driver that died is dropped at once,
// its end on a thread of its own: an end past its bound (10 s) counts as stuck until it ends. The dispose of the browser
// waits for the end of its driver 10 s at most, on the clock given and, when nobody moves that clock, on the clock of
// the system. While more than two ends are stuck no new driver starts and the launch fails; a stuck end that ends
// lets the next launch start one again. A start of the driver past its bound (30 s) fails the launch, and a driver that
// comes later is ended.
public sealed class HostBrowserBoundTests
{
    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 120_000;


    // The bound of the close of the old browser on a restart.
    private static readonly TimeSpan _browserClose = TimeSpan.FromSeconds(5);

    // The bound of the end of a driver.
    private static readonly TimeSpan _driverEnd = TimeSpan.FromSeconds(10);

    // The bound of the start of a driver.
    private static readonly TimeSpan _driverStart = TimeSpan.FromSeconds(30);

    // A moment of the clock short of a bound.
    private static readonly TimeSpan _moment = TimeSpan.FromMilliseconds(100);

    // How long past its bound a wait on the clock of the system may still take on a loaded machine.
    private static readonly TimeSpan _slack = TimeSpan.FromSeconds(40);

    // How early a timer may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The close of the old browser never ends: the restart waits for it until the clock passed 5 s (short of it, its
    // timer is still set, the old driver is not ended and no new one started), then gives it up, ends the old driver and
    // launches the browser with a new one; the generation goes one up.
    [Fact(Timeout = Limit)]
    public async Task Restart_TheOldCloseNeverEnds_IsGivenUpAfter5s_AndANewDriverLaunchesAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver first = new() { BrowserClose = () => ProbePage.Never() };
        using HostDriver second = new();
        Starts starts = new(first, second);
        using HostBrowser browser = Browser(starts, clock);
        Assert.True(await browser.EnsureAsync(ct));
        Assert.Equal(1, browser.Generation);

        Task<bool> restart = browser.RestartAsync(ct);
        Reached.Until(() => clock.Waiting > 0, "the close of the old browser waits on the clock");
        clock.Advance(_browserClose - _moment);

        // The close timer is still set (a timer that fired is cleared at once), so nothing of the restart went on.
        (int Waiting, int Disposes, int Starts) before = (clock.Waiting, first.Disposes, starts.Count);
        clock.Advance(_moment);
        bool restarted = await restart.WaitAsync(ct);
        await first.Ended.Task.WaitAsync(ct);

        Assert.Equal((1, 0, 1), before);
        Assert.True(restarted);
        Assert.Equal(2, starts.Count);
        Assert.Equal(2, browser.Generation);
        Assert.Equal((1, 1), (first.BrowserCloses, first.Disposes));
        Assert.Equal(1, second.Launches);
        Assert.True(browser.IsAlive);
    }

    // The driver died and its end blocks: the check of the driver answers false at once, without the clock moving, and
    // the driver is pending from then on; the end counts as stuck only once the clock passed its bound (10 s); once it
    // ends, the driver is neither stuck nor pending.
    [Fact(Timeout = Limit)]
    public async Task CheckDriver_TheDriverDiedAndItsEndBlocks_IsFalseAtOnce_AndTheEndIsStuckAfter10sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver driver = new(endBlocks: true);
        using HostBrowser browser = Browser(new Starts(driver), clock);
        Assert.True(await browser.EnsureAsync(ct));
        driver.NewContext = () => HostDriver.Dead();

        bool answers = await browser.CheckDriverAsync(ct).WaitAsync(ct);
        int pendingAtOnce = browser.PendingDrivers;
        await driver.Ended.Task.WaitAsync(ct);
        Reached.Until(() => clock.Waiting > 0, "the watch of the end waits on the clock");
        int stuckAtOnce = browser.StuckEnds;
        clock.Advance(_driverEnd - _moment);
        int stuckBefore = browser.StuckEnds;
        clock.Advance(_moment);
        Reached.Until(() => browser.StuckEnds is 1, "the end past its bound counts as stuck");
        driver.Release();
        Reached.Until(() => browser.StuckEnds is 0, "the end that ended is not stuck any more");
        Reached.Until(() => browser.PendingDrivers is 0, "the driver whose end returned is not pending any more");

        Assert.False(answers);
        Assert.False(browser.IsAlive);
        Assert.Equal(1, pendingAtOnce);
        Assert.Equal((0, 0), (stuckAtOnce, stuckBefore));
        Assert.Equal(1, driver.Disposes);
    }

    // The end of the driver that died returns within its bound: it never counts as stuck, also once the clock passed it.
    [Fact(Timeout = Limit)]
    public async Task CheckDriver_TheEndOfTheDeadDriverReturns_IsNeverStuckAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver driver = new();
        using HostBrowser browser = Browser(new Starts(driver), clock);
        Assert.True(await browser.EnsureAsync(ct));
        driver.NewContext = () => HostDriver.Dead();

        Assert.False(await browser.CheckDriverAsync(ct));
        await driver.Left.Task.WaitAsync(ct);
        Reached.Until(() => clock.Waiting is 0, "the watch of the end let go of its timer");
        clock.Advance(_driverEnd + _driverEnd);

        Assert.Equal(0, browser.StuckEnds);
    }

    // The end of the driver blocks when the browser is disposed: the dispose waits for it until the clock passed 10 s,
    // then returns; the end counts as stuck from then on.
    [Fact(Timeout = Limit)]
    public async Task Dispose_TheEndOfTheDriverBlocks_ReturnsOnceTheClockPassed10sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver driver = new(endBlocks: true);
        using HostBrowser browser = Browser(new Starts(driver), clock);
        Assert.True(await browser.EnsureAsync(ct));

        Task disposed = Task.Run(() => browser.Dispose(), ct);
        await driver.Ended.Task.WaitAsync(ct);

        // The watch of the end and the wait of the dispose each wait on the clock.
        Reached.Until(() => clock.Waiting >= 2, "the dispose waits on the clock");
        clock.Advance(_driverEnd - _moment);

        // Both timers are still set (a timer that fired is cleared at once).
        int waitingBefore = clock.Waiting;
        bool pendingBefore = !disposed.IsCompleted;
        Stopwatch watch = Stopwatch.StartNew();
        clock.Advance(_moment);
        await disposed.WaitAsync(ct);
        TimeSpan took = watch.Elapsed;
        Reached.Until(() => browser.StuckEnds is 1, "the end past its bound counts as stuck");

        Assert.Equal(2, waitingBefore);
        Assert.True(pendingBefore, "the dispose did not wait for the end of the driver");
        Assert.True(took < _driverEnd, took.ToString());
        Assert.False(browser.IsAlive);
        Assert.Equal(1, driver.Disposes);
    }

    // The end of the driver blocks and nobody moves the clock: the dispose still returns after 10 s on the clock of the
    // system.
    [Fact(Timeout = Limit)]
    public async Task Dispose_TheEndBlocksAndTheClockStands_ReturnsAfter10sOfTheSystemClockAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver driver = new(endBlocks: true);
        using HostBrowser browser = Browser(new Starts(driver), clock);
        Assert.True(await browser.EnsureAsync(ct));

        Stopwatch watch = Stopwatch.StartNew();
        await Task.Run(() => browser.Dispose(), ct);
        TimeSpan took = watch.Elapsed;

        Assert.InRange(took, _driverEnd - _tick, _driverEnd + _slack);
        Assert.Equal(1, driver.Disposes);
    }

    // Three drivers died and their ends block: they are pending without the clock moving, and the next launch fails
    // and starts no driver. One of the ends returns: two are pending, and the next launch starts a driver again.
    [Fact(Timeout = Limit)]
    public async Task Ensure_MoreThanTwoDriversPending_StartsNoDriver_UntilOneEndsAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver first = new(endBlocks: true);
        using HostDriver second = new(endBlocks: true);
        using HostDriver third = new(endBlocks: true);
        using HostDriver fourth = new();
        Starts starts = new(first, second, third, fourth);
        using HostBrowser browser = Browser(starts, clock);

        foreach (HostDriver driver in new[] { first, second, third })
        {
            Assert.True(await browser.EnsureAsync(ct));
            driver.NewContext = () => HostDriver.Dead();
            Assert.False(await browser.CheckDriverAsync(ct));
        }

        int pending = browser.PendingDrivers;
        bool launchedWhilePending = await browser.EnsureAsync(ct);
        int startsWhilePending = starts.Count;
        first.Release();
        Reached.Until(() => browser.PendingDrivers is 2, "the driver whose end returned is not pending any more");
        bool launchedAfter = await browser.EnsureAsync(ct);

        Assert.Equal(3, pending);
        Assert.False(launchedWhilePending);
        Assert.Equal(3, startsWhilePending);
        Assert.True(launchedAfter);
        Assert.Equal(4, starts.Count);
        Assert.Equal(1, fourth.Launches);
        Assert.Equal(4, browser.Generation);
        Assert.Equal(0, browser.StuckEnds);
    }

    // Three restarts hand over ends of drivers that block: the third restart and the launch after it fail without a
    // start of a driver. One of the ends returns: the next launch starts a driver again.
    [Fact(Timeout = Limit)]
    public async Task Restart_ThreeEndsThatBlock_TheNextLaunchStartsNoDriver_UntilOneReturnsAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver first = new(endBlocks: true);
        using HostDriver second = new(endBlocks: true);
        using HostDriver third = new(endBlocks: true);
        using HostDriver fourth = new();
        Starts starts = new(first, second, third, fourth);
        using HostBrowser browser = Browser(starts, clock);
        Assert.True(await browser.EnsureAsync(ct));

        bool[] restarted =
        [
            await browser.RestartAsync(ct),
            await browser.RestartAsync(ct),
            await browser.RestartAsync(ct),
        ];
        bool launchedWhilePending = await browser.EnsureAsync(ct);
        int startsWhilePending = starts.Count;
        second.Release();
        Reached.Until(() => browser.PendingDrivers is 2, "the driver whose end returned is not pending any more");
        bool launchedAfter = await browser.EnsureAsync(ct);

        Assert.Equal([true, true, false], restarted);
        Assert.False(launchedWhilePending);
        Assert.Equal(3, startsWhilePending);
        Assert.True(launchedAfter);
        Assert.Equal(4, starts.Count);
        Assert.Equal(1, fourth.Launches);
    }

    // Healthy restarts, one after the other once the end of the last driver returned, are never refused: each starts
    // a new driver, and no driver is pending once the last end returned.
    [Fact(Timeout = Limit)]
    public async Task Restart_HealthyDrivers_IsNeverRefused_AndNoDriverStaysPendingAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const int Restarts = 10;
        ManualClock clock = new();
        HostDriver[] drivers = [.. Enumerable.Range(0, Restarts + 1).Select(_ => new HostDriver())];
        try
        {
            Starts starts = new(drivers);
            using HostBrowser browser = Browser(starts, clock);
            Assert.True(await browser.EnsureAsync(ct));
            List<bool> restarted = [];
            for (int index = 0; index < Restarts; index++)
            {
                restarted.Add(await browser.RestartAsync(ct));
                await drivers[index].Left.Task.WaitAsync(ct);
            }

            Reached.Until(() => browser.PendingDrivers is 0, "the drivers whose ends returned are not pending any more");

            Assert.All(restarted, done => Assert.True(done));
            Assert.Equal(Restarts + 1, starts.Count);
            Assert.Equal(Restarts + 1, browser.Generation);
        }
        finally
        {
            foreach (HostDriver driver in drivers)
            {
                driver.Dispose();
            }
        }
    }

    // Starts of drivers that never answer: each launch fails once the clock passed 30 s, and each hung start is pending
    // from then on. After three, the next launch fails without a start. A held start that completes ends its driver,
    // which is pending until its end returned; a held start that fails is not pending any more at once; then the next
    // launch starts a driver again.
    [Fact(Timeout = Limit)]
    public async Task Ensure_ThreeHungStarts_StartNoDriver_UntilTheyComeOrFailAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver late = new(endBlocks: true);
        using HostDriver healthy = new();
        HeldCall[] held = [HeldCall.Of<IPlaywright>(), HeldCall.Of<IPlaywright>(), HeldCall.Of<IPlaywright>()];
        Starts starts = new([.. held, healthy]);
        using HostBrowser browser = Browser(starts, clock);

        List<int> pendingAfterEach = [];
        for (int index = 0; index < held.Length; index++)
        {
            Task<bool> launch = browser.EnsureAsync(ct);
            Reached.Until(() => clock.Waiting > 0, "the start of the driver waits on the clock");
            clock.Advance(_driverStart);
            Assert.False(await launch.WaitAsync(ct));
            pendingAfterEach.Add(browser.PendingDrivers);
        }

        bool launchedWhilePending = await browser.EnsureAsync(ct);
        int callsWhilePending = starts.Count;
        held[0].End(late.Playwright);
        await late.Ended.Task.WaitAsync(ct);

        // The late driver's end is pending in place of its start.
        Reached.Until(() => browser.PendingDrivers is 3, "the end of the late driver is pending in place of its start");
        held[1].Fail(ProbePage.Failure("the driver did not start"));
        Reached.Until(() => browser.PendingDrivers is 2, "the start that failed is not pending any more");
        int stillPending = browser.PendingDrivers;
        late.Release();
        Reached.Until(() => browser.PendingDrivers is 1, "the driver whose end returned is not pending any more");
        bool launchedAfter = await browser.EnsureAsync(ct);

        Assert.Equal([1, 2, 3], pendingAfterEach);
        Assert.False(launchedWhilePending);
        Assert.Equal(3, callsWhilePending);
        Assert.Equal(2, stillPending);
        Assert.Equal(1, late.Disposes);
        Assert.Equal(0, late.Launches);
        Assert.True(launchedAfter);
        Assert.Equal(4, starts.Count);
        Assert.Equal(1, healthy.Launches);
    }

    // The start of the driver never answers: the launch fails once the clock passed 30 s; the driver that comes after it
    // is ended.
    [Fact(Timeout = Limit)]
    public async Task Ensure_TheStartOfTheDriverNeverAnswers_FailsAfter30s_AndALateDriverIsEndedAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        using HostDriver late = new();
        HeldCall start = HeldCall.Of<IPlaywright>();
        using HostBrowser browser = new(profile: null, new Hashtable(), start.Call<IPlaywright>(), clock);

        Task<bool> launch = browser.EnsureAsync(ct);
        Reached.Until(() => clock.Waiting > 0, "the start of the driver waits on the clock");
        clock.Advance(_driverStart - _moment);

        // The timer of the start is still set (a timer that fired is cleared at once).
        int waitingBefore = clock.Waiting;
        bool pendingBefore = !launch.IsCompleted;
        clock.Advance(_moment);
        bool launched = await launch.WaitAsync(ct);
        int pendingWhileHung = browser.PendingDrivers;
        start.End(late.Playwright);
        await late.Ended.Task.WaitAsync(ct);
        Reached.Until(() => browser.PendingDrivers is 0, "the late driver whose end returned is not pending any more");

        Assert.Equal(1, waitingBefore);
        Assert.True(pendingBefore, "the launch did not wait for the start of the driver");
        Assert.Equal(1, pendingWhileHung);
        Assert.False(launched);
        Assert.False(browser.IsAlive);
        Assert.Equal((0, 1), (late.Launches, late.Disposes));
        Assert.Equal(0, browser.Generation);
    }

    // The browser of a host whose drivers come from the starts given, on the clock given.
    private static HostBrowser Browser(Starts starts, TimeProvider clock) =>
        new(profile: null, new Hashtable(), starts.Next, clock);

    // The starts of the drivers, in order: a driver given starts at once, a held call starts when the test ends it, if
    // ever. The starts are counted.
    private sealed class Starts(params object[] starts)
    {
        private int _count;

        // The starts so far.
        public int Count => Volatile.Read(ref _count);

        // The next start.
        public Func<Task<IPlaywright>> Next => async () => await StartOfAsync<IPlaywright>(starts[Interlocked.Increment(ref _count) - 1]);

        // A start: the driver given, at once, or the driver of the held call once the test ends it.
        private static async Task<T> StartOfAsync<T>(object start) =>
            start is HostDriver driver ? (T)driver.Playwright : await (Task<T>)((HeldCall)start).Task;
    }
}
