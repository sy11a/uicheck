using System.Diagnostics;
using System.Runtime.CompilerServices;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The calls of the probe of the login that a driver may never answer, on a fake context: a close of the probe page that
// never ends is given up after 3 s and the answer of the probe stands; a page that is not made within 10 s fails the
// probe as a timeout, and the page that comes after it is let go, by the probe or by the caller that asked for its
// making; a stop of the command ends the wait for the making at once; a look at the element of the probe that never
// answers is given up after 10 s. A go-to or a wait for the element of the probe that the driver never answers is given
// up after the timeout of the probe and the margin of the driver (5 s): the go-to as a site timeout, the wait as a
// timeout of the probe, never as a lost login; only the driver's own failure of the wait is a lost login. A stop ends
// the go-to, the wait and the close of the probe page at once, and goes up; a call given up that fails later leaves no
// unobserved failure. The bounds run on the system clock, so each test waits its bound for real.
public sealed class LoginProbeBoundTests
{
    private const string Base = "http://h.example/";

    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 60_000;

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the probe waits for its page and its element.
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(1);

    // The time after which a test stops the command, while the making is held.
    private static readonly TimeSpan _stopAfter = TimeSpan.FromMilliseconds(300);

    // How long after the stop the probe may still take: well below the bound of the making (10 s) it would wait out
    // if the stop did not end the wait.
    private static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(8);

    // The time the probe waits for its element in a test that stops a go-to or a wait: its bound (15 s with the margin)
    // lies well past the stop and its slack.
    private static readonly TimeSpan _longWait = TimeSpan.FromSeconds(10);

    // How long after the stop the probe may still take when it stops the close of its page: below the bound of the
    // close (3 s) it would wait out if the stop did not end the wait.
    private static readonly TimeSpan _closeStopSlack = TimeSpan.FromSeconds(2.5);

    // How early a timer of a stop or of a wait may fire as the stopwatch reads it: a timer counts the coarse tick of the
    // system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The time a go-to or a wait for the element the driver never answers is waited for: the timeout of the probe and
    // the margin of the driver.
    private static TimeSpan Bound => _wait + LoginCall.Margin;

    // A fake context whose making of a page ends with the page given, or goes on until the test ends it.
    private static (FakeContext Context, FakeMaking Making) Context(ProbePage? page)
    {
        FakeContext context = FakeContext.Make();
        FakeMaking making = new();
        context.NewPage = making;
        if (page is not null)
        {
            making.Complete(page.Fake);
        }

        return (context, making);
    }

    // Waits a while of the system clock, as a timer of the token source counts it.
    private static async Task PauseAsync(TimeSpan time)
    {
        using CancellationTokenSource timer = new(time);
        TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (timer.Token.Register(() => over.TrySetResult()))
        {
            await over.Task;
        }
    }

    // ---- the close of the probe page ----

    // The site does not answer in time, and the close of the probe page never ends: the site timeout with the origin,
    // once the close was given up (3 s).
    [Fact(Timeout = Limit)]
    public async Task Check_TheSiteTimesOutAndTheCloseNeverEnds_IsTheSiteTimeoutOnceTheCloseIsGivenUpAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ProbePage page = ProbePage.Make(timedOut: true, closeNeverEnds: true);
        (FakeContext context, _) = Context(page);
        Stopwatch watch = Stopwatch.StartNew();

