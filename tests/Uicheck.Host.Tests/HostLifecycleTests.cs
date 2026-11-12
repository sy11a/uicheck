using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// Queue, concurrency, lock, idle timeout, state directory, log and socket path of the host,
// in process (decision 0002 B1, B14).
[Collection("host")]
public sealed partial class HostLifecycleTests
{
    [Fact]
    public async Task Queue_WithNoWait_ABusyRequestAnswersBusyCode4Async()
    {
        using TempState state = new();
        await using RunningHost host = await RunningHost.StartAsync(state, new HostOptions { BusyWait = TimeSpan.Zero });

        List<HostReply> busy = [];
        for (int round = 0; round < 30 && !busy.Exists(reply => BusyLine.IsMatch(reply.Line)); round++)
        {
            HostReply[] replies = await Task.WhenAll(
                Enumerable.Range(0, 100).Select(async _ => await Wire.AskAsync(host.Paths, "default", "ping")));
            Assert.All(replies, reply => Assert.True(reply.Code is 0 or 4, reply.Line));
            busy.AddRange(replies.Where(reply => reply.Code is 4));
        }

        Assert.NotEmpty(busy);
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
            Enumerable.Range(0, 50).Select(async _ => await Wire.AskAsync(host.Paths, "default", "ping")));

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
            HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");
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
        HostReply stillServing = await Wire.AskAsync(first.Paths, "default", "ping");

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
        HostReply reply = await Wire.AskAsync(second.Paths, "default", "ping");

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
        HostReply reply = await Wire.AskAsync(host.Paths, "default", "ping");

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

        _ = await Wire.AskAsync(host.Paths, "s1", "ping", "SECRET-VALUE-1");
        _ = await Wire.AskAsync(host.Paths, "s2", "frobnicate", "SECRET-VALUE-2");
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

    [GeneratedRegex(@"^busy: ping since \d\d:\d\d:\d\d$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BusyLine { get; }

    [GeneratedRegex(@"\d{2}:\d{2}:\d{2}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Clock { get; }

    [GeneratedRegex(@"\b0\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeZero { get; }

    [GeneratedRegex(@"\b2\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeTwo { get; }

    // Reads the log while the host still holds it open.
    private static string[] ReadLines(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
