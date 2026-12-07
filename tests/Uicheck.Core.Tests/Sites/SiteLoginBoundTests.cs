using System.Diagnostics;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The calls of `login` and `login --check` that a driver may never answer, on a fake driver of Playwright: a start of
// the driver past 30 s, a context or a state past 10 s each end the command as a timeout of the login (exit 4) and save
// nothing; a close of the browser past 5 s and an end of the driver past 10 s are given up, and the answer stands; a
// look at the element of the probe past 10 s is no sign-in yet, and the sign-in goes on to its deadline; a stop of the
// command ends a wait at once, and a stopped command waits a moment at most (1 s) for the end of its driver; a failed
// end of the driver never replaces the answer. What comes after its wait stopped is let go. A go-to of the probe the
// driver never answers is the site timeout (exit 4) and a wait for its element the driver never answers a timeout of
// the login (exit 4), each after the timeout of the probe and the margin of the driver (5 s); the driver's own failure of
// the wait is a lost login. The bounds run on the system clock, so each test waits its bound for real.
public sealed class SiteLoginBoundTests : IDisposable
{
    private const string Base = "http://h.example/";

    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 90_000;

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the probe waits for its page and its element.
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(1);

    // The time the operator may take to sign in, when the sign-in must not reach it.
    private static readonly TimeSpan _signIn = TimeSpan.FromMinutes(1);

    // The time after which a test stops the command, while a call is held.
    private static readonly TimeSpan _stopAfter = TimeSpan.FromMilliseconds(300);

    // How long after the stop a command may still take when it stops a making or a look: well below the bound of the
    // call (10 s) it would wait out if the stop did not end the wait.
    private static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(8);

    // How long after the stop a command may still take when it stops the close of the browser: well below the bound of
    // the close (5 s) it would wait out if the stop did not end the wait.
    private static readonly TimeSpan _closeStopSlack = TimeSpan.FromSeconds(4);

    // How early a timer of a stop or of a wait may fire as the stopwatch reads it: a timer counts the coarse tick of the
    // system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The time a go-to or a wait for the element the driver never answers is waited for: the timeout of the probe and
    // the margin of the driver.
    private static TimeSpan ProbeBound => _wait + LoginCall.Margin;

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

