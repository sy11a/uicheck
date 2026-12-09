using System.Diagnostics;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Sites.SiteLoginBoundKit;

namespace Uicheck.Core.Tests.Sites;

// The bounds of the sign-in of `login`, on a fake driver of Playwright: a state of the login that never comes ends it
// as a timeout of the login (exit 4), and nothing is saved; a look at the element of the probe past 10 s is no sign-in
// yet, and the sign-in goes on to its deadline, which a look past the deadline ends as one that took too long; a stop
// of the command ends a wait at once. The bounds run on the system clock, so each test waits its bound for real. The
// bounds of the check of a saved login are in SiteLoginBoundTests and SiteLoginDriverBoundTests.
public sealed class SiteLoginSignInBoundTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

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
}
