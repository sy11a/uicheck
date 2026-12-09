using System.Diagnostics;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Sites.SiteLoginBoundKit;

namespace Uicheck.Core.Tests.Sites;

// The bounds of `login --check` on a saved login, around the start and the end of the driver, on a fake driver of
// Playwright: a start of the driver past 30 s ends the command as a timeout of the login (exit 4) and the driver that
// starts after it is ended; an end of the driver past 10 s is given up, and the answer stands; a failed end of the
// driver never replaces the answer; a stop of the command that meets a close of the browser that never ends waits a
// moment at most (1 s) for the end of its driver. The bounds run on the system clock, so each test waits its bound for
// real. The making of the context, the close of the browser and the calls of the probe have their bounds in
// SiteLoginBoundTests, the sign-in in SiteLoginSignInBoundTests.
public sealed class SiteLoginDriverBoundTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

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

    // The paths of the site "lab", with a saved state of the login.
    private HostPaths Saved()
    {
        string state = Path.Combine(_temp.Path, "state");
        _ = Directory.CreateDirectory(state);
        HostPaths paths = new(state, "lab");
        Assert.True(StorageState.Save(paths, "{\"cookies\":[],\"origins\":[]}"));
        return paths;
    }
}
