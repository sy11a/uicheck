using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Run;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The bounds of the go-tos of the open on a fake page and a clock the test moves. A go-to the driver never answers is
// given up once the clock passed the timeout of the open and the margin of the driver (35 s): the site timeout. After an
// open the browser aborted, the page loads its own URL again within a third of the timeout and the margin (15 s): a load
// that never answers is given up then, and the open answers that the site is unavailable, or, when the page closed
// meanwhile, that the browser closed.
public sealed class OpenGoClockTests
{
    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 60_000;

    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The bound of the go-to of the open: the timeout of the open and the margin of the driver.
    private static readonly TimeSpan _goBound = TimeSpan.FromSeconds(30) + LoginCall.Margin;

    // The bound of the load again after an aborted open: a third of the timeout of the open and the margin.
    private static readonly TimeSpan _stayBound = TimeSpan.FromSeconds(10) + LoginCall.Margin;

    // A moment of the clock short of a bound.
    private static readonly TimeSpan _moment = TimeSpan.FromMilliseconds(100);

    // The driver never answers the go-to: the open waits until the clock passed 35 s, then answers the site timeout with
    // the origin (exit 4); the go-to ran once.
    [Fact(Timeout = Limit)]
    public async Task RunOnPageClocked_TheGoToNeverAnswers_IsTheSiteTimeoutOnceTheClockPassed35sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        ProbePage page = ProbePage.Make(goTo: () => ProbePage.GoNever());

        Task<Answer> open = OpenCommand.RunOnPageClockedAsync(page.Page, _profile, layer: null, [Base + "page"], clock, ct);
        Reached.Until(() => clock.Waiting > 0, "the go-to waits on the clock");
        clock.Advance(_goBound - _moment);
        int waitingBefore = clock.Waiting;
        bool pendingBefore = !open.IsCompleted;
        clock.Advance(_moment);
        Answer answer = await open.WaitAsync(ct);

        Assert.Equal(1, waitingBefore);
        Assert.True(pendingBefore, "the open did not wait for the go-to");
        Assert.Equal(new Answer("site timeout: http://h.example", ExitCode.Timeout), answer);
        Assert.Equal(1, page.GoTos);
    }

    // The browser aborts the open and the page, at a URL of the web, never loads its own URL again: the load is given up
    // once the clock passed 15 s, and the open answers that it was aborted and where the page is (exit 1): an aborted
    // navigation is no missing site.
    [Fact(Timeout = Limit)]
    public async Task RunOnPageClocked_TheLoadAfterAnAbortedOpenNeverAnswers_IsOpenAbortedAfter15sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        ProbePage page = AbortedThenNever();

        Task<Answer> open = OpenCommand.RunOnPageClockedAsync(page.Page, _profile, layer: null, [Base + "page"], clock, ct);
        Reached.Until(() => clock.Waiting > 0, "the load again waits on the clock");
        clock.Advance(_stayBound - _moment);
        int waitingBefore = clock.Waiting;
        bool pendingBefore = !open.IsCompleted;
        clock.Advance(_moment);
        Answer answer = await open.WaitAsync(ct);

        Assert.Equal(1, waitingBefore);
        Assert.True(pendingBefore, "the open did not wait for the load again");
        Assert.Equal(new Answer("open aborted: net::ERR_ABORTED; page at http://h.example/start", ExitCode.CheckFalse), answer);
        Assert.Equal(2, page.GoTos);
    }

    // The browser aborts the open, the page never loads its own URL again and closes meanwhile: once the clock passed
    // 15 s the open answers that the browser closed (exit 3).
    [Fact(Timeout = Limit)]
    public async Task RunOnPageClocked_ThePageClosesWhileItLoadsAgain_IsBrowserClosedAfter15sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        ProbePage page = AbortedThenNever();

        Task<Answer> open = OpenCommand.RunOnPageClockedAsync(page.Page, _profile, layer: null, [Base + "page"], clock, ct);
        Reached.Until(() => clock.Waiting > 0, "the load again waits on the clock");
        page.Fake.Close();
        clock.Advance(_stayBound);
        Answer answer = await open.WaitAsync(ct);

        Assert.Equal(new Answer("browser closed: run the command again", ExitCode.Unavailable), answer);
        Assert.Equal(2, page.GoTos);
    }

    // A page at a URL of the site whose first go-to the browser aborts and whose second one never answers.
    private static ProbePage AbortedThenNever()
    {
        int goTos = 0;
        ProbePage page = ProbePage.Make(goTo: () => Interlocked.Increment(ref goTos) is 1
            ? Task.FromException<IResponse?>(ProbePage.Failure("net::ERR_ABORTED at " + Base + "page"))
            : ProbePage.GoNever());
        page.Fake.Url = Base + "start";
        return page;
    }
}
