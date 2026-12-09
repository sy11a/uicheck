using System.Diagnostics;
using System.Runtime.CompilerServices;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Browser;
using Xunit;
using static Uicheck.Core.Tests.Sites.LoginProbeBoundKit;

namespace Uicheck.Core.Tests.Sites;

// The bounds of the calls of the probe of the login into the driver, on a fake context: a look at the element of the
// probe that never answers is given up after 10 s, and the element is not shown; a go-to or a wait for the element of
// the probe that the driver never answers is given up after the timeout of the probe and the margin of the driver (5 s):
// the go-to as a site timeout, the wait as a timeout of the probe, never as a lost login; only the driver's own failure
// of the wait is a lost login. A stop of the command ends the go-to and the wait at once, and goes up; a call given up
// that fails later leaves no unobserved failure. The bounds run on the system clock, so each test waits its bound for
// real. The making and the close of the probe page have their bounds in LoginProbeBoundTests.
public sealed class LoginProbeCallBoundTests
{
    // The time the probe waits for its element in a test that stops a go-to or a wait: its bound (15 s with the margin)
    // lies well past the stop and its slack.
    private static readonly TimeSpan _longWait = TimeSpan.FromSeconds(10);

    // The time a go-to or a wait for the element the driver never answers is waited for: the timeout of the probe and
    // the margin of the driver.
    private static TimeSpan Bound => _wait + LoginCall.Margin;

    // ---- the look at the element of the probe ----

    // A look that never answers is given up after 10 s: the element is not shown now.
    [Fact(Timeout = Limit)]
    public async Task IsVisible_ALookThatNeverAnswers_IsNotShownAfterTheBoundAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ProbePage page = ProbePage.Make(looks: [ProbePage.Unanswered]);
        Stopwatch watch = Stopwatch.StartNew();

        bool shown = await LoginProbe.IsVisibleAsync(page.Page, _profile).WaitAsync(ct);

