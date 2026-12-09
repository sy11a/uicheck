using System.Diagnostics;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Sites.SiteLoginBoundKit;

namespace Uicheck.Core.Tests.Sites;

// The bounds of `login --check` on a saved login, around the making of the context, the close of the browser and the
// calls of the probe, on a fake driver of Playwright: a context past 10 s ends the command as a timeout of the login
// (exit 4) and saves nothing; a close of the browser past 5 s is given up, and the answer stands; a stop of the command
// ends a wait at once, and a stopped command waits a moment at most (1 s) for the end of its driver; a failed end of the
// driver never replaces the answer. A go-to of the probe the driver never answers is the site timeout (exit 4) and a
// wait for its element the driver never answers a timeout of the login (exit 4), each after the timeout of the probe and
// the margin of the driver (5 s); the driver's own failure of the wait is a lost login. The bounds run on the system
// clock, so each test waits its bound for real. The start and the end of the driver have their bounds in
// SiteLoginDriverBoundTests, the sign-in in SiteLoginSignInBoundTests.
public sealed class SiteLoginBoundTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    // ---- the check of a saved login ----

    // The close of the browser never ends: the login is ok once the close was given up (5 s), and the driver is ended
    // once.
    [Fact(Timeout = Limit)]
    public async Task Check_TheCloseOfTheBrowserNeverEnds_IsOkOnceTheCloseIsGivenUpAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        ProbePage probe = ProbePage.Make();
        FakeDriver driver = new FakeDriver { BrowserClose = () => ProbePage.Never() }.Then(probe);
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("login ok: lab", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((1, 1, 1), (driver.BrowserCloses, driver.Disposes, probe.Closes));
        Assert.InRange(took, TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(25));
    }

    // The context is not made within 10 s: a timeout of the login; the browser is closed, the driver ended, and the
    // context that comes after it is let go.
    [Fact(Timeout = Limit)]
    public async Task Check_TheContextIsNotMadeInTime_IsATimeoutOfTheLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        HeldCall making = HeldCall.Of<IBrowserContext>();
        FakeDriver driver = new() { NewContext = () => making.Task };
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        making.End(driver.Context);
        await driver.ContextLetGo.Task.WaitAsync(ct);
        Assert.Equal(("timeout: login", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((1, 1, 1), (driver.BrowserCloses, driver.Disposes, driver.ContextDisposes));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // The command stops while the context is being made: the stop goes up at once, the browser is closed and the
    // driver ended. The stop is armed once the making of the context was asked for, so it always falls inside the wait.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheContextIsMade_EndsAtOnceAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        HeldCall making = HeldCall.Of<IBrowserContext>();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        int asked = 0;
        FakeDriver driver = new()
        {
            NewContext = () =>
            {
                _ = Interlocked.Increment(ref asked);
                watch.Start();
                stop.CancelAfter(_stopAfter);
                return making.Task;
            },
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 1, 1), (Volatile.Read(ref asked), driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
    }

    // The context is not made within 10 s and the end of the driver fails: the timeout of the login stands.
    [Fact(Timeout = Limit)]
    public async Task Check_TheContextIsNotMadeInTimeAndTheEndOfTheDriverFails_IsATimeoutOfTheLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        HeldCall making = HeldCall.Of<IBrowserContext>();
        FakeDriver driver = new()
        {
            NewContext = () => making.Task,
            Ending = () => throw new InvalidOperationException("the driver is gone"),
        };
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("timeout: login", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // The command stops while the close of the browser never ends, and the driver ends at once: the stop goes up at
    // once, without waiting out the close; the browser is closed once and the driver ended once.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheCloseOfTheBrowserNeverEnds_EndsAtOnceAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        FakeDriver driver = new FakeDriver
        {
            BrowserClose = () =>
            {
                watch.Start();
                stop.CancelAfter(_stopAfter);
                return ProbePage.Never();
            },
        }.Then(ProbePage.Make());

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _closeStopSlack);
    }

    // The driver never answers the go-to of the probe: the site timeout with the origin (exit 4) once the go-to was
    // given up, not a hang; the probe page and the browser are closed and the driver ended.
    [Fact(Timeout = Limit)]
    public async Task Check_TheGoToOfTheProbeNeverAnswers_IsTheSiteTimeoutAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        Stopwatch watch = new();
        ProbePage probe = ProbePage.Make(goTo: () =>
        {
            watch.Start();
            return ProbePage.GoNever();
        });
        FakeDriver driver = new FakeDriver().Then(probe);

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("site timeout: http://h.example", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((1, 1, 1, 0), (driver.BrowserCloses, driver.Disposes, probe.Closes, probe.Waits));
        Assert.InRange(took, ProbeBound - _tick, ProbeBound * 4);
    }

    // The driver never answers the wait for the element of the probe: a timeout of the login (exit 4) once the wait was
    // given up, never a lost login; the probe page and the browser are closed and the driver ended.
    [Fact(Timeout = Limit)]
    public async Task Check_TheWaitForTheElementOfTheProbeNeverAnswers_IsATimeoutOfTheLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        Stopwatch watch = new();
        ProbePage probe = ProbePage.Make(waitFor: () =>
        {
            watch.Start();
            return ProbePage.Never();
        });
        FakeDriver driver = new FakeDriver().Then(probe);

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("timeout: login", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((1, 1, 1, 1), (driver.BrowserCloses, driver.Disposes, probe.Closes, probe.Waits));
        Assert.InRange(took, ProbeBound - _tick, ProbeBound * 4);
    }

    // The driver fails the wait for the element of the probe itself, at once, with its own timeout or with a failure of
    // the browser: the element did not come, and the login is lost.
    [Theory(Timeout = Limit)]
    [InlineData("timeout")]
    [InlineData("failure")]
    public async Task Check_TheDriverFailsTheWaitForTheElementOfTheProbe_IsALostLoginAsync(string failure)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        Exception failed = failure is "timeout"
            ? new TimeoutException("Timeout 1000ms exceeded.")
            : ProbePage.Failure("Target page, context or browser has been closed");
        ProbePage probe = ProbePage.Make(waitFor: () => Task.FromException(failed));
        FakeDriver driver = new FakeDriver().Then(probe);

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        Assert.Equal(("login expired: run uicheck login lab", ExitCode.Unavailable), (answer.Line, answer.Code));
        Assert.Equal((1, 1, 1), (driver.BrowserCloses, driver.Disposes, probe.Closes));
    }

    // The paths of the site "lab", whose state directory exists and holds no state.
    private HostPaths Paths()
    {
        string state = Path.Combine(_temp.Path, "state");
        _ = Directory.CreateDirectory(state);
        return new HostPaths(state, "lab");
    }

    // The paths of the site "lab", with a saved state of the login.
    private HostPaths Saved()
    {
        HostPaths paths = Paths();
        Assert.True(StorageState.Save(paths, "{\"cookies\":[],\"origins\":[]}"));
        return paths;
    }
}
