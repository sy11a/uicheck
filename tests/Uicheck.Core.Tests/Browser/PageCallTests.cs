using System.Runtime.CompilerServices;
using Uicheck.Core.Browser;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The bound of a call into the page: the answer of a call that ends in time passes through, a call past the bound is a
// timeout and a stop of the command a cancellation, a bound below zero counts as zero and the infinite one waits as long
// as the call. A call left on the timeout or the stop goes on alone, and its later failure is read, so it is never
// reported as unobserved. A call whose answer must be let go (BoundOwnedAsync) gives an answer that comes in time to the
// caller untouched, and lets go of an answer that comes after the wait stopped.
public sealed class PageCallTests
{
    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 10_000;

    // A short bound the test waits past: the one wait of these tests on the clock of the bound itself.
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(100);

    // A bound no call of these tests reaches.
    private static readonly TimeSpan _long = TimeSpan.FromMinutes(5);

    [Fact]
    public void Bound_IsTenSeconds() => Assert.Equal(TimeSpan.FromSeconds(10), PageCall.Bound);

    [Fact]
    public async Task BoundAsync_NoCall_ThrowsAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        _ = await Assert.ThrowsAsync<ArgumentNullException>(async () => await PageCall.BoundAsync<int>(null!, _long, ct));
        _ = await Assert.ThrowsAsync<ArgumentNullException>(async () => await PageCall.BoundAsync(null!, _long, ct));
    }

    [Fact(Timeout = Limit)]
    public async Task BoundAsync_ACallThatAnswersInTime_GivesItsAnswerAsync()
    {
        TaskCompletionSource<string> call = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<string> bounded = PageCall.BoundAsync(call.Task, _long, TestContext.Current.CancellationToken);
        Assert.False(bounded.IsCompleted);
        call.SetResult("answer");

        Assert.Equal("answer", await bounded);
    }

    [Fact(Timeout = Limit)]
    public async Task BoundAsync_ACallWithoutAnswerThatEndsInTime_EndsAsync()
    {
        TaskCompletionSource call = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task bounded = PageCall.BoundAsync(call.Task, _long, TestContext.Current.CancellationToken);
        Assert.False(bounded.IsCompleted);
        call.SetResult();
        await bounded;

        Assert.True(bounded.IsCompletedSuccessfully);
    }

    // A call that fails within the bound throws its own failure: the bound turns nothing else into a timeout.
    [Fact(Timeout = Limit)]
    public async Task BoundAsync_ACallThatFailsInTime_ThrowsItsOwnFailureAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TaskCompletionSource<int> call = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource plain = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> bounded = PageCall.BoundAsync(call.Task, _long, ct);
        Task boundedPlain = PageCall.BoundAsync(plain.Task, _long, ct);
        call.SetException(new InvalidOperationException("own"));
        plain.SetException(new InvalidOperationException("own plain"));

        Assert.Equal("own", Assert.IsType<InvalidOperationException>(await FailureAsync(bounded)).Message);
        Assert.Equal("own plain", Assert.IsType<InvalidOperationException>(await FailureAsync(boundedPlain)).Message);
    }

    // A call that does not end within the bound is a timeout, and it goes on alone.
    [Fact(Timeout = Limit)]
    public async Task BoundAsync_ACallThatDoesNotEndInTime_IsATimeoutAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TaskCompletionSource<int> call = new();
        TaskCompletionSource plain = new();

        Task<int> bounded = PageCall.BoundAsync(call.Task, _short, ct);
        Task boundedPlain = PageCall.BoundAsync(plain.Task, _short, ct);

        _ = Assert.IsType<TimeoutException>(await FailureAsync(bounded));
        _ = Assert.IsType<TimeoutException>(await FailureAsync(boundedPlain));
        Assert.False(call.Task.IsCompleted);
        Assert.False(plain.Task.IsCompleted);
    }

    // The stop of the command ends the wait as a cancellation, long before the bound.
    [Fact(Timeout = Limit)]
    public async Task BoundAsync_TheCommandStops_IsACancellationAsync()
    {
        TaskCompletionSource<int> call = new();
        TaskCompletionSource plain = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<int> bounded = PageCall.BoundAsync(call.Task, _long, stop.Token);
        Task boundedPlain = PageCall.BoundAsync(plain.Task, _long, stop.Token);
        Assert.False(bounded.IsCompleted);
        await stop.CancelAsync();

        _ = Assert.IsType<OperationCanceledException>(await FailureAsync(bounded));
        _ = Assert.IsType<OperationCanceledException>(await FailureAsync(boundedPlain));
        Assert.False(call.Task.IsCompleted);
        Assert.False(plain.Task.IsCompleted);
    }

    // A bound below zero counts as zero: a call that has not ended is a timeout, never a refused bound. The bound of
    // -1 ms is the infinite one, so the values here are below it and above it.
    [Theory(Timeout = Limit)]
    [InlineData(-2)]
    [InlineData(-5000)]
    [InlineData(long.MinValue / TimeSpan.TicksPerMillisecond)]
    public async Task BoundAsync_ABoundBelowZero_IsATimeoutAsync(long milliseconds)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TaskCompletionSource<int> call = new();
        TaskCompletionSource plain = new();
        TimeSpan bound = TimeSpan.FromMilliseconds(milliseconds);

        Task<int> bounded = PageCall.BoundAsync(call.Task, bound, ct);
        Task boundedPlain = PageCall.BoundAsync(plain.Task, bound, ct);

        _ = Assert.IsType<TimeoutException>(await FailureAsync(bounded));
        _ = Assert.IsType<TimeoutException>(await FailureAsync(boundedPlain));
    }

    // A call that ended already gives its answer whatever the bound.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(-5000)]
    public async Task BoundAsync_ACallThatEndedAlready_GivesItsAnswerAtAnyBoundAsync(long milliseconds)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TimeSpan bound = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Equal(3, await PageCall.BoundAsync(Task.FromResult(3), bound, ct));
        await PageCall.BoundAsync(Task.CompletedTask, bound, ct);
    }

    // The infinite bound waits as long as the call.
    [Fact(Timeout = Limit)]
    public async Task BoundAsync_TheInfiniteBound_WaitsForTheCallAsync()
    {
        TaskCompletionSource<int> call = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> bounded = PageCall.BoundAsync(call.Task, Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken);
        Assert.False(bounded.IsCompleted);
        call.SetResult(5);

        Assert.Equal(5, await bounded);
    }

    // A call left on the timeout or the stop that fails afterwards is never reported as unobserved. The control (the
    // same call left by the wait of the task itself, without the bound) shows that the collection did report in this
    // process.
    [Fact(Timeout = Limit)]
    public async Task BoundAsync_ACallThatFailsAfterItWasLeft_IsNeverUnobservedAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        string timedOut = "timed-out-" + id;
        string timedOutPlain = "timed-out-plain-" + id;
        string stopped = "stopped-" + id;
        string control = "control-" + id;
        string[] unobserved;
        using (UnobservedRecorder recorder = new())
        {
            await LeaveThenFailAsync(timedOut, Leaving.Bound, ct);
            await LeavePlainThenFailAsync(timedOutPlain, ct);
            await LeaveThenFailAsync(stopped, Leaving.Stop, ct);
            await LeaveThenFailAsync(control, Leaving.OwnWait, ct);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            unobserved = recorder.Messages;
        }

        Assert.Contains(control, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(timedOut, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(timedOutPlain, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(stopped, unobserved, StringComparer.Ordinal);
    }

    [Fact]
    public async Task BoundOwnedAsync_NoCall_ThrowsAsync()
    {
        _ = await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await PageCall.BoundOwnedAsync<Owned>(null!, _long, TestContext.Current.CancellationToken));
    }

    // An answer that comes in time is the caller's: it is given back and not let go.
    [Fact(Timeout = Limit)]
    public async Task BoundOwnedAsync_AnAnswerInTime_IsGivenBackAndNotLetGoAsync()
    {
        TaskCompletionSource<Owned> call = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Owned owned = new();

        Task<Owned> bounded = PageCall.BoundOwnedAsync(call.Task, _long, TestContext.Current.CancellationToken);
        Assert.False(bounded.IsCompleted);
        call.SetResult(owned);

        Assert.Same(owned, await bounded);
        Assert.False(owned.IsDisposed);
    }

    // An answer there before the wait is given back at any bound, and not let go.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(-5000)]
    public async Task BoundOwnedAsync_AnAnswerThatCameAlready_IsGivenBackAtAnyBoundAsync(long milliseconds)
    {
        await using Owned owned = new();

        Owned given = await PageCall.BoundOwnedAsync(Task.FromResult(owned), TimeSpan.FromMilliseconds(milliseconds), TestContext.Current.CancellationToken);

        Assert.Same(owned, given);
        Assert.False(owned.IsDisposed);
    }

    // An answer that comes after the wait ran out, or after the stop, is let go when it comes: nobody holds it any more.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundOwnedAsync_AnAnswerAfterTheWaitStopped_IsLetGoAsync(bool stopped)
    {
        TaskCompletionSource<Owned> call = new();
        await using Owned owned = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<Owned> bounded = PageCall.BoundOwnedAsync(call.Task, stopped ? _long : _short, stop.Token);
        if (stopped)
        {
            await stop.CancelAsync();
        }

        Exception? left = await FailureAsync(bounded);
        Assert.True(left is TimeoutException or OperationCanceledException, left?.GetType().Name ?? "no failure");
        Assert.False(owned.IsDisposed);
        call.SetResult(owned);

        Assert.True(SpinWait.SpinUntil(() => owned.IsDisposed, Limit / 2), "the late answer was never let go");
        Assert.Equal(1, owned.Disposals);
    }

    // A call left on the timeout or the stop that fails afterwards is never reported as unobserved; the control (the
    // same call left by the wait of the task itself) is.
    [Fact(Timeout = Limit)]
    public async Task BoundOwnedAsync_ACallThatFailsAfterItWasLeft_IsNeverUnobservedAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        string timedOut = "owned-timed-out-" + id;
        string stopped = "owned-stopped-" + id;
        string control = "owned-control-" + id;
        string[] unobserved;
        using (UnobservedRecorder recorder = new())
        {
            await LeaveOwnedThenFailAsync(timedOut, Leaving.Bound, ct);
            await LeaveOwnedThenFailAsync(stopped, Leaving.Stop, ct);
            await LeaveOwnedThenFailAsync(control, Leaving.OwnWait, ct);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            unobserved = recorder.Messages;
        }

        Assert.Contains(control, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(timedOut, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(stopped, unobserved, StringComparer.Ordinal);
    }

    // The same as LeaveThenFailAsync for a call whose answer must be let go.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task LeaveOwnedThenFailAsync(string message, Leaving leaving, CancellationToken cancellationToken)
    {
        TaskCompletionSource<Owned> call = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<Owned> wait = leaving switch
        {
            Leaving.Stop => PageCall.BoundOwnedAsync(call.Task, Timeout.InfiniteTimeSpan, stop.Token),
            Leaving.OwnWait => call.Task.WaitAsync(TimeSpan.Zero, new FrozenClock(), cancellationToken),
            _ => PageCall.BoundOwnedAsync(call.Task, TimeSpan.Zero, cancellationToken),
        };
        if (leaving is Leaving.Stop)
        {
            await stop.CancelAsync();
        }

        Exception? left = await FailureAsync(wait);
        Assert.True(left is TimeoutException or OperationCanceledException, left?.GetType().Name ?? "no failure");
        call.SetException(new InvalidOperationException(message));
    }

    // The failure a wait ended with, once it ended: a cancellation as one; null when it ended well.
    private static async Task<Exception?> FailureAsync(Task wait)
    {
        Task<Exception?> failure = wait.ContinueWith(
            ended => ended.IsCanceled ? new OperationCanceledException() : ended.Exception?.InnerException,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        Exception? exception = await failure;
        Assert.True(wait.IsCompleted);
        return exception;
    }

    // A call left past the bound, on the stop, or (the control) by a wait of the task itself without the bound, then
    // faulted; nothing keeps it alive after this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task LeaveThenFailAsync(string message, Leaving leaving, CancellationToken cancellationToken)
    {
        TaskCompletionSource<int> call = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<int> wait = leaving switch
        {
            Leaving.Stop => PageCall.BoundAsync(call.Task, Timeout.InfiniteTimeSpan, stop.Token),
            Leaving.OwnWait => call.Task.WaitAsync(TimeSpan.Zero, new FrozenClock(), cancellationToken),
            _ => PageCall.BoundAsync(call.Task, TimeSpan.Zero, cancellationToken),
        };
        if (leaving is Leaving.Stop)
        {
            await stop.CancelAsync();
        }

        Exception? left = await FailureAsync(wait);
        Assert.True(left is TimeoutException or OperationCanceledException, left?.GetType().Name ?? "no failure");
        call.SetException(new InvalidOperationException(message));
    }

    // The same for a call without an answer, left past the bound.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task LeavePlainThenFailAsync(string message, CancellationToken cancellationToken)
    {
        TaskCompletionSource call = new();
        Task wait = PageCall.BoundAsync(call.Task, TimeSpan.Zero, cancellationToken);
        _ = Assert.IsType<TimeoutException>(await FailureAsync(wait));
        call.SetException(new InvalidOperationException(message));
    }

    // An answer that must be let go: it counts how often it was.
    private sealed class Owned : IAsyncDisposable
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        public bool IsDisposed => Disposals > 0;

        public ValueTask DisposeAsync()
        {
            _ = Interlocked.Increment(ref _disposals);
            return ValueTask.CompletedTask;
        }
    }

    // How a call is left: past its bound, on the stop of the command, or by a wait of its own without the bound.
    private enum Leaving
    {
        Bound,
        Stop,
        OwnWait,
    }
}
