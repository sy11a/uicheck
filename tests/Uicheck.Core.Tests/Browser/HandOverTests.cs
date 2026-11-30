using System.Runtime.CompilerServices;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The hand-over of a resource between its maker (Claim) and a waiter that may stop waiting (Abandon): exactly one of
// the two owns it. The waiter owns it when the claim came first, the maker when the abandon came first; both calls
// then tell the same owner.
public sealed class HandOverTests
{
    [Fact]
    public void Claim_NobodyAbandoned_TheWaiterTakesIt()
    {
        HandOver handOver = new();

        Assert.True(handOver.Claim());
    }

    [Fact]
    public void Abandon_NothingClaimedYet_TheWaiterOwnsNothing()
    {
        HandOver handOver = new();

        Assert.False(handOver.Abandon());
    }

    [Fact]
    public void Abandon_AfterAClaim_TheWaiterOwnsItAndLetsItGo()
    {
        HandOver handOver = new();
        Assert.True(handOver.Claim());

        Assert.True(handOver.Abandon());
    }

    [Fact]
    public void Claim_AfterAnAbandon_TheMakerLetsItGo()
    {
        HandOver handOver = new();
        Assert.False(handOver.Abandon());

        Assert.False(handOver.Claim());
    }

    [Fact]
    public void Abandon_Twice_StaysAbandonedAndAClaimAfterStillFails()
    {
        HandOver handOver = new();

        Assert.False(handOver.Abandon());
        Assert.False(handOver.Abandon());
        Assert.False(handOver.Claim());
    }

    [Fact]
    public void Abandon_TwiceAfterAClaim_TheWaiterStillOwnsIt()
    {
        HandOver handOver = new();
        Assert.True(handOver.Claim());

        Assert.True(handOver.Abandon());
        Assert.True(handOver.Abandon());
    }

    // The two calls race from two threads, in either order: whichever came first, both tell the same owner, so the
    // resource is never owned by both and never by none. The assertion holds for every interleaving.
    [Fact]
    public async Task ClaimAndAbandon_Racing_AlwaysAgreeOnTheOwnerAsync()
    {
        for (int round = 0; round < 2000; round++)
        {
            HandOver handOver = new();
            using Barrier start = new(2);
            Task<bool> claim = Task.Run(
                () =>
                {
                    start.SignalAndWait(TestContext.Current.CancellationToken);
                    return handOver.Claim();
                },
                TestContext.Current.CancellationToken);
            Task<bool> abandon = Task.Run(
                () =>
                {
                    start.SignalAndWait(TestContext.Current.CancellationToken);
                    return handOver.Abandon();
                },
                TestContext.Current.CancellationToken);

            bool[] owned = await Task.WhenAll(claim, abandon);

            Assert.Equal(owned[0], owned[1]);
        }
    }

    [Fact]
    public void Observe_Null_Throws() => _ = Assert.Throws<ArgumentNullException>(() => HandOver.Observe(null!));

    [Fact]
    public void Observe_TaskThatSucceedsOrIsCancelled_ThrowsNothing()
    {
        TaskCompletionSource done = new();
        TaskCompletionSource cancelled = new();

        HandOver.Observe(done.Task);
        HandOver.Observe(cancelled.Task);
        done.SetResult();
        cancelled.SetCanceled(TestContext.Current.CancellationToken);
        HandOver.Observe(Task.CompletedTask);

        Assert.True(done.Task.IsCompletedSuccessfully);
        Assert.True(cancelled.Task.IsCanceled);
    }

    // A faulted task that nobody awaits is reported as unobserved when it is collected; an observed one is not. The
    // control (the same fault without Observe) shows that the collection did report in this process.
    [Fact]
    public void Observe_FaultedTask_ItsFailureIsReadSoItIsNeverUnobserved()
    {
        string observed = "observed-" + Guid.NewGuid().ToString("N");
        string control = "control-" + Guid.NewGuid().ToString("N");
        string[] unobserved;
        using (UnobservedRecorder recorder = new())
        {
            FaultLater(observed, observe: true);
            FaultLater(control, observe: false);
            FaultBefore(observed + "-before");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            unobserved = recorder.Messages;
        }

        Assert.Contains(control, unobserved, StringComparer.Ordinal);
        Assert.DoesNotContain(unobserved, message => message.StartsWith(observed, StringComparison.Ordinal));
    }

    // The messages of the failures the collector reports as unobserved while it is subscribed.
    private sealed class UnobservedRecorder : IDisposable
    {
        private readonly List<string> _messages = [];
        private readonly EventHandler<UnobservedTaskExceptionEventArgs> _handler;

        public UnobservedRecorder()
        {
            _handler = (_, args) =>
            {
                lock (_messages)
                {
                    _messages.AddRange(args.Exception.InnerExceptions.Select(inner => inner.Message));
                }
            };
            TaskScheduler.UnobservedTaskException += _handler;
        }

        public string[] Messages
        {
            get
            {
                lock (_messages)
                {
                    return [.. _messages];
                }
            }
        }

        public void Dispose() => TaskScheduler.UnobservedTaskException -= _handler;
    }

    // A task observed while it runs, then faulted; nothing keeps it alive after this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FaultLater(string message, bool observe)
    {
        TaskCompletionSource source = new();
        if (observe)
        {
            HandOver.Observe(source.Task);
        }

        source.SetException(new InvalidOperationException(message));
    }

    // A task that faulted before it was observed; nothing keeps it alive after this method.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FaultBefore(string message) =>
        HandOver.Observe(Task.FromException(new InvalidOperationException(message)));
}
