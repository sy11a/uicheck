using System.Diagnostics;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// The dispose of a host whose run still goes: it stops the run and waits for its way out, 20 s at most, so the run ends
// with exit 0, the socket file and the file of the process number go, and the lock is free for the next host. A run
// never starts on a disposed host.
[Collection("host")]
public sealed class HostDisposeTests
{
    // The time the dispose waits for the way out of the run.
    private static readonly TimeSpan _runEnd = TimeSpan.FromSeconds(20);

    // The time a reply or an outcome that must come has.
    private static readonly TimeSpan _replyLimit = TimeSpan.FromSeconds(20);

    // How long past its bound the dispose may still take on a loaded machine.
    private static readonly TimeSpan _slack = TimeSpan.FromSeconds(20);

    // How early a timer may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The host is disposed while its run goes and nothing stopped it: the dispose stops the run and returns once its way
    // out ended, well within its bound (20 s): the socket file and the file of the process number are gone when it
    // returns, the run ends with exit 0, and the lock is free: the next host on the same state starts and answers.
    [Fact]
    public async Task Dispose_WhileTheRunGoes_StopsTheRunAndWaitsForItsWayOutAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        HostServer server = new(state.Paths, new HostOptions(), Environment.ProcessId);
        Task<HostOutcome> run;
        TimeSpan took;
        bool socketGone;
        bool pidGone;
        try
        {
            run = Task.Run(async () => await server.RunAsync(CancellationToken.None), ct);
            HostReply ping = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
            Assert.Equal(0, ping.Code);

            Stopwatch watch = Stopwatch.StartNew();
            await Task.Run(() => server.Dispose(), ct).WaitAsync(_runEnd + _slack, TimeProvider.System, ct);
            took = watch.Elapsed;
            socketGone = !File.Exists(state.Paths.SocketPath);
            pidGone = !File.Exists(state.Paths.PidPath);
        }
        finally
        {
            server.Dispose();
        }

        HostOutcome outcome = await run.WaitAsync(_replyLimit, TimeProvider.System, ct);
        await using RunningHost next = await RunningHost.StartAsync(state);
        bool nextRuns = !next.Outcome.IsCompleted;

