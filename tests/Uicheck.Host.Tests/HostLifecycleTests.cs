using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Host.Tests;

// Queue, concurrency, lock, idle timeout, state directory, log and socket path of the host, in process.
[Collection("host")]
public sealed partial class HostLifecycleTests
{
    // The busy answer of the queue, asked by bursts of clients until one is busy. A connection the host takes and then
    // drops without a reply is no answer of the queue: on Unix the pipe of .NET closes its listening socket, with the
    // connections that wait in it, when the host's last open server instance goes before the host makes the next one,
    // which a loaded machine makes likely. Such drops are counted and left out here (the Concurrency tests answer every
    // client); every reply that came is the ping's or the busy one.
    [Fact]
    public async Task Queue_WithNoWait_ABusyRequestAnswersBusyCode4Async()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state, new HostOptions { BusyWait = TimeSpan.Zero });

        List<HostReply> busy = [];
        int answered = 0;
        int dropped = 0;
        for (int round = 0; round < 30 && !busy.Exists(reply => BusyLine.IsMatch(reply.Line)); round++)
        {
            HostReply?[] replies = await Task.WhenAll(
                Enumerable.Range(0, 100).Select(async _ => await Wire.TryAskAsync(host.Paths, "default", 10_000, "ping")));
            dropped += replies.Count(reply => reply is null);
            HostReply[] came = [.. replies.OfType<HostReply>()];
            answered += came.Length;
            Assert.All(came, reply => Assert.True(reply.Code is 0 or 4, reply.Line));
            busy.AddRange(came.Where(reply => reply.Code is 4));
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"answered {answered}, dropped without a reply {dropped}"));
        Assert.True(busy.Count is not 0, string.Create(
            CultureInfo.InvariantCulture, $"no busy answer in {answered} answers ({dropped} connections dropped without a reply)"));
        Assert.All(busy, reply => Assert.StartsWith("busy: ", reply.Line, StringComparison.Ordinal));
        Assert.All(busy, reply => Assert.True(
            BusyLine.IsMatch(reply.Line) || reply.Line is "busy: another command", reply.Line));
        Assert.Contains(busy, reply => BusyLine.IsMatch(reply.Line));
    }

    [Fact]
    public async Task Concurrency_FiftyClientsAtOnce_AllAnsweredCode0Async()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        HostReply[] replies = await Task.WhenAll(
            Enumerable.Range(0, 50).Select(async _ => await Wire.AskAsync(host.Paths, "default", 10_000, "ping")));

        Assert.Equal(50, replies.Length);
        Assert.All(replies, reply => Assert.Equal(0, reply.Code));
    }

    [Fact]
    public async Task Concurrency_TwoHundredSequentialClients_AllAnsweredAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        int answered = 0;
        for (int index = 0; index < 200; index++)
        {
            HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");
            if (reply.Code is 0)
            {
                answered++;
            }
        }

        Assert.Equal(200, answered);
    }

    [Fact]
    public async Task Lock_ASecondHostOnTheSameStateDirectory_ExitsCode3NamingTheRunningHostAsync()
    {
        using TempState state = new();
        await using RunningHost first = await RunningHost.StartAsync(state);
        using HostServer second = new(state.Paths, new HostOptions(), Environment.ProcessId + 1);

        HostOutcome outcome = await second.RunAsync(TestContext.Current.CancellationToken);
        HostReply stillServing = await Wire.AskAsync(first.Paths, "default", 10_000, "ping");

        Assert.Equal(3, outcome.Code);
        Assert.Equal(
            "host already running (pid " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ")",
            outcome.Message);
        Assert.Equal(0, stillServing.Code);
    }

    [Fact]
    public async Task Lock_AfterTheFirstHostLeaves_ANewOneStartsAsync()
    {
        using TempState state = new();
        RunningHost first = await RunningHost.StartAsync(state);
        bool left = await first.StopAsync();
        await first.DisposeAsync();

        await using RunningHost second = await RunningHost.StartAsync(state);
        HostReply reply = await Wire.AskAsync(second.Paths, "default", 10_000, "ping");

        Assert.True(left);
        Assert.False(second.Outcome.IsCompleted);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Lock_AStaleSocketFileLeftBehind_DoesNotBlockTheNextHostAsync()
    {
        using TempState state = new();
        state.Create();
        await File.WriteAllTextAsync(state.Paths.SocketPath, "stale", TestContext.Current.CancellationToken);

        await using RunningHost host = await RunningHost.StartAsync(state);
        HostReply reply = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.False(host.Outcome.IsCompleted);
        Assert.Equal(0, reply.Code);
    }

    [Fact]
    public async Task Idle_AfterTheIdleTimeout_TheHostLeavesAndTheSocketGoesAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(
            state,
            new HostOptions { IdleTimeout = TimeSpan.FromSeconds(1) });

        HostOutcome outcome = await host.Outcome.WaitAsync(
            TimeSpan.FromSeconds(20),
            TimeProvider.System,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.Code);
        Assert.False(File.Exists(host.Paths.SocketPath));
        Assert.False(File.Exists(host.Paths.PidPath));
    }

    // m2: a request that runs three idle timeouts long keeps the host up; the idle clock starts again when it
    // answers, and the host leaves one idle timeout after that.
    [Fact]
    public async Task Idle_ARequestLongerThanTheIdleTimeout_KeepsTheHostUp_ThenItLeavesAfterTheAnswerAsync()
    {
        using TempState state = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        GateCommand wait = new(started);
        await using RunningHost host = await RunningHost.StartAsync(
            state,
            new HostOptions
            {
                IdleTimeout = TimeSpan.FromSeconds(1),
                BrowserFactory = _ => (new FakeBrowser(), [wait]),
            });

        Task<HostReply> running = Wire.AskAsync(host.Paths, "default", 10_000, "wait");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(15), TimeProvider.System, TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);
        bool upWhileRunning = !host.Outcome.IsCompleted;
        wait.Release();
        HostReply reply = await running;
        Stopwatch afterAnswer = Stopwatch.StartNew();
        HostOutcome outcome = await host.Outcome.WaitAsync(
            TimeSpan.FromSeconds(20),
            TimeProvider.System,
            TestContext.Current.CancellationToken);
        afterAnswer.Stop();

        Assert.True(upWhileRunning);
        Assert.Equal(("waited", 0), (reply.Line, reply.Code));
        Assert.Equal(0, outcome.Code);
        Assert.True(
            afterAnswer.Elapsed >= TimeSpan.FromMilliseconds(800),
            afterAnswer.Elapsed.TotalMilliseconds.ToString(CultureInfo.InvariantCulture));
        Assert.False(File.Exists(host.Paths.SocketPath));
        Assert.False(File.Exists(host.Paths.PidPath));
    }

    // m3: a client that connects and sends nothing is dropped after the read limit of 5 s; another client is
    // served while it hangs, and the host notes the drop in its log.
    [Fact]
    public async Task Read_AClientThatSendsNothing_IsDroppedAfterTheReadLimit_WhileAnotherIsServedAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);
        await using NamedPipeClientStream silent = new(".", host.Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await silent.ConnectAsync(10_000, TestContext.Current.CancellationToken);
        Stopwatch held = Stopwatch.StartNew();

        // The silent connection is open while the other client is served; the drop comes seconds later.
        HostReply served = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");
        TimeSpan servedAfter = held.Elapsed;
        int received = await ReadUntilDroppedAsync(silent).WaitAsync(
            TimeSpan.FromSeconds(20),
            TimeProvider.System,
            TestContext.Current.CancellationToken);
        held.Stop();
        string[] lines = ReadLines(host.Paths.LogPath);

        Assert.Equal(0, served.Code);
        Assert.True(servedAfter < TimeSpan.FromSeconds(3), servedAfter.TotalMilliseconds.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(0, received);
        Assert.InRange(held.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(12));
        Assert.Contains(lines, line => line.EndsWith("note=the request was not read in time", StringComparison.Ordinal));
        Assert.False(host.Outcome.IsCompleted);
    }

    // m3: half a frame is dropped the same way: the header promises a body that never comes.
    [Fact]
    public async Task Read_AClientThatSendsHalfAFrame_IsDroppedAfterTheReadLimitAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);
        await using NamedPipeClientStream half = new(".", host.Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await half.ConnectAsync(10_000, TestContext.Current.CancellationToken);
        await half.WriteAsync(FakeHost.Frame(100, new byte[10]), TestContext.Current.CancellationToken);
        await half.FlushAsync(TestContext.Current.CancellationToken);
        Stopwatch held = Stopwatch.StartNew();

        int received = await ReadUntilDroppedAsync(half).WaitAsync(
            TimeSpan.FromSeconds(20),
            TimeProvider.System,
            TestContext.Current.CancellationToken);
        held.Stop();
        HostReply after = await Wire.AskAsync(host.Paths, "default", 10_000, "ping");

        Assert.Equal(0, received);
        Assert.InRange(held.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(12));
        Assert.Equal(0, after.Code);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task StateDirectory_ExistingWithGroupOrOtherBits_IsRefusedCode3Async()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using TempState state = new();
        state.Create();
        File.SetUnixFileMode(
            state.Path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        using HostServer server = new(state.Paths, new HostOptions(), Environment.ProcessId);

        HostOutcome outcome = await server.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, outcome.Code);
        Assert.NotEmpty(outcome.Message);
        Assert.DoesNotContain('\n', outcome.Message);
        Assert.False(File.Exists(state.Paths.SocketPath));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task StateDirectory_NewOne_IsCreatedOwnerOnlyAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using TempState state = new();
        Assert.False(Directory.Exists(state.Path));

        await using RunningHost host = await RunningHost.StartAsync(state);

        Assert.False(host.Outcome.IsCompleted);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(state.Path));
    }

    [Fact]
    public async Task Log_HasOneLinePerRequest_AndNeverTheArgumentValuesAsync()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state);

        _ = await Wire.AskAsync(host.Paths, "s1", 10_000, "ping", "SECRET-VALUE-1");
        _ = await Wire.AskAsync(host.Paths, "s2", 10_000, "frobnicate", "SECRET-VALUE-2");
        string[] lines = ReadLines(host.Paths.LogPath);

        // The start-up ping of the test kit is the first line.
        Assert.Equal(3, lines.Length);
        Assert.DoesNotContain("SECRET", string.Concat(lines), StringComparison.Ordinal);
        Assert.True(Clock.IsMatch(lines[1]), lines[1]);
        Assert.Contains("s1", lines[1], StringComparison.Ordinal);
        Assert.Contains("ping", lines[1], StringComparison.Ordinal);
        Assert.True(CodeZero.IsMatch(lines[1]), lines[1]);
        Assert.Contains("s2", lines[2], StringComparison.Ordinal);
        Assert.Contains("frobnicate", lines[2], StringComparison.Ordinal);
        Assert.True(CodeTwo.IsMatch(lines[2]), lines[2]);
    }

    [Fact]
    public async Task SocketPath_LongerThan107Bytes_IsRefusedWithOneLineCode3Async()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket paths");
        string path = Path.Combine("/tmp", "uct-long-" + new string('a', 110));
        HostPaths paths = new(path, "default");
        using HostServer server = new(paths, new HostOptions(), Environment.ProcessId);

        HostOutcome outcome = await server.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, outcome.Code);
        Assert.StartsWith("state directory path too long for the host socket: ", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    // A host that cannot write host.pid is a host the clients cannot find: it does not start (exit 3, a fixed
    // line), opens no socket, and gives the lock back, so a host starts once the obstacle is gone. The obstacle is
    // honest: host.pid is a directory, or a file the user may not write.
    [Theory]
    [InlineData("directory")]
    [InlineData("read-only")]
    [UnsupportedOSPlatform("windows")]
    public async Task Lock_AHostThatCannotWriteHostPid_DoesNotStartCode3_AndGivesTheLockBackAsync(string obstacle)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(obstacle is "read-only" && Environment.UserName is "root", "root writes a read-only file");
        using TempState state = new();
        state.Create();
        if (obstacle is "directory")
        {
            _ = Directory.CreateDirectory(state.Paths.PidPath);
        }
        else
        {
            await File.WriteAllTextAsync(state.Paths.PidPath, "1", TestContext.Current.CancellationToken);
            File.SetUnixFileMode(state.Paths.PidPath, UnixFileMode.UserRead);
        }

        HostOutcome outcome;
        using (HostServer refused = new(state.Paths, new HostOptions(), Environment.ProcessId))
        {
            outcome = await refused.RunAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(15), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        bool socketMade = File.Exists(state.Paths.SocketPath);
        bool lockFree = LockIsFree(state.Paths);
        if (obstacle is "directory")
        {
            Directory.Delete(state.Paths.PidPath);
        }
        else
        {
            File.Delete(state.Paths.PidPath);
        }

        await using RunningHost next = await RunningHost.StartAsync(state);
        HostReply reply = await Wire.AskAsync(next.Paths, "default", 10_000, "ping");

        Assert.Equal((3, "the host could not write its process number"), (outcome.Code, outcome.Message));
        Assert.False(socketMade);
        Assert.True(lockFree);
        Assert.False(next.Outcome.IsCompleted);
        Assert.Equal(0, reply.Code);
        Assert.Equal(
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            await File.ReadAllTextAsync(state.Paths.PidPath, TestContext.Current.CancellationToken));
    }

    // Stop closes the browser while host.pid is still there and the host still holds the lock; host.pid and the
    // socket are gone once the host left (the socket file goes already with the channel: the pipe API takes it away
    // when its last instance closes). The browser is closed once, the dispose of the server after the run included.
    // A browser whose close throws keeps the stop clean: "stopped", exit 0, the files gone, the lock free.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stop_ClosesTheBrowserBeforeHostPidAndTheSocketGo_AndAThrowingCloseKeepsExit0Async(bool closeThrows)
    {
        using TempState state = new();
        using ClosingBrowser browser = new(state.Paths, closeThrows);
        bool upBeforeStop;
        HostReply reply;
        HostOutcome outcome;
        bool pidGone;
        bool socketGone;
        await using (RunningHost host = await RunningHost.StartAsync(
            state,
            new HostOptions { BrowserFactory = _ => (browser, []) }))
        {
            upBeforeStop = !host.Outcome.IsCompleted && browser.Closes is 0;
            reply = await Wire.AskAsync(host.Paths, "default", 10_000, "stop");
            outcome = await host.Outcome.WaitAsync(
                TimeSpan.FromSeconds(15),
                TimeProvider.System,
                TestContext.Current.CancellationToken);
            pidGone = !File.Exists(host.Paths.PidPath);
            socketGone = !File.Exists(host.Paths.SocketPath);
        }

        bool lockFree = LockIsFree(state.Paths);

        Assert.True(upBeforeStop);
        Assert.Equal(("stopped", 0), (reply.Line, reply.Code));
        Assert.Equal((0, string.Empty), (outcome.Code, outcome.Message));
        Assert.Equal(1, browser.Closes);
        Assert.True(browser.PidAtClose, "host.pid was gone before the browser closed");
        Assert.True(browser.LockHeldAtClose, "the lock was free before the browser closed");
        Assert.True(pidGone);
        Assert.True(socketGone);
        Assert.True(lockFree);
    }

    [GeneratedRegex(@"^busy: ping since \d\d:\d\d:\d\d$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BusyLine { get; }

    [GeneratedRegex(@"\d{2}:\d{2}:\d{2}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Clock { get; }

    [GeneratedRegex(@"\b0\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeZero { get; }

    [GeneratedRegex(@"\b2\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeTwo { get; }

    // Reads until the host closes the connection: the number of bytes it sent, zero when it sent none.
    private static async Task<int> ReadUntilDroppedAsync(NamedPipeClientStream pipe)
    {
        byte[] buffer = new byte[64];
        try
        {
            return await pipe.ReadAsync(buffer, TestContext.Current.CancellationToken);
        }
        catch (IOException)
        {
            // The host reset the connection: it sent nothing.
            return 0;
        }
    }

    // Reads the log while the host still holds it open.
    private static string[] ReadLines(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    // Tells whether no host holds the lock of the site: the lock is a file only one holder opens.
    private static bool LockIsFree(HostPaths paths)
    {
        try
        {
            using FileStream taken = new(paths.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // A browser that never launches and notes its close: how many closes, and whether host.pid and the socket were
    // still there at the first one. Its close can throw, the way a browser that fails to close does.
    private sealed class ClosingBrowser(HostPaths paths, bool closeThrows) : IHostBrowser
    {
        private int _closes;
        private int _pidAtClose;
        private int _lockHeldAtClose;

        public int Closes => Volatile.Read(ref _closes);

        public bool PidAtClose => Volatile.Read(ref _pidAtClose) is not 0;

        public bool LockHeldAtClose => Volatile.Read(ref _lockHeldAtClose) is not 0;

        public int Generation => 0;

        public bool IsAlive => false;

        public Task<bool> EnsureAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> RestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) =>
            throw new InvalidOperationException("no browser in this test");

        // The first close is the host's: it is written down and, for a throwing close, throws. A later one (the
        // test's own dispose at its end) only counts.
        public void Dispose()
        {
            if (Interlocked.Increment(ref _closes) is not 1)
            {
                return;
            }

            Volatile.Write(ref _pidAtClose, File.Exists(paths.PidPath) ? 1 : 0);
            Volatile.Write(ref _lockHeldAtClose, LockIsFree(paths) ? 0 : 1);
            if (!closeThrows)
            {
                return;
            }

            throw new InvalidOperationException("the browser did not close");
        }
    }

    // A browser that never launches: the host only needs it to take the command of the test.
    private sealed class FakeBrowser : IHostBrowser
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

    // A command named "wait" that runs until the test releases it, then answers "waited"; the test's started completes
    // when it runs.
    private sealed class GateCommand(TaskCompletionSource started) : IHostCommand
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => "wait";

        public void Release() => _ = _release.TrySetResult();

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            _ = started.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new Answer("waited", ExitCode.Ok);
        }
    }
}