    // The end of the driver blocks and never returns: the login is ok once the end was given up (10 s).
    [Fact(Timeout = Limit)]
    public async Task Check_TheEndOfTheDriverNeverReturns_IsOkOnceTheEndIsGivenUpAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        using ManualResetEventSlim release = new();
        FakeDriver driver = new FakeDriver { Ending = () => release.Wait(ct) }.Then(ProbePage.Make());
        Stopwatch watch = Stopwatch.StartNew();
        Answer answer;
        try
        {
            answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);
        }
        finally
        {
            // The end that was given up returns once the test is done with it.
            release.Set();
        }

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("login ok: lab", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // The driver never starts: a timeout of the login after 30 s; the driver that starts after it is ended.
    [Fact(Timeout = Limit)]
    public async Task Check_TheDriverDoesNotStartInTime_IsATimeoutOfTheLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        FakeDriver driver = new();
        HeldCall starting = HeldCall.Of<IPlaywright>();
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, starting.Call<IPlaywright>(), ct);

        TimeSpan took = watch.Elapsed;
        starting.End(driver.Playwright);
        await driver.Ended.Task.WaitAsync(ct);
        Assert.Equal(("timeout: login", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((0, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, TimeSpan.FromSeconds(29), TimeSpan.FromSeconds(50));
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

    // The end of the driver fails: the answer stands, and the driver is ended once.
    [Fact(Timeout = Limit)]
    public async Task Check_TheEndOfTheDriverFails_IsOkAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        FakeDriver driver = new FakeDriver { Ending = () => throw new InvalidOperationException("the driver is gone") }
            .Then(ProbePage.Make());

        Answer answer = await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, ct);

        Assert.Equal(("login ok: lab", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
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

    // The command stops while the close of the browser never ends, and the end of the driver never returns either: the
    // stop goes up once the end had its moment (1 s), without waiting out the close; the browser is closed once and the
    // driver ended once.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheCloseOfTheBrowserNeverEnds_AndTheEndNeverReturns_EndsAfterTheMomentOfTheEndAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Saved();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using ManualResetEventSlim release = new();
        Stopwatch watch = new();
        FakeDriver driver = new FakeDriver
        {
            BrowserClose = () =>
            {
                watch.Start();
                stop.CancelAfter(_stopAfter);
                return ProbePage.Never();
            },
            Ending = () => release.Wait(ct),
        }.Then(ProbePage.Make());
        try
        {
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await SiteLogin.CheckAsync(_profile, paths, _wait, driver.Start, stop.Token));
        }
        finally
        {
            // The end that was given up returns once the test is done with it.
            release.Set();
        }

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, _stopAfter + LoginCall.StoppedEnd - _tick, _stopAfter + _closeStopSlack);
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

    // ---- the sign-in ----

    // The state of the login never comes: a timeout of the login, and nothing is saved.
    [Fact(Timeout = Limit)]
    public async Task SignIn_TheStateNeverComes_IsATimeoutOfTheLoginAndSavesNothingAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Paths();
        ProbePage page = ProbePage.Make();
        ProbePage probe = ProbePage.Make();
        FakeDriver driver = new FakeDriver { Pages = [page.Page], StorageState = () => HeldCall.Of<string>().Task }.Then(page).Then(probe);
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.SignInAsync(_profile, paths, _signIn, headless: true, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("timeout: login", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Empty(Directory.GetFileSystemEntries(paths.StateDirectory));
        Assert.Equal((1, 1, 1), (driver.BrowserCloses, driver.Disposes, probe.Closes));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // The first look at the element of the probe never answers and the next one shows it: the sign-in goes on after
    // the first look was given up (10 s), and the login is saved.
    [Fact(Timeout = Limit)]
    public async Task SignIn_ALookThatNeverAnswers_TheSignInGoesOnAndSavesTheLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Paths();
        ProbePage page = ProbePage.Make(looks: [ProbePage.Unanswered, ProbePage.Shown]);
        FakeDriver driver = new FakeDriver { Pages = [page.Page] }.Then(page).Then(ProbePage.Make());
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.SignInAsync(_profile, paths, _signIn, headless: true, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("login saved: lab", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal(driver.State, await File.ReadAllTextAsync(paths.StorageStatePath, ct));
        Assert.Equal(2, page.Looks);
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // No look at the element of the probe ever answers: each is given up after 10 s, and the sign-in ends at its
    // deadline as a sign-in that took too long (a deadline below a minute reads 0 min), with nothing saved.
    [Fact(Timeout = Limit)]
    public async Task SignIn_NoLookEverAnswers_EndsAtTheDeadlineAndSavesNothingAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Paths();
        ProbePage page = ProbePage.Make(looks: [ProbePage.Unanswered]);
        FakeDriver driver = new FakeDriver { Pages = [page.Page] }.Then(page);
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.SignInAsync(_profile, paths, TimeSpan.FromSeconds(5), headless: true, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("login timed out after 0 min", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Empty(Directory.GetFileSystemEntries(paths.StateDirectory));
        Assert.Equal(1, page.Looks);
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // The command stops while a look at the element of the probe never answers: the stop goes up at once, without
    // waiting out the look; nothing is saved, and the page was looked at once.
    [Fact(Timeout = Limit)]
    public async Task SignIn_StoppedWhileALookNeverAnswers_EndsAtOnceAndSavesNothingAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Paths();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(looks:
        [
            () =>
            {
                watch.Start();
                stop.CancelAfter(_stopAfter);
                return ProbePage.Unanswered();
            },
        ]);
        FakeDriver driver = new FakeDriver { Pages = [page.Page] }.Then(page);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await SiteLogin.SignInAsync(_profile, paths, _signIn, headless: true, driver.Start, stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Empty(Directory.GetFileSystemEntries(paths.StateDirectory));
        Assert.Equal(1, page.Looks);
        Assert.Equal((1, 1), (driver.BrowserCloses, driver.Disposes));
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
    }

    // Two pages whose looks never answer, and a deadline below the bound of a look: the first look is given up after
    // 10 s, the deadline has passed by then, so the second page is never looked at, and the sign-in ends as one that
    // took too long, with nothing saved.
    [Fact(Timeout = Limit)]
    public async Task SignIn_TwoPagesWhoseLooksNeverAnswer_EndsAtTheDeadlineAfterOneLookAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        HostPaths paths = Paths();
        ProbePage first = ProbePage.Make(looks: [ProbePage.Unanswered]);
        ProbePage second = ProbePage.Make(looks: [ProbePage.Unanswered]);
        FakeDriver driver = new FakeDriver { Pages = [first.Page, second.Page] }.Then(first);
        Stopwatch watch = Stopwatch.StartNew();

        Answer answer = await SiteLogin.SignInAsync(_profile, paths, TimeSpan.FromSeconds(5), headless: true, driver.Start, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(("login timed out after 0 min", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Empty(Directory.GetFileSystemEntries(paths.StateDirectory));
        Assert.Equal((1, 0), (first.Looks, second.Looks));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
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
