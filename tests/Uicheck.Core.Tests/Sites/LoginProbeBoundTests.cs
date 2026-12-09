using System.Diagnostics;
using System.Runtime.CompilerServices;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Browser;
using Xunit;
using static Uicheck.Core.Tests.Sites.LoginProbeBoundKit;

namespace Uicheck.Core.Tests.Sites;

// The bounds of the probe of the login around the making and the close of its page, on a fake context: a close of the
// probe page that never ends is given up after 3 s and the answer of the probe stands; a page that is not made within
// 10 s fails the probe as a timeout, and the page that comes after it is let go, by the probe or by the caller that
// asked for its making; a stop of the command ends the wait for the making and the close of the probe page at once, and
// goes up; a close given up that fails later leaves no unobserved failure. The bounds run on the system clock, so each
// test waits its bound for real. The calls of the probe into the driver have their bounds in LoginProbeCallBoundTests.
public sealed class LoginProbeBoundTests
{
    // How long after the stop the probe may still take when it stops the close of its page: below the bound of the
    // close (3 s) it would wait out if the stop did not end the wait.
    private static readonly TimeSpan _closeStopSlack = TimeSpan.FromSeconds(2.5);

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
}
