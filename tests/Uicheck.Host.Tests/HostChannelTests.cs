using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Versioning;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Host.Tests;

// The channel of the host under many clients: it always holds a listening instance of the pipe, so no client that
// waits to be taken is reset, the socket file stays while the host runs, and a client that comes while every
// connection is busy waits, connected, until one is free.
[Collection("host")]
public sealed class HostChannelTests
{
    // The number of connections the host serves at the same time.
    private const int Connections = 100;

    // The waves of clients, one after the other, and the clients of one wave, all at once.
    private const int Waves = 20;

    private const int ClientsPerWave = 60;

    // The clients that wait to be taken behind the busy connections when the host stops.
    private const int WaitingClients = 20;

    // The clients that connect at once while the host leaves.
    private const int BurstClients = 50;

    // The time the raw clients of a test have for their whole exchange.
    private static readonly TimeSpan _clientLimit = TimeSpan.FromSeconds(90);

    // The time a reply that must come has.
    private static readonly TimeSpan _replyLimit = TimeSpan.FromSeconds(20);

    // The time the way out of the host waits for the connections it serves before it closes them.
    private static readonly TimeSpan _closeLimit = TimeSpan.FromSeconds(3);

    // How long past the limit of the way out a client may still take to end on a loaded machine.
    private static readonly TimeSpan _stopSlack = TimeSpan.FromSeconds(12);

    // How early a timer may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);


