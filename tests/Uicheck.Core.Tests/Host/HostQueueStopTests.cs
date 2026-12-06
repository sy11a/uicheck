using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Park;
using Xunit;

namespace Uicheck.Core.Tests.Host;

// The queue and the context of a host once the host stops: a command whose turn comes after the stop does not run, and
// no request begins after a stop.
public sealed class HostQueueStopTests : IDisposable
{
    private static readonly Answer _ok = new("ok", ExitCode.Ok);

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    // The host stops (the token of the waiter is cancelled) while another command holds the queue, and that command
    // gives its turn back right after: the stop always comes before the turn. The cancel tells the wait of the waiter on
    // the pool, so the waiter either sees the stop while it still waits (its wait is cancelled) or, mostly, gets the
    // turn with the stop already there; it answers the line of a host that leaves, with exit 3. Either way the action of
    // the waiter never runs, and the queue is free afterwards: the next command takes its turn at once.
    [Fact]
    public async Task RunAsync_TheTurnComesAfterTheStop_DoesNotRunTheAction_AndFreesTheQueueAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HostQueue queue = new(Timeout.InfiniteTimeSpan, new FixedTimeProvider());
        using CancellationTokenSource stop = new();
        TaskCompletionSource<Answer> go = new();
        int ran = 0;

        // The holder takes the queue at once and holds it until go completes.
        Task<Answer> holder = queue.RunAsync("holder", async () => await go.Task.WaitAsync(ct), CancellationToken.None);

        // The waiter is in the queue when the call returns: the queue is taken.
        Task<Answer> waiter = queue.RunAsync(
            "waiter",
            () =>
            {
                _ = Interlocked.Increment(ref ran);
                return Task.FromResult(_ok);
            },
            stop.Token);

        // The token tells the stop at once; its callbacks, the end of the wait among them, run later on the pool.
        Task cancelling = stop.CancelAsync();
        go.SetResult(_ok);
        await cancelling;
        Answer held = await holder;
        Answer? answer = null;
        bool cancelled = false;
        try
        {
            answer = await waiter;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Task<Answer> next = queue.RunAsync("next", () => Task.FromResult(_ok), CancellationToken.None);

        TestContext.Current.TestOutputHelper?.WriteLine(cancelled ? "the wait was cancelled" : "the turn came");
        Assert.Equal(_ok, held);
        Assert.Equal(0, ran);
        Assert.True(cancelled || answer == new Answer(HostProtocol.Leaving, ExitCode.Unavailable), answer?.Line);
        Assert.True(next.IsCompletedSuccessfully, "the queue was not free after the waiter");
        Assert.Equal(_ok, await next);
    }

    // A stop closes the door to new requests, as an idle leave does: no request begins after it.
    [Fact]
    public void BeginRequest_AfterAStop_IsRefused()
    {
        HostContext context = new(new HostPaths(_temp.Path, "lab"), new HostOptions(), processId: 1, new FixedTimeProvider());
        bool before = context.BeginRequest();
        context.EndRequest();

        context.RequestStop();

        Assert.True(before);
        Assert.True(context.StopRequested);
        Assert.False(context.BeginRequest());
    }
}