        TimeSpan took = watch.Elapsed;
        Assert.False(shown);
        Assert.Equal(1, page.Looks);
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
    }

    // ---- the go-to of the probe ----

    // The driver never answers the go-to: the site timeout with the origin once the go-to was given up (the timeout and
    // the margin); the element is never waited for, and the probe page is closed.
    [Fact(Timeout = Limit)]
    public async Task Check_TheGoToNeverAnswers_IsTheSiteTimeoutAfterTheBoundAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(goTo: () =>
        {
            watch.Start();
            return ProbePage.GoNever();
        });
        (FakeContext context, _) = Context(page);

        Answer? answer = await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct);

        TimeSpan took = watch.Elapsed;
        Assert.NotNull(answer);
        Assert.Equal(("site timeout: http://h.example", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal((1, 0, 1, true), (page.GoTos, page.Waits, page.Closes, page.Fake.IsClosed));
        Assert.InRange(took, Bound - _tick, Bound * 3);
    }

    // The command stops while the driver never answers the go-to: the stop goes up at once, without waiting out the
    // bound of the go-to; the element is never waited for, and the probe page is closed.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheGoToNeverAnswers_EndsAtOnceAndClosesThePageAsync()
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
        (FakeContext context, _) = Context(page);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await LoginProbe.CheckAsync(context.Context, _profile, _longWait, stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 0, 1, true), (page.GoTos, page.Waits, page.Closes, page.Fake.IsClosed));
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
    }

    // The go-to fails after it was given up: its failure is observed, so no unobserved task exception reaches the
    // scheduler when its tasks are collected. The control, a failure nobody observes, shows that the collection did
    // report in this process.
    [Fact(Timeout = Limit)]
    public async Task Check_AGoToThatFailsAfterTheBound_LeavesNoUnobservedFailureAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string late = "late-go-to-" + Guid.NewGuid().ToString("N");
        string control = "control-" + Guid.NewGuid().ToString("N");
        using UnobservedRecorder recorder = new();

        Answer? answer = await GoToFailsLateAsync(late, ct);
        FaultUnobserved(control);
        await CollectAsync();

        string[] unobserved = recorder.Messages;
        Assert.NotNull(answer);
        Assert.Equal(("site timeout: http://h.example", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Contains(control, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(late, unobserved, StringComparer.Ordinal);
    }

    // ---- the wait for the element of the probe ----

    // The driver never answers the wait for the element: the probe fails as a timeout once the wait was given up (the
    // timeout and the margin), never as a lost login, and the probe page is closed.
    [Fact(Timeout = Limit)]
    public async Task Check_TheWaitForTheElementNeverAnswers_IsATimeoutNotALostLoginAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(waitFor: () =>
        {
            watch.Start();
            return ProbePage.Never();
        });
        (FakeContext context, _) = Context(page);

        _ = await Assert.ThrowsAsync<TimeoutException>(
            async () => await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct));

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 1, 1, true), (page.GoTos, page.Waits, page.Closes, page.Fake.IsClosed));
        Assert.InRange(took, Bound - _tick, Bound * 3);
    }

    // The command stops while the driver never answers the wait for the element: the stop goes up at once, without
    // waiting out the bound of the wait, and the probe page is closed.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheWaitForTheElementNeverAnswers_EndsAtOnceAndClosesThePageAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(waitFor: () =>
        {
            watch.Start();
            stop.CancelAfter(_stopAfter);
            return ProbePage.Never();
        });
        (FakeContext context, _) = Context(page);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await LoginProbe.CheckAsync(context.Context, _profile, _longWait, stop.Token));

        TimeSpan took = watch.Elapsed;
        Assert.Equal((1, 1, 1, true), (page.GoTos, page.Waits, page.Closes, page.Fake.IsClosed));
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
    }

    // The driver fails the wait for the element itself, at once: with its own timeout, with a failure of the browser, or
    // by refusing the wait as it is asked for. The element did not come: the login is lost, and the probe page is
    // closed.
    [Theory(Timeout = Limit)]
    [InlineData("timeout")]
    [InlineData("failure")]
    [InlineData("refused")]
    public async Task Check_TheDriverFailsTheWaitForTheElement_IsALostLoginAsync(string failure)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ProbePage page = ProbePage.Make(waitFor: () => FailedWait(failure));
        (FakeContext context, _) = Context(page);

        Answer? answer = await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct);

        Assert.NotNull(answer);
        Assert.Equal(("login expired: run uicheck login lab", ExitCode.Unavailable), (answer.Line, answer.Code));
        Assert.Equal(LoginProbe.Expired(_profile), answer);
        Assert.Equal((1, 1, true), (page.Waits, page.Closes, page.Fake.IsClosed));
    }

    // The wait for the element fails after it was given up: its failure is observed, so no unobserved task exception
    // reaches the scheduler when its tasks are collected. The control, a failure nobody observes, shows that the
    // collection did report in this process.
    [Fact(Timeout = Limit)]
    public async Task Check_AWaitThatFailsAfterTheBound_LeavesNoUnobservedFailureAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string late = "late-wait-" + Guid.NewGuid().ToString("N");
        string control = "control-" + Guid.NewGuid().ToString("N");
        using UnobservedRecorder recorder = new();

        bool timedOut = await WaitFailsLateAsync(late, ct);
        FaultUnobserved(control);
        await CollectAsync();

        string[] unobserved = recorder.Messages;
        Assert.True(timedOut);
        Assert.Contains(control, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(late, unobserved, StringComparer.Ordinal);
    }

    // The task of a wait for the element that the driver fails at once ("timeout": its own timeout; "failure": a
    // failure of the browser), or the failure itself, thrown as the wait is asked for ("refused").
    private static object FailedWait(string failure)
    {
        return failure switch
        {
            "timeout" => Task.FromException(new TimeoutException("Timeout 1000ms exceeded.")),
            "failure" => Task.FromException(ProbePage.Failure("Target page, context or browser has been closed")),
            "refused" => throw ProbePage.Failure("Target page, context or browser has been closed"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "no such failure"),
        };
    }

    // Runs a probe whose go-to the driver does not answer within the bound, then fails the go-to with the message given.
    // Nothing of it is left referenced when this returns, so its tasks can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<Answer?> GoToFailsLateAsync(string message, CancellationToken cancellationToken)
    {
        HeldCall going = ProbePage.HeldGoTo();
        ProbePage page = ProbePage.Make(goTo: () => going.Task);
        (FakeContext context, _) = Context(page);
        Answer? answer = await LoginProbe.CheckAsync(context.Context, _profile, _wait, cancellationToken);
        going.Fail(ProbePage.Failure(message));
        return answer;
    }

    // Runs a probe whose wait for the element the driver does not answer within the bound, then fails the wait with the
    // message given: true when the probe failed as a timeout. Nothing of it is left referenced when this returns, so its
    // tasks can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<bool> WaitFailsLateAsync(string message, CancellationToken cancellationToken)
    {
        HeldCall waiting = HeldCall.Of<bool>();
        ProbePage page = ProbePage.Make(waitFor: () => waiting.Task);
        (FakeContext context, _) = Context(page);
        bool timedOut = false;
        try
        {
            _ = await LoginProbe.CheckAsync(context.Context, _profile, _wait, cancellationToken);
        }
        catch (TimeoutException)
        {
            timedOut = true;
        }

        waiting.Fail(ProbePage.Failure(message));
        return timedOut;
    }
}