        Answer? answer = await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct);

        TimeSpan took = watch.Elapsed;
        Assert.NotNull(answer);
        Assert.Equal(("site timeout: http://h.example", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal(1, page.Closes);
        Assert.InRange(took, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(23));
    }

    // The login is alive, and the close of the probe page never ends: alive (no answer), once the close was given up.
    [Fact(Timeout = Limit)]
    public async Task Check_TheLoginIsAliveAndTheCloseNeverEnds_IsAliveOnceTheCloseIsGivenUpAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ProbePage page = ProbePage.Make(closeNeverEnds: true);
        (FakeContext context, _) = Context(page);
        Stopwatch watch = Stopwatch.StartNew();

        Answer? answer = await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct);

        TimeSpan took = watch.Elapsed;
        Assert.Null(answer);
        Assert.Equal(1, page.Closes);
        Assert.InRange(took, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(23));
    }

    // ---- the making of the probe page ----

    // The page is not made within 10 s, and the caller follows no pages: a timeout; the page that comes after it is
    // never given to the caller, and the probe lets it go (it is never closed as a page of the probe).
    [Fact(Timeout = Limit)]
    public async Task Check_ThePageIsNotMadeInTime_IsATimeoutAndTheLatePageIsLetGoAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (FakeContext context, FakeMaking making) = Context(page: null);
        int given = 0;
        Stopwatch watch = Stopwatch.StartNew();

        _ = await Assert.ThrowsAsync<TimeoutException>(
            async () => await LoginProbe.CheckAsync(context.Context, _profile, _wait, ct, _ => Interlocked.Increment(ref given)));

        TimeSpan took = watch.Elapsed;
        ProbePage late = ProbePage.Make();
        making.Complete(late.Fake);
        await late.LetGo.Task.WaitAsync(ct);
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
        Assert.Equal((1, 0, 0), (late.Disposes, late.Closes, Volatile.Read(ref given)));
    }

    // The page is not made within 10 s, and the caller follows the pages of the context: a timeout, the caller gets
    // the making itself, once, and the probe leaves the page that comes after it to the caller.
    [Fact(Timeout = Limit)]
    public async Task Check_ThePageIsNotMadeInTime_TheCallerGetsTheMakingAndThePageIsLeftToItAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (FakeContext context, FakeMaking making) = Context(page: null);
        Task? abandoned = null;
        int calls = 0;
        Stopwatch watch = Stopwatch.StartNew();

        _ = await Assert.ThrowsAsync<TimeoutException>(
            async () => await LoginProbe.CheckAsync(
                context.Context,
                _profile,
                _wait,
                made: null,
                stopped =>
                {
                    _ = Interlocked.Increment(ref calls);
                    abandoned = stopped;
                },
                ct));

        TimeSpan took = watch.Elapsed;
        ProbePage late = ProbePage.Make();
        making.Complete(late.Fake);
        await abandoned!.WaitAsync(ct);
        // The probe keeps no wait of its own on the making: a let-go of it would come at once.
        await PauseAsync(TimeSpan.FromMilliseconds(300));
        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
        Assert.Same(making.Task, abandoned);
        Assert.Equal((1, 0, 0), (Volatile.Read(ref calls), late.Disposes, late.Closes));
    }

    // The command stops while the page is being made: the wait ends at once with the stop, and the page that comes
    // after it is let go. The stop is armed once the making was asked for, so it always falls inside the wait.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileThePageIsMade_EndsAtOnceAndTheLatePageIsLetGoAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (FakeContext context, FakeMaking making) = Context(page: null);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stopwatch watch = new();
        making.Asked = () =>
        {
            watch.Start();
            stop.CancelAfter(_stopAfter);
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await LoginProbe.CheckAsync(context.Context, _profile, _wait, stop.Token));

        TimeSpan took = watch.Elapsed;
        // A probe that never asked for the making fails here instead of waiting for a let-go that never comes.
        Assert.Equal(1, making.Asks);
        ProbePage late = ProbePage.Make();
        making.Complete(late.Fake);
        await late.LetGo.Task.WaitAsync(ct);
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _stopSlack);
        Assert.Equal((1, 0), (late.Disposes, late.Closes));
    }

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

    // ---- the close of the probe page, stopped ----

    // The go-to and the wait come, and the command stops while the close of the probe page never ends: the stop goes up
    // (the probe answers nothing), at once, without waiting out the bound of the close. The close that fails later
    // leaves no unobserved failure.
    [Fact(Timeout = Limit)]
    public async Task Check_StoppedWhileTheCloseNeverEnds_TheStopGoesUpAndLeavesNoUnobservedFailureAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string late = "late-close-" + Guid.NewGuid().ToString("N");
        string control = "control-" + Guid.NewGuid().ToString("N");
        using UnobservedRecorder recorder = new();

        (bool stopped, TimeSpan took, int closes) = await StopWhileTheCloseHangsAsync(late, ct);
        FaultUnobserved(control);
        await CollectAsync();

        string[] unobserved = recorder.Messages;
        Assert.True(stopped);
        Assert.Equal(1, closes);
        Assert.InRange(took, _stopAfter - _tick, _stopAfter + _closeStopSlack);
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

    // Runs a probe whose go-to and wait come and whose close never ends, stops it once the close was asked for, then
    // fails the close with the message given: whether the stop went up, the time from the close to the end of the
    // probe, and the closes. Nothing of it is left referenced when this returns, so its tasks can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(bool Stopped, TimeSpan Took, int Closes)> StopWhileTheCloseHangsAsync(
        string message,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        HeldCall closing = HeldCall.Of<bool>();
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(close: () =>
        {
            watch.Start();
            stop.CancelAfter(_stopAfter);
            return closing.Task;
        });
        (FakeContext context, _) = Context(page);
        bool stopped = false;
        try
        {
            _ = await LoginProbe.CheckAsync(context.Context, _profile, _wait, stop.Token);
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }

        TimeSpan took = watch.Elapsed;
        closing.Fail(ProbePage.Failure(message));
        return (stopped, took, page.Closes);
    }

    // A failed task nobody observes. Nothing keeps it alive after this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FaultUnobserved(string message)
    {
        TaskCompletionSource source = new();
        source.SetException(new InvalidOperationException(message));
    }

    // Collects what has ended and runs the finalizers, which raise the event for a failed task nobody observed; the
    // continuations that observe a failure run on the pool just after it, so each round yields first.
    private static async Task CollectAsync()
    {
        for (int round = 0; round < 10; round++)
        {
            await Task.Yield();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