        Assert.True(took < _runEnd, took.ToString());
        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
        Assert.True(socketGone, "the socket file stayed after the dispose");
        Assert.True(pidGone, "the file of the process number stayed after the dispose");
        Assert.True(nextRuns, "the next host did not start: the lock was not free");
    }

    // A host that was disposed runs no more: its run fails at once as disposed.
    [Fact]
    public async Task Run_OnADisposedHost_ThrowsObjectDisposedAsync()
    {
        using TempState state = new();
        HostServer server = new(state.Paths, new HostOptions(), Environment.ProcessId);
        server.Dispose();

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(
            async () => await server.RunAsync(TestContext.Current.CancellationToken));
        Assert.False(File.Exists(state.Paths.SocketPath));
    }

    // A host that ran and was disposed while its run went runs no more.
    [Fact]
    public async Task Run_AfterADisposeThatStoppedTheRun_ThrowsObjectDisposedAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        HostServer server = new(state.Paths, new HostOptions(), Environment.ProcessId);
        try
        {
            Task<HostOutcome> run = Task.Run(async () => await server.RunAsync(CancellationToken.None), ct);
            _ = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
            await Task.Run(() => server.Dispose(), ct).WaitAsync(_runEnd + _slack, TimeProvider.System, ct);
            _ = await run.WaitAsync(_replyLimit, TimeProvider.System, ct);

            _ = await Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.RunAsync(ct));
        }
        finally
        {
            server.Dispose();
        }
    }

    // The way out of the run does not end: the close of the browser holds. The dispose waits for it 20 s, then returns
    // anyway.
    [Fact]
    public async Task Dispose_WhileTheWayOutHangs_ReturnsAfter20sAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        using ClosingBrowser browser = new();
        HostServer server = new(state.Paths, new HostOptions { BrowserFactory = _ => (browser, []) }, Environment.ProcessId);
        TimeSpan took;
        try
        {
            Task<HostOutcome> run = Task.Run(async () => await server.RunAsync(CancellationToken.None), ct);
            _ = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");

            Stopwatch watch = Stopwatch.StartNew();
            await Task.Run(() => server.Dispose(), ct).WaitAsync(_runEnd + _slack, TimeProvider.System, ct);
            took = watch.Elapsed;
            browser.Release();
            _ = await run.WaitAsync(_replyLimit, TimeProvider.System, ct);
        }
        finally
        {
            browser.Release();
            server.Dispose();
        }

        Assert.InRange(took, _runEnd - _tick, _runEnd + _slack);
        Assert.Equal(1, browser.Closes);
    }

    // A command that does not heed the stop holds the queue when the host is disposed: the way out of the run waits for
    // it its limit (3 s), closes its connection and ends in time, and the dispose returns without a failure. The command
    // still runs past the run, so the queue stays with it: once the test frees it, it ends and gives its turn back to the
    // queue without a throw of a queue already let go of, and the host counts no request any more.
    [Fact]
    public async Task Dispose_WhileACommandThatDoesNotHeedTheStopHoldsTheQueue_TheQueueStaysUntilTheCommandEndedAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started, heedStop: false);
        using QueueDisposedWatch watch = new();
        await using ChannelClients clients = new(TimeSpan.FromSeconds(90));
        HostServer server = HoldingServer(state, hold);
        HostOutcome outcome;
        bool commandEnded;
        try
        {
            Task<HostOutcome> run = Task.Run(async () => await server.RunAsync(CancellationToken.None), ct);
            _ = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
            _ = await clients.SendAsync(state.Paths, "hold");
            await started.Task.WaitAsync(_replyLimit, TimeProvider.System, ct);

            await Task.Run(() => server.Dispose(), ct).WaitAsync(_runEnd + _slack, TimeProvider.System, ct);
            outcome = await run.WaitAsync(_replyLimit, TimeProvider.System, ct);

            hold.ReleaseOne();
            commandEnded = SpinWait.SpinUntil(() => server.RequestsTaken is 0, _replyLimit);
        }
        finally
        {
            hold.ReleaseOne();
            server.Dispose();
        }

        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
        Assert.True(commandEnded, "the held command did not end once it was freed");
        Assert.Equal(1, hold.Runs);
        Assert.Equal(0, watch.Count);
    }

    // A second run of the host while the first one goes fails as one run too many; the first one goes on and stops as
    // it would. A run after one that ended starts.
    [Fact]
    public async Task Run_WhileARunGoes_ThrowsInvalidOperation_AndARunAfterItStartsAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        using HostServer server = new(state.Paths, new HostOptions(), Environment.ProcessId);
        using CancellationTokenSource firstStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using CancellationTokenSource thirdStop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        Task<HostOutcome> first = Task.Run(async () => await server.RunAsync(firstStop.Token), ct);
        _ = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await server.RunAsync(ct));
        HostReply stillUp = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
        await firstStop.CancelAsync();
        HostOutcome firstOutcome = await first.WaitAsync(_replyLimit, TimeProvider.System, ct);

        Task<HostOutcome> third = Task.Run(async () => await server.RunAsync(thirdStop.Token), ct);
        HostReply thirdUp = await Wire.AskAsync(state.Paths, "default", 15_000, "ping");
        await thirdStop.CancelAsync();
        HostOutcome thirdOutcome = await third.WaitAsync(_replyLimit, TimeProvider.System, ct);

        Assert.Equal(0, stillUp.Code);
        Assert.Equal((0, string.Empty), (firstOutcome.Code, firstOutcome.Message));
        Assert.Equal(0, thirdUp.Code);
        Assert.Equal((0, string.Empty), (thirdOutcome.Code, thirdOutcome.Message));
        Assert.False(File.Exists(state.Paths.SocketPath));
    }

    // A host whose "hold" command waits until the test frees it; a command waits its turn far longer than the test runs.
    private static HostServer HoldingServer(TempState state, HoldCommand hold)
    {
        HostOptions options = new()
        {
            BusyWait = TimeSpan.FromMinutes(10),
            BrowserFactory = _ => (new NoBrowser(), [hold]),
        };
        return new HostServer(state.Paths, options, Environment.ProcessId);
    }
}
