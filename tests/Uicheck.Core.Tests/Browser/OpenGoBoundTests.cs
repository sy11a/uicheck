using System.Diagnostics;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The go-to of the open that the driver never answers, on a fake page: it is given up after the timeout of the open
// (30 s) and the margin of the driver (5 s) and answers the site timeout with the origin (exit 4); a stop of the command
// ends the wait at once and goes up. The bound runs on the system clock, so the test of the bound waits it for real.
public sealed class OpenGoBoundTests
{
    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 120_000;

    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the go-to of the open waits for the driver: the timeout of the open and the margin of the driver.
    private static readonly TimeSpan _bound = TimeSpan.FromSeconds(30) + LoginCall.Margin;

    // The time after which a test stops the command, while the go-to is held.
    private static readonly TimeSpan _stopAfter = TimeSpan.FromMilliseconds(300);

    // How long after the stop the open may still take: far below the bound it would wait out if the stop did not end
    // the wait.
    private static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(10);

    // How early a timer may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The driver never answers the go-to: the site timeout with the origin once the go-to was given up; the go-to ran
    // once (a timeout is never tried again).
    [Fact(Timeout = Limit)]
    public async Task RunOnPage_TheGoToNeverAnswers_IsTheSiteTimeoutAfterTheBoundAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(goTo: () =>
        {
            watch.Start();
            return ProbePage.GoNever();
        });

        Answer answer = await OpenCommand.RunOnPageAsync(page.Page, _profile, layer: null, [Base + "page"], ct);

        TimeSpan took = watch.Elapsed;
        Assert.Equal(new Answer("site timeout: http://h.example", ExitCode.Timeout), answer);
        Assert.Equal(1, page.GoTos);
        Assert.InRange(took, _bound - _tick, _bound + TimeSpan.FromSeconds(40));
    }

    // The command stops while the driver never answers the go-to: the stop goes up at once, without waiting out the
    // bound of the go-to.
    [Fact(Timeout = Limit)]
    public async Task RunOnPage_StoppedWhileTheGoToNeverAnswers_EndsAtOnceAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(goTo: () =>
        {
            watch.Start();
            stop.CancelAfter(_stopAfter);
            return ProbePage.GoNever();
        });

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await OpenCommand.RunOnPageAsync(page.Page, _profile, layer: null, [Base + "page"], stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Equal(1, page.GoTos);
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
    }
}