    // Waves of clients at once: every client is answered, none is dropped or left without a connection. The queue
    // waits long enough that it never answers busy, so every reply is the ping's.
    [Fact]
    public async Task Waves_OfClientsAtOnce_EveryClientIsAnsweredAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state, new HostOptions { BusyWait = TimeSpan.FromMinutes(1) });

        WaveCount count = await SendWavesAsync(host.Paths);

        TestContext.Current.TestOutputHelper?.WriteLine(count.ToString());
        Assert.Equal(new WaveCount(Waves * ClientsPerWave, 0, 0, 0), count);
    }

    // The socket file is there for the whole run while waves of clients come and go: every probe finds it, and the
    // state directory sees it neither deleted nor made again.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task SocketFile_WhileClientsComeAndGo_StaysAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state, new HostOptions { BusyWait = TimeSpan.FromMinutes(1) });
        bool there = File.Exists(host.Paths.SocketPath);

        WaveCount count = new(0, 0, 0, 0);
        SocketWatchResult watch = await SocketFileWatch.WhileAsync(
            host.Paths,
            async () => count = await SendWavesAsync(host.Paths));

        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{count}; {watch.Probes} probes, {watch.Missing} without the file; events: {string.Join(", ", watch.Events)}"));
        Assert.True(there);
        Assert.True(watch.Probes > 0);
        Assert.Equal(0, watch.Missing);
        Assert.Equal(0, watch.WatchErrors);
        Assert.Empty(watch.Events);
        Assert.True(File.Exists(host.Paths.SocketPath));
        Assert.Equal(Waves * ClientsPerWave, count.Answered);
    }

    // Every connection busy: a client that comes then waits, connected, neither reset nor answered, and is answered
    // once one connection is free. The busy connections hold commands that wait their turn in the queue far longer
    // than the test runs, so the queue never answers busy and frees none; the waiting client asks a command the host
    // does not know, which is answered without the queue: its answer depends on the channel alone. A Unix socket
    // hands the waiting connections over in the order they came, and the waiting client connects after all the busy
    // ones, so the host takes it only when a connection is free.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Busy_EveryConnection_AClientThatComesWaitsConnected_AndIsAnsweredWhenOneIsFreeAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket order");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started);
        await using ChannelClients clients = new(_clientLimit);
        (bool Ended, HostReply? Reply) whileBusy;
        (bool Ended, HostReply? Reply) afterFree;
        (bool Ended, HostReply? Reply)[] held;
        await using (RunningHost host = await RunningHost.StartAsync(state, HoldingOptions(hold)))
        {
            List<ChannelClient> holding = await clients.SendManyAsync(host.Paths, "hold", Connections);
            await started.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);

            ChannelClient waiting = await clients.SendAsync(host.Paths, "no-such-command");
            whileBusy = await waiting.EndWithinAsync(TimeSpan.FromSeconds(2));
            hold.ReleaseOne();
            afterFree = await waiting.EndWithinAsync(_replyLimit);

            // The freed client was answered before its connection went: its reply is there within the window, and
            // every other one still holds its connection.
            held = await Task.WhenAll(holding.Select(async client => await client.EndWithinAsync(TimeSpan.FromSeconds(5))));
        }

        (bool Ended, HostReply? Reply)[] freed = [.. held.Where(client => client.Ended)];
        Assert.False(whileBusy.Ended, "the waiting client was reset or answered while every connection was busy");
        Assert.True(afterFree.Ended, "the waiting client was not answered once a connection was free");
        Assert.NotNull(afterFree.Reply);
        Assert.Equal(("unknown command: no-such-command", (int)ExitCode.Usage), (afterFree.Reply.Line, afterFree.Reply.Code));
        HostReply? freedReply = Assert.Single(freed).Reply;
        Assert.NotNull(freedReply);
        Assert.Equal(("held", (int)ExitCode.Ok), (freedReply.Line, freedReply.Code));
    }

    // A host that stops while every connection is busy and more clients wait to be taken leaves in time, with exit
    // 0, and the socket file goes. No client is left hanging once the host left: the connections it served and the
    // ones that waited to be taken all end, with or without a reply, within the limit of the way out (3 s) and a slack
    // of a loaded machine after the stop. A request the host read (one that ran, or waited its turn) may have run, so
    // it is never told that the host leaves. Which one gets a reply otherwise is not pinned. On Linux no socket of the
    // host stays open once it left. The look at the clients is made once the run of the host ended, before the test
    // disposes the host.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_WhileClientsWait_TheHostLeavesCleanly_AndNoClientHangsAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started);
        await using ChannelClients clients = new(_clientLimit);
        bool left;
        HostOutcome? outcome;
        bool socketGone;
        int openSockets = 0;
        TimeSpan[] endedAfter;
        (bool Ended, HostReply? Reply)[] ended;
        await using (RunningHost host = await RunningHost.StartAsync(state, HoldingOptions(hold)))
        {
            _ = await clients.SendManyAsync(host.Paths, "hold", Connections);
            await started.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
            _ = await clients.SendManyAsync(host.Paths, "hold", WaitingClients);

            // Every connection holds a client, so the waiting clients stay in the backlog and are never read before the
            // stop; the clients on the connections are, and the test asserts on them once each one was read.
            await host.WaitTakenAsync(Connections, _replyLimit);
            Stopwatch watch = Stopwatch.StartNew();
            Task<TimeSpan>[] ends = [.. clients.All.Select(async client => await EndedAfterAsync(client, watch))];
            left = await host.StopAsync();
            outcome = left ? await host.Outcome.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken) : null;
            socketGone = !File.Exists(host.Paths.SocketPath);
            if (OperatingSystem.IsLinux())
            {
                openSockets = ServerSockets.On(host.Paths.SocketPath);
            }

            endedAfter = await Task.WhenAll(ends);
            ended = await Task.WhenAll(clients.All.Select(async client => await client.EndWithinAsync(_replyLimit)));
        }

        Assert.True(left, "the host did not leave in time");
        Assert.NotNull(outcome);
        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
        Assert.True(socketGone, "the socket file stayed after the host left");
        Assert.Equal(0, openSockets);
        Assert.Equal(Connections + WaitingClients, ended.Length);
        Assert.Equal(0, ended.Count(client => !client.Ended));
        Assert.All(endedAfter, took => Assert.True(took < _closeLimit + _stopSlack, took.ToString()));
        Assert.DoesNotContain(ended.Take(Connections), client => IsLeaving(client.Reply));
    }

    // A command that does not heed the stop holds its connection: the way out of the host waits for it the limit
    // (3 s), then closes its connection, and its client ends without a reply instead of waiting on a host that left.
    // The requests that waited their turn end at the stop, without "host leaving" (the host had read them). On Linux no
    // socket of the host stays open once it left.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_ACommandThatDoesNotHeedTheStop_ItsConnectionIsClosedAfterTheLimitAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started, heedStop: false);
        await using ChannelClients clients = new(_clientLimit);
        bool left;
        int openSockets = 0;
        TimeSpan runningEnded;
        TimeSpan[] queuedEnded;
        (bool Ended, HostReply? Reply) running;
        (bool Ended, HostReply? Reply)[] queued;
        try
        {
            await using RunningHost host = await RunningHost.StartAsync(state, HoldingOptions(hold));
            ChannelClient first = await clients.SendAsync(host.Paths, "hold");
            await started.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
            List<ChannelClient> waiting = await clients.SendManyAsync(host.Paths, "hold", 3);

            // The running request and the three that wait their turn are each read before the stop.
            await host.WaitTakenAsync(1 + waiting.Count, _replyLimit);
            Stopwatch watch = Stopwatch.StartNew();
            Task<TimeSpan> runningEnd = EndedAfterAsync(first, watch);
            Task<TimeSpan>[] queuedEnds = [.. waiting.Select(async client => await EndedAfterAsync(client, watch))];
            left = await host.StopAsync();
            if (OperatingSystem.IsLinux())
            {
                openSockets = ServerSockets.On(host.Paths.SocketPath);
            }

            runningEnded = await runningEnd;
            queuedEnded = await Task.WhenAll(queuedEnds);
            running = await first.EndWithinAsync(_replyLimit);
            queued = await Task.WhenAll(waiting.Select(async client => await client.EndWithinAsync(_replyLimit)));
        }
        finally
        {
            // The command that did not heed the stop ends once the test is done with it.
            hold.ReleaseOne();
        }

        Assert.True(left, "the host did not leave in time");
        Assert.Equal(0, openSockets);
        Assert.True(running.Ended);
        Assert.Null(running.Reply);
        Assert.InRange(runningEnded, _closeLimit - _tick, _closeLimit + _stopSlack);
        Assert.All(queued, client => Assert.True(client.Ended));
        Assert.DoesNotContain(queued, client => IsLeaving(client.Reply));
        Assert.All(queuedEnded, took => Assert.True(took < _closeLimit + _stopSlack, took.ToString()));
    }

    // A client the host took whose request did not come yet when the host stops: nothing of it ran, and it is told so,
    // "host leaving: run the command again" with exit 3, instead of a connection closed under it. The ping sent after it
    // is answered once the host took the silent client (the socket hands the connections over in the order they came).
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_AClientWhoseRequestDidNotCome_IsToldTheHostLeavesAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket order");
        using TempState state = new();
        using CancellationTokenSource limit =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(_clientLimit);
        HostReply? reply;
        bool left;
        await using (RunningHost host = await RunningHost.StartAsync(state))
        {
            await using NamedPipeClientStream silent = new(".", host.Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await silent.ConnectAsync(10_000, limit.Token);
            HostReply ping = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");
            Assert.Equal(0, ping.Code);

            // The serving task of the silent client reads its request by now: well within the read limit of 5 s.
            await Task.Delay(TimeSpan.FromMilliseconds(300), TimeProvider.System, limit.Token);
            left = await host.StopAsync();

            // The answer waits in the connection: the host wrote it on its way out.
            reply = await Wire.ReadReplyAsync(silent, limit.Token);
        }

        Assert.True(left, "the host did not leave in time");
        Assert.NotNull(reply);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (reply.Line, reply.Code));
    }

    // A client that connects while the host waits on its way out for a command that does not heed the stop is taken by
    // the way out and told that the host leaves, "host leaving: run the command again" with exit 3, instead of waiting in
    // the backlog of the socket until the connection is reset; nothing of it runs. Every connection is busy with a
    // request the host read, and the client connects once the stop reached the running command: the accept loop of the
    // run waits for a free connection until the stop and takes no client after it, so only the way out can take it.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_AClientThatConnectsWhileTheHostWaitsOnItsWayOut_IsToldTheHostLeavesAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket backlog");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started, heedStop: false);
        await using ChannelClients clients = new(_clientLimit);
        StepClock clock = new();
        bool left;
        (bool Ended, HostReply? Reply) late;
        try
        {
            await using RunningHost host = await RunningHost.StartClockedAsync(state, HoldingOptions(hold), clock);
            _ = await FillAsync(host.Paths, clients, hold, started, clock);

            Task<bool> stopping = host.StopAsync();
            await hold.StopSeen.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
            ChannelClient client = await clients.SendAsync(host.Paths, "hold");
            late = await client.EndWithinAsync(_replyLimit);
            left = await stopping;
        }
        finally
        {
            // The command that did not heed the stop ends once the test is done with it.
            hold.ReleaseOne();
        }

        Assert.True(left, "the host did not leave in time");
        Assert.True(late.Ended, "the late client was not answered");
        Assert.NotNull(late.Reply);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (late.Reply.Line, late.Reply.Code));
        Assert.Equal(1, hold.Runs);
    }

    // Every connection busy with a request the host read, the running one a command that does not heed the stop, and
    // more clients wait to be taken in the backlog of the socket when the host stops: while the way out waits for the
    // running command (3 s), it takes each waiting client and tells it that the host leaves, so none of them is reset;
    // the clients the host served before the stop are never told so (their requests were read). Only the first request
    // ran.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_WhileClientsWaitInTheBacklog_EachWaitingClientIsToldTheHostLeavesAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket backlog");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started, heedStop: false);
        await using ChannelClients clients = new(_clientLimit);
        StepClock clock = new();
        bool left;
        (bool Ended, HostReply? Reply)[] served;
        (bool Ended, HostReply? Reply)[] waited;
        try
        {
            await using RunningHost host = await RunningHost.StartClockedAsync(state, HoldingOptions(hold), clock);
            List<ChannelClient> busy = await FillAsync(host.Paths, clients, hold, started, clock);
            List<ChannelClient> waiting = await clients.SendManyAsync(host.Paths, "hold", WaitingClients);

            left = await host.StopAsync();
            served = await Task.WhenAll(busy.Select(async client => await client.EndWithinAsync(_replyLimit)));
            waited = await Task.WhenAll(waiting.Select(async client => await client.EndWithinAsync(_replyLimit)));
        }
        finally
        {
            // The command that did not heed the stop ends once the test is done with it.
            hold.ReleaseOne();
        }

        Assert.True(left, "the host did not leave in time");
        Assert.All(waited, client => Assert.True(client.Ended));
        Assert.All(waited, client => Assert.True(IsLeaving(client.Reply), client.Reply?.Line ?? "no reply"));
        Assert.Equal(Connections, served.Length);
        Assert.All(served, client => Assert.True(client.Ended));
        Assert.DoesNotContain(served, client => IsLeaving(client.Reply));
        Assert.Equal(1, hold.Runs);
    }

    // A burst of clients connects at once while the way out waits for a command that does not heed the stop: each one
    // is told that the host leaves, none is reset, and the socket file stays until the host left. The close of the
    // browser, the last step of the way out, holds until the burst was answered, so the whole burst comes while the
    // way out takes clients.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_ABurstOfClientsDuringTheWayOut_EachIsToldTheHostLeaves_AndTheSocketStaysAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using HoldCommand hold = new(started, heedStop: false);
        using ClosingBrowser browser = new();
        await using ChannelClients clients = new(_clientLimit);
        StepClock clock = new();
        bool left;
        bool socketWhileLeaving;
        bool socketAfter;
        HostOutcome? outcome = null;
        (bool Ended, HostReply? Reply)[] burst;
        try
        {
            await using RunningHost host = await RunningHost.StartClockedAsync(state, HoldingOptions(hold, browser), clock);
            _ = await FillAsync(host.Paths, clients, hold, started, clock);

            Task<bool> stopping = host.StopAsync();
            await hold.StopSeen.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
            ChannelClient[] sent = await Task.WhenAll(
                Enumerable.Range(0, BurstClients).Select(async _ => await ConnectAsync(host.Paths)));
            burst = await Task.WhenAll(sent.Select(async client => await client.EndWithinAsync(_replyLimit)));
            socketWhileLeaving = File.Exists(host.Paths.SocketPath);
            browser.Release();
            left = await stopping;
            if (left)
            {
                outcome = await host.Outcome;
            }

            socketAfter = File.Exists(host.Paths.SocketPath);
            foreach (ChannelClient client in sent)
            {
                await client.DisposeAsync();
            }
        }
        finally
        {
            // The command that did not heed the stop and the close of the browser end once the test is done with them.
            hold.ReleaseOne();
            browser.Release();
        }

        Assert.True(left, "the host did not leave in time");
        Assert.NotNull(outcome);
        Assert.Equal(0, outcome.Code);
        Assert.Equal(BurstClients, burst.Length);
        Assert.All(burst, client => Assert.True(IsLeaving(client.Reply), client.Reply?.Line ?? "no reply"));
        Assert.True(socketWhileLeaving, "the socket file went while the host still left");
        Assert.False(socketAfter, "the socket file stayed after the host left");
        Assert.Equal(1, hold.Runs);
    }

    // While the browser of a host that stops closes, the socket stays and the host still holds its lock: a client that
    // connects then is told that the host leaves (exit 3), the socket file is there, and a second host on the same
    // state does not start. Once the browser closed the host leaves with exit 0, and the socket file and the file of
    // the process number go.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_WhileTheBrowserCloses_AClientIsToldTheHostLeaves_AndTheSocketStaysAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using TempState state = new();
        using ClosingBrowser browser = new();
        await using ChannelClients clients = new(_clientLimit);
        bool left;
        bool socketWhileClosing;
        bool pidWhileClosing;
        HostOutcome second;
        HostOutcome? outcome = null;
        (bool Ended, HostReply? Reply) late;
        try
        {
            await using RunningHost host = await RunningHost.StartAsync(
                state,
                new HostOptions { BrowserFactory = _ => (browser, []) });
            Task<bool> stopping = host.StopAsync();
            await browser.Closing.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);

            ChannelClient client = await clients.SendAsync(host.Paths, "ping");
            late = await client.EndWithinAsync(_replyLimit);
            socketWhileClosing = File.Exists(host.Paths.SocketPath);
            pidWhileClosing = File.Exists(host.Paths.PidPath);
            using (HostServer other = new(state.Paths, new HostOptions(), Environment.ProcessId))
            {
                second = await other.RunAsync(TestContext.Current.CancellationToken)
                    .WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
            }

            browser.Release();
            left = await stopping;
            if (left)
            {
                outcome = await host.Outcome;
            }
        }
        finally
        {
            // The close of the browser ends once the test is done with it.
            browser.Release();
        }

        Assert.True(left, "the host did not leave in time");
        Assert.NotNull(late.Reply);
        Assert.Equal((HostProtocol.Leaving, (int)ExitCode.Unavailable), (late.Reply.Line, late.Reply.Code));
        Assert.True(socketWhileClosing, "the socket file went while the browser closed");
        Assert.True(pidWhileClosing, "the file of the process number went while the browser closed");
        Assert.Equal((int)ExitCode.Unavailable, second.Code);
        Assert.StartsWith("host already running", second.Message, StringComparison.Ordinal);
        Assert.NotNull(outcome);
        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
        Assert.False(File.Exists(state.Paths.SocketPath));
        Assert.False(File.Exists(state.Paths.PidPath));
        Assert.Equal(1, browser.Closes);
    }

    // Takes every connection of the host with a "hold" request, one at a time, each read by the host before the next
    // one comes: the first runs, the others wait their turn. A request the host reads notes the time of the host's
    // clock as its last request, so after each step of the clock the test waits until the host noted the step's time.
    private static async Task<List<ChannelClient>> FillAsync(
        HostPaths paths,
        ChannelClients clients,
        HoldCommand hold,
        TaskCompletionSource started,
        StepClock clock)
    {
        List<ChannelClient> busy = [await clients.SendAsync(paths, "hold")];
        await started.Task.WaitAsync(_replyLimit, TimeProvider.System, TestContext.Current.CancellationToken);
        HostContext context = hold.Context!;
        while (busy.Count < Connections)
        {
            clock.Step();
            busy.Add(await clients.SendAsync(paths, "hold"));
            Assert.True(
                SpinWait.SpinUntil(() => context.SinceLastRequest == TimeSpan.Zero, _replyLimit),
                "the host did not read request " + busy.Count.ToString(CultureInfo.InvariantCulture));
        }

        return busy;
    }

    // Connects a client that sends a "hold" request, outside the clients of the test.
    private static async Task<ChannelClient> ConnectAsync(HostPaths paths)
    {
        ChannelClient client = new(paths);
        await client.SendAsync("hold", TestContext.Current.CancellationToken);
        return client;
    }

    // Tells whether the reply is the one of a host that leaves.
    private static bool IsLeaving(HostReply? reply) =>
        reply is not null && string.Equals(reply.Line, HostProtocol.Leaving, StringComparison.Ordinal);

    // The time, on the watch, at which the exchange of the client ended (or the limit of the test cut it).
    private static async Task<TimeSpan> EndedAfterAsync(ChannelClient client, Stopwatch watch)
    {
        _ = await client.EndWithinAsync(_clientLimit);
        return watch.Elapsed;
    }

    // The options of a host whose "hold" command waits until the test frees it; a command waits its turn far longer
    // than any of these tests runs, so the queue never answers busy.
    private static HostOptions HoldingOptions(HoldCommand hold, IHostBrowser? browser = null)
    {
        return new HostOptions
        {
            BusyWait = TimeSpan.FromMinutes(10),
            BrowserFactory = _ => (browser ?? new NoBrowser(), [hold]),
        };
    }

    // Sends the waves of pings, one wave at a time, every client of a wave at once, and counts how each ended.
    private static async Task<WaveCount> SendWavesAsync(HostPaths paths)
    {
        List<ClientEnd> ends = [];
        for (int wave = 0; wave < Waves; wave++)
        {
            ends.AddRange(await Task.WhenAll(
                Enumerable.Range(0, ClientsPerWave).Select(async _ => await PingAsync(paths))));
        }

        return new WaveCount(
            ends.Count(end => end is ClientEnd.Answered),
            ends.Count(end => end is ClientEnd.AnsweredNotOk),
            ends.Count(end => end is ClientEnd.Dropped),
            ends.Count(end => end is ClientEnd.NotConnected));
    }

    // One ping: answered with 0, answered otherwise, dropped without a reply, or never connected.
    private static async Task<ClientEnd> PingAsync(HostPaths paths)
    {
        HostReply? reply;
        try
        {
            reply = await Wire.TryAskAsync(paths, "default", 10_000, "ping");
        }
        catch (Exception exception) when (exception is TimeoutException or IOException)
        {
            return ClientEnd.NotConnected;
        }

        return reply switch
        {
            null => ClientEnd.Dropped,
            { Code: 0 } => ClientEnd.Answered,
            _ => ClientEnd.AnsweredNotOk,
        };
    }

    // How a client of the waves ended.
    private enum ClientEnd
    {
        Answered,
        AnsweredNotOk,
        Dropped,
        NotConnected,
    }

    // The ends of the clients of the waves.
    private sealed record WaveCount(int Answered, int AnsweredNotOk, int Dropped, int NotConnected);

    // A command named "hold" that waits until the test frees one turn, then answers "held"; the test's started
    // completes when the first one runs, and StopSeen when the host stops a run. The runs are counted. With heedStop false the wait does not heed the stop of the host: the command
    // holds its connection until the test frees it.
    private sealed class HoldCommand(TaskCompletionSource started, bool heedStop = true) : IHostCommand, IDisposable
    {
        private readonly SemaphoreSlim _turns = new(0);
        private int _runs;

        public string Name => "hold";

        // The runs of the command so far.
        public int Runs => Volatile.Read(ref _runs);

        // The context of the host, as the first run of the command saw it.
        public HostContext? Context { get; private set; }

        // Done when the host stops a run of the command (whether it heeds the stop or not).
        public TaskCompletionSource StopSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseOne() => _ = _turns.Release();

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            _ = Interlocked.Increment(ref _runs);
            Context ??= session.Context;
            await using CancellationTokenRegistration seen = cancellationToken.Register(() => StopSeen.TrySetResult());
            _ = started.TrySetResult();
            await _turns.WaitAsync(heedStop ? cancellationToken : CancellationToken.None);

            return new Answer("held", ExitCode.Ok);
        }

        public void Dispose() => _turns.Dispose();
    }

    // A browser that never launches: the host only needs it to take the command of the test.
    private sealed class NoBrowser : IHostBrowser
    {
        public int Generation => 0;

        public bool IsAlive => false;

        public Task<bool> EnsureAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> RestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) =>
            throw new InvalidOperationException("no browser in this test");

        public void Dispose()
        {
        }
    }
}
