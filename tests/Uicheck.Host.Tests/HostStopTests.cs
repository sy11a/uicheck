using System.IO.Pipes;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Host.Tests;

// The stop of a host from a command: from the moment a command asks the host to stop, no request begins and no command
// that waits for its turn runs; each client is told "host leaving: run the command again" with exit 3, so it runs its
// command again with the next host.
[Collection("host")]
public sealed class HostStopTests
{
    // The time the raw clients of a test have for their whole exchange.
    private static readonly TimeSpan _clientLimit = TimeSpan.FromSeconds(90);

    // The time a reply or an outcome that must come has.
    private static readonly TimeSpan _replyLimit = TimeSpan.FromSeconds(20);

    // A command asked the host to stop and still runs, so the stop of the host has not begun yet: a ping and a second
    // stop, each on a fresh connection, are told at once that the host leaves, with exit 3, while that command still
    // holds the queue; neither waits for its turn. Once the command answers, the host leaves with exit 0.
    [Fact]
    public async Task Stop_WhileTheStoppingCommandStillRuns_APingAndASecondStopAreToldTheHostLeavesAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        using StoppingCommand stopping = new();
        await using ChannelClients clients = new(_clientLimit);
        HostReply? ping;
        HostReply? secondStop;
        HostReply? first;
        bool left;
        HostOutcome? outcome = null;
        try
        {
            await using RunningHost host = await RunningHost.StartAsync(state, Options(stopping));
            ChannelClient client = await clients.SendAsync(host.Paths, StoppingCommand.CommandName);
            await stopping.Asked.Task.WaitAsync(_replyLimit, TimeProvider.System, ct);

            ping = await Wire.TryAskAsync(host.Paths, "default", 10_000, "ping");
            secondStop = await Wire.TryAskAsync(host.Paths, "default", 10_000, "stop");

            stopping.Release();
            first = (await client.EndWithinAsync(_replyLimit)).Reply;
            left = await host.StopAsync();
            if (left)
            {
                outcome = await host.Outcome;
            }
        }
        finally
        {
            stopping.Release();
        }

        Assert.NotNull(ping);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (ping.Line, ping.Code));
        Assert.NotNull(secondStop);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (secondStop.Line, secondStop.Code));
        Assert.NotNull(first);
        Assert.Equal(("stopping", (int)ExitCode.Ok), (first.Line, first.Code));
        Assert.True(left, "the host did not leave in time");
        Assert.NotNull(outcome);
        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
    }

    // A stop waits for its turn behind a running command, and another command waits behind the stop. Once the running
    // command is freed the stop runs and answers; the command behind it gets its turn and is told that the host leaves,
    // exit 3, without running, even when the test frees one more turn of it.
    [Fact]
    public async Task Stop_QueuedBehindARunningCommand_TheCommandQueuedAfterItIsToldTheHostLeavesAndDoesNotRunAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started);
        await using ChannelClients clients = new(_clientLimit);
        (bool Ended, HostReply? Reply) held;
        (bool Ended, HostReply? Reply) stopped;
        (bool Ended, HostReply? Reply) behind;
        bool left;
        try
        {
            await using RunningHost host = await RunningHost.StartAsync(state, Options(hold));
            ChannelClient running = await clients.SendAsync(host.Paths, "hold");
            await started.Task.WaitAsync(_replyLimit, TimeProvider.System, ct);
            ChannelClient stop = await clients.SendAsync(host.Paths, "stop");
            await host.WaitTakenAsync(2, _replyLimit);
            ChannelClient after = await clients.SendAsync(host.Paths, "hold");
            await host.WaitTakenAsync(3, _replyLimit);

            hold.ReleaseOne();
            held = await running.EndWithinAsync(_replyLimit);
            stopped = await stop.EndWithinAsync(_replyLimit);

            // A command behind the stop that ran would take this turn and answer "held".
            hold.ReleaseOne();
            behind = await after.EndWithinAsync(_replyLimit);
            left = await host.StopAsync();
        }
        finally
        {
            hold.ReleaseOne();
        }

        Assert.NotNull(held.Reply);
        Assert.Equal(("held", (int)ExitCode.Ok), (held.Reply.Line, held.Reply.Code));
        Assert.NotNull(stopped.Reply);
        Assert.Equal(("stopped", (int)ExitCode.Ok), (stopped.Reply.Line, stopped.Reply.Code));
        Assert.True(behind.Ended, "the command behind the stop was not answered");
        Assert.NotNull(behind.Reply);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (behind.Reply.Line, behind.Reply.Code));
        Assert.Equal(1, hold.Runs);
        Assert.True(left, "the host did not leave in time");
    }

    // A command asks the host to stop, and its client goes away before the answer: the answer cannot be written. The
    // host still leaves, with exit 0, within a bound far below its idle timeout (30 min), so the stop and not the idle
    // timer ends it. The run of the host is not stopped from outside: only the stop command ends it.
    [Fact]
    public async Task Stop_WhoseClientWentAwayBeforeTheAnswer_TheHostStillLeavesAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TempState state = new();
        using StoppingCommand stopping = new();
        HostOutcome outcome;
        try
        {
            await using RunningHost host = await RunningHost.StartAsync(state, Options(stopping));
            await using (NamedPipeClientStream pipe = new(".", host.Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await pipe.ConnectAsync(10_000, ct);
                await HostProtocol.WriteFrameAsync(pipe, HostProtocol.EncodeRequest(StoppingCommand.CommandName, [], "default"), ct);
                await stopping.Asked.Task.WaitAsync(_replyLimit, TimeProvider.System, ct);
            }

            // The client is gone: the answer of the stop goes to a closed connection.
            stopping.Release();
            outcome = await host.Outcome.WaitAsync(_replyLimit, TimeProvider.System, ct);
        }
        finally
        {
            stopping.Release();
        }

        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
    }

    // The options of a host that knows the command of the test; a command waits its turn far longer than any of these
    // tests runs, so the queue never answers busy, and the host leaves on its idle timer only after 30 min.
    private static HostOptions Options(IHostCommand command)
    {
        return new HostOptions
        {
            BusyWait = TimeSpan.FromMinutes(10),
            IdleTimeout = TimeSpan.FromMinutes(30),
            BrowserFactory = _ => (new NoBrowser(), [command]),
        };
    }

    // A command that asks the host to stop and then holds the queue, the stop of the host unheeded, until the test
    // releases it; it answers "stopping". Asked is done once it asked for the stop.
    private sealed class StoppingCommand : IHostCommand, IDisposable
    {
        public const string CommandName = "stop-and-hold";

        private readonly SemaphoreSlim _released = new(0);

        public string Name => CommandName;

        // Done once the command asked the host to stop.
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _ = _released.Release();

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            session.Context.RequestStop();
            _ = Asked.TrySetResult();
            await _released.WaitAsync(CancellationToken.None);
            return new Answer("stopping", ExitCode.Ok);
        }

        public void Dispose() => _released.Dispose();
    }
}
