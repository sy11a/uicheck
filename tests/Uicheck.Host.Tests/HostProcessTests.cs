using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Xunit;

// [assembly: CLSCompliant(false)] comes with LabHost.cs, linked from Uicheck.Browser.Tests.
namespace Uicheck.Host.Tests;

// The host as a real process: the built uicheck.dll run through dotnet (decision 0002 B1, B14).
// One at a time: these tests start processes and use the signals of the machine.
[Collection("host")]
public sealed partial class HostProcessTests
{
    // On every OS. The first ping starts the host, and RunAsync reads the output of the client to its end: a host that
    // held the write end of that output (the standard handles the client inherited, passed on to the host on Windows
    // before 159b094) would keep the read waiting until its limit.
    [Fact]
    public async Task Ping_Twice_SameHost_StopThenNoHost_ThenANewHostAsync()
    {
        using ProcessState state = new();

        (int code1, string line1) = await state.RunAsync("ping");
        (int code2, string line2) = await state.RunAsync("ping");
        (int stopCode, string stopLine) = await state.RunAsync("stop");
        (int againCode, string againLine) = await state.RunAsync("stop");
        (int code3, string line3) = await state.RunAsync("ping");

        Assert.Equal(0, code1);
        Assert.Equal(0, code2);
        Assert.Equal(0, code3);
        int pid1 = ProcessState.PidOf(line1);
        Assert.Equal(pid1, ProcessState.PidOf(line2));
        Assert.Equal(("stopped", 0), (stopLine, stopCode));
        Assert.Equal(("no host", 0), (againLine, againCode));
        Assert.NotEqual(pid1, ProcessState.PidOf(line3));
    }

    [Fact]
    public async Task Stop_WithNoHost_DoesNotStartOneAsync()
    {
        using ProcessState state = new();

        (int code, string line) = await state.RunAsync("stop");
        await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(("no host", 0), (line, code));
        Assert.False(File.Exists(state.SocketPath));
        Assert.False(File.Exists(state.PidPath));
    }

    [Theory]
    [InlineData("more", "1")]
    [InlineData("--help", "")]
    [InlineData("--version", "")]
    public async Task LocalCommands_NeverStartAHostAsync(string first, string second)
    {
        using ProcessState state = new();

        _ = second.Length > 0 ? await state.RunAsync(first, second) : await state.RunAsync(first);
        await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.False(File.Exists(state.SocketPath));
        Assert.False(File.Exists(state.PidPath));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Ping_WithASymlinkedStateDirectoryAndATrailingSlash_ExitsCode3AndStartsNoHostAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using ProcessState state = new();
        string target = state.Path + "-target";
        try
        {
            state.CreateRootOwnerOnly();
            _ = Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            _ = Directory.CreateSymbolicLink(state.Path, target);
            using ProcessState slashed = new(state.Root + "/");

            (int code, string line) = await slashed.RunAsync("ping");
            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

            Assert.Equal(3, code);
            Assert.Equal("state directory is a symbolic link: " + state.Path, line);
            Assert.False(File.Exists(System.IO.Path.Combine(target, "host.sock")));
            Assert.False(File.Exists(System.IO.Path.Combine(target, "host.pid")));
        }
        finally
        {
            if (Directory.Exists(state.Path))
            {
                File.Delete(state.Path);
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Ping_WithAStateDirectoryInsideAGitWorkTree_ExitsCode2AndStartsNoHostAsync()
    {
        using ProcessState repo = new();
        string state = System.IO.Path.Combine(repo.Path, "state");
        try
        {
            _ = Directory.CreateDirectory(System.IO.Path.Combine(repo.Path, ".git"));
            using ProcessState inside = new(state);

            (int code, string line) = await inside.RunAsync("ping");
            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

            Assert.Equal(2, code);
            Assert.Equal("state directory is inside a git work tree: " + inside.Path, line);
            Assert.False(File.Exists(inside.SocketPath));
            Assert.False(File.Exists(inside.PidPath));
            Assert.False(Directory.Exists(state));
        }
        finally
        {
            if (Directory.Exists(repo.Path))
            {
                Directory.Delete(repo.Path, recursive: true);
            }
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Ping_WithASymlinkedStateDirectory_ExitsCode3AndStartsNoHostAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using ProcessState state = new();
        string target = state.Path + "-target";
        try
        {
            state.CreateRootOwnerOnly();
            _ = Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            _ = Directory.CreateSymbolicLink(state.Path, target);

            (int code, string line) = await state.RunAsync("ping");
            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

            Assert.Equal(3, code);
            Assert.Equal("state directory is a symbolic link: " + state.Path, line);
            Assert.False(File.Exists(System.IO.Path.Combine(target, "host.sock")));
            Assert.False(File.Exists(System.IO.Path.Combine(target, "host.pid")));
        }
        finally
        {
            if (Directory.Exists(state.Path))
            {
                File.Delete(state.Path);
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Ping_WithAStateDirectoryOfAnotherUser_ExitsCode3AndStartsNoHostAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        Assert.SkipWhen(Environment.UserName is "root", "root owns /tmp: the guard refuses root first");
        // The root is "/", the site "tmp": the state directory of the site is /tmp, which root owns.
        using ProcessState state = new("/", "tmp");

        (int code, string line) = await state.RunAsync("ping");
        await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(3, code);
        Assert.Equal("state directory does not belong to the current user: /tmp", line);
        Assert.False(File.Exists(state.SocketPath));
        Assert.False(File.Exists(state.PidPath));
    }

    [Fact]
    public async Task ClientStartedHost_SurvivesSigint_AndStillAnswersPingAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix signals");
        using ProcessState state = new();
        (_, string first) = await state.RunAsync("ping");
        int pid = ProcessState.PidOf(first);

        await ProcessState.SignalAsync("INT", pid);
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        (int code, string second) = await state.RunAsync("ping");

        Assert.Equal(0, code);
        Assert.Equal(pid, ProcessState.PidOf(second));
    }

    [Fact]
    public async Task ClientStartedHost_OnSigterm_LeavesAndRemovesTheSocketAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix signals");
        using ProcessState state = new();
        (_, string first) = await state.RunAsync("ping");
        int pid = ProcessState.PidOf(first);

        await ProcessState.SignalAsync("TERM", pid);
        bool gone = await ProcessState.WaitGoneAsync(pid);

        Assert.True(gone);
        Assert.False(File.Exists(state.SocketPath));
    }

    [Fact]
    public async Task ClientStartedHost_KilledHard_IsReplacedByANewHostOverTheStaleSocketAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix signals");
        using ProcessState state = new();
        (_, string first) = await state.RunAsync("ping");
        int pid = ProcessState.PidOf(first);

        await ProcessState.SignalAsync("KILL", pid);
        Assert.True(await ProcessState.WaitGoneAsync(pid));
        (int code, string second) = await state.RunAsync("ping");

        Assert.Equal(0, code);
        Assert.NotEqual(pid, ProcessState.PidOf(second));
    }

    [Fact]
    public async Task ForegroundHost_OnSigint_ExitsZeroAndRemovesTheSocketAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix signals");
        using ProcessState state = new();
        using Process host = state.StartForegroundHost();

        // The client finds the foreground host (the socket is there) and pings it; it never
        // starts a second one.
        Assert.True(await ProcessState.WaitForFileAsync(state.SocketPath));
        (int code, string line) = await state.RunAsync("ping");
        await ProcessState.SignalAsync("INT", host.Id);
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await host.WaitForExitAsync(timeout.Token);

        Assert.Equal(0, code);
        Assert.Equal(host.Id, ProcessState.PidOf(line));
        Assert.Equal(0, host.ExitCode);
        Assert.False(File.Exists(state.SocketPath));
    }

    // m4: the client waits for a host with no timeout, but a host whose process is gone, or whose host.pid
    // went away, ends the wait with "host unavailable" within about a second (the client looks every 1 s).
    // The host is a fake pipe server that never answers, its process a sleep that the test ends.
    [Theory]
    [InlineData("kill")]
    [InlineData("pid file")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Client_TheHostGoesAwayMidRequest_AnswersHostUnavailableCode3WithinAboutASecondAsync(string how)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix sleep and sockets");
        using ProcessState state = new();
        state.CreateOwnerOnly();
        using Process stand = Process.Start(new ProcessStartInfo("sleep", "120") { UseShellExecute = false })
            ?? throw new InvalidOperationException("sleep did not start");
        try
        {
            await File.WriteAllTextAsync(
                state.PidPath,
                stand.Id.ToString(CultureInfo.InvariantCulture),
                TestContext.Current.CancellationToken);
            await using FakeHost fake = new(new Uicheck.Core.Host.HostPaths(state.Path, "default"));
            Task<(int Code, string Line)> client = state.RunAsync("ping");
            _ = await fake.AcceptAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken);

            // The client sent its request and waits; it must not end on its own while the host is there.
            await Task.Delay(TimeSpan.FromMilliseconds(1500), TimeProvider.System, TestContext.Current.CancellationToken);
            bool waitedForTheLiveHost = !client.IsCompleted;
            Stopwatch gone = Stopwatch.StartNew();
            if (how is "kill")
            {
                stand.Kill();
                await stand.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
            else
            {
                File.Delete(state.PidPath);
            }

            (int code, string line) = await client;
            gone.Stop();

            Assert.True(waitedForTheLiveHost);
            Assert.Equal(("host unavailable", 3), (line, code));
            Assert.True(gone.Elapsed < TimeSpan.FromSeconds(3), Ms(gone.Elapsed));
        }
        finally
        {
            if (!stand.HasExited)
            {
                stand.Kill();
                await stand.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    // m5 through the real client: a reply with an unknown exit code is "host reply malformed", exit 3, and
    // its line never reaches the console. A socket with no host.pid is a host that may be there.
    [Theory]
    [InlineData("{\"line\":\"INJECTED\",\"code\":99}")]
    [InlineData("{not json")]
    [InlineData("{\"code\":0}")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Client_AMalformedReply_AnswersHostReplyMalformedCode3Async(string reply)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix sockets");
        using ProcessState state = new();
        state.CreateOwnerOnly();
        await using FakeHost fake = new(new Uicheck.Core.Host.HostPaths(state.Path, "default"));
        Task<(int Code, string Line)> client = state.RunAsync("ping");

        _ = await fake.AcceptAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken);
        await fake.WriteAsync(FakeHost.Frame(reply), TestContext.Current.CancellationToken);
        (int code, string line) = await client;

        Assert.Equal(("host reply malformed", 3), (line, code));
    }

    // m9: stop returns once the old host is gone (socket and host.pid away), so the next command starts a new
    // host at once instead of the old 10 s wait for a host that found the old lock held.
    [Fact]
    public async Task Stop_ThenAPingAtOnce_StartsANewHostWithoutTheOldWaitAsync()
    {
        using ProcessState state = new();
        (int firstCode, string first) = await state.RunAsync("ping");
        Assert.Equal(0, firstCode);
        int pid = ProcessState.PidOf(first);

        Stopwatch stopping = Stopwatch.StartNew();
        (int stopCode, string stopLine) = await state.RunAsync("stop");
        stopping.Stop();
        bool pidFileGone = !File.Exists(state.PidPath);
        bool socketGone = !File.Exists(state.SocketPath);
        bool oldHostGone = await ProcessState.WaitGoneAsync(pid);
        Stopwatch starting = Stopwatch.StartNew();
        (int code, string line) = await state.RunAsync("ping");
        starting.Stop();

        Assert.Equal(("stopped", 0), (stopLine, stopCode));
        Assert.True(pidFileGone);
        Assert.True(socketGone);
        Assert.True(oldHostGone);
        Assert.Equal(0, code);
        Assert.NotEqual(pid, ProcessState.PidOf(line));
        Assert.True(stopping.Elapsed < TimeSpan.FromSeconds(6), "stop took " + Ms(stopping.Elapsed));
        Assert.True(starting.Elapsed < TimeSpan.FromSeconds(8), "the next ping took " + Ms(starting.Elapsed));
    }

    // The NIT of m9: stop with no host answers "no host" at once, not after the 2 s connect attempt. The time
    // is measured against a local command, so the start of the runtime does not count.
    [Fact]
    public async Task Stop_WithNoHost_AnswersNoHostAtOnceAsync()
    {
        using ProcessState state = new();

        TimeSpan local = TimeSpan.MaxValue;
        TimeSpan stop = TimeSpan.MaxValue;
        (int Code, string Line) answer = default;
        for (int round = 0; round < 2; round++)
        {
            Stopwatch watch = Stopwatch.StartNew();
            _ = await state.RunAsync("--version");
            local = Min(local, watch.Elapsed);
            watch.Restart();
            answer = await state.RunAsync("stop");
            stop = Min(stop, watch.Elapsed);
        }

        Assert.Equal((0, "no host"), answer);
        Assert.True(stop - local < TimeSpan.FromMilliseconds(1200), "stop " + Ms(stop) + " against --version " + Ms(local));
        Assert.False(File.Exists(state.SocketPath));
        Assert.False(File.Exists(state.PidPath));
    }

    // m10: a host that fails in a way it did not expect says the fixed line "host failed" and exits 3, with no
    // text of the exception, and frees its host.pid and socket. The failure is honest: host.log is a directory,
    // so the host cannot open its log.
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task ForegroundHost_ThatCannotOpenItsLog_SaysHostFailedCode3WithNoExceptionTextAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ProcessState state = new();
        state.CreateOwnerOnly();
        _ = Directory.CreateDirectory(System.IO.Path.Combine(state.Path, "host.log"));
        using Process host = state.StartForegroundHost();
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        Task<string> output = host.StandardOutput.ReadToEndAsync(timeout.Token);
        string error = await host.StandardError.ReadToEndAsync(timeout.Token);
        await host.WaitForExitAsync(timeout.Token);
        string all = (await output + error).Trim();

        Assert.Equal(3, host.ExitCode);
        Assert.Equal("host failed", all);
        Assert.False(File.Exists(state.PidPath));
        Assert.False(File.Exists(state.SocketPath));
    }

    // A clean exit on SIGTERM takes host.pid away with the socket.
    [Fact]
    public async Task ClientStartedHost_OnSigterm_DeletesHostPidAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix signals");
        using ProcessState state = new();
        (_, string first) = await state.RunAsync("ping");
        int pid = ProcessState.PidOf(first);
        bool pidWhileUp = File.Exists(state.PidPath);

        await ProcessState.SignalAsync("TERM", pid);
        bool gone = await ProcessState.WaitGoneAsync(pid);

        Assert.True(pidWhileUp);
        Assert.True(gone);
        Assert.False(File.Exists(state.PidPath));
    }

    // #25: the client never sends a request twice. The host (a fake pipe server, its process a sleep) reads the
    // request, closes the pipe without a reply and exits: the client answers "host did not answer", exit 3, within
    // about 5 s. A second fake listens on the same socket afterwards and sees no request, and host.pid still names
    // the process that left: the client started no new host for the command.
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Client_TheHostReadsTheRequestThenClosesWithoutAReplyAndExits_AnswersHostDidNotAnswer_AndNeverSendsItTwiceAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix sleep and sockets");
        using ProcessState state = new();
        state.CreateOwnerOnly();
        Uicheck.Core.Host.HostPaths paths = new(state.Path, "default");
        using Process stand = Process.Start(new ProcessStartInfo("sleep", "120") { UseShellExecute = false })
            ?? throw new InvalidOperationException("sleep did not start");
        string standPid = stand.Id.ToString(CultureInfo.InvariantCulture);
        using CancellationTokenSource listen =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        try
        {
            await File.WriteAllTextAsync(state.PidPath, standPid, TestContext.Current.CancellationToken);
            Task<(int Code, string Line)> client;
            byte[] request;
            await using (FakeHost fake = new(paths))
            {
                client = state.RunAsync("mark");
                request = await fake.AcceptAsync(TestContext.Current.CancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken);
            }

            // The pipe closed with no byte of a reply; the process of the host exits.
            Stopwatch closed = Stopwatch.StartNew();
            stand.Kill();
            await stand.WaitForExitAsync(TestContext.Current.CancellationToken);
            await using FakeHost again = new(paths);
            Task<byte[]> second = again.AcceptAsync(listen.Token);
            (int code, string line) = await client;
            closed.Stop();
            await Task.Delay(TimeSpan.FromMilliseconds(1500), TimeProvider.System, TestContext.Current.CancellationToken);
            bool sentAgain = second.IsCompletedSuccessfully;
            await listen.CancelAsync();
            try
            {
                _ = await second;
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException)
            {
                // The listen of the second fake ended with the test: no client came.
            }

            int pidAfter = Uicheck.Core.Host.HostLock.RunningProcessId(paths);

            Assert.Contains("\"mark\"", System.Text.Encoding.UTF8.GetString(request), StringComparison.Ordinal);
            Assert.Equal(("host did not answer", 3), (line, code));
            Assert.True(closed.Elapsed < TimeSpan.FromSeconds(6), Ms(closed.Elapsed));
            Assert.False(sentAgain, "the client sent the request a second time");
            Assert.Equal(stand.Id, pidAfter);
        }
        finally
        {
            if (!stand.HasExited)
            {
                stand.Kill();
                await stand.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    // #25: a host whose channel fails says the type of the failure and never its text. The failure is honest:
    // host.sock is a directory with a planted path in it, so the socket cannot be bound there. The foreground host
    // says the line on its console, the host a client starts (detached) in host.log; neither holds the text the
    // pipe API gives for that failure (found here by binding the same path), the planted name or the path of the
    // state directory. (The text of the pipe API on Linux holds no path today; the type is what the line names.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Host_WhoseChannelFails_SaysTheTypeOfTheFailureOnly_NeverItsTextOrAPathAsync(bool detached)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix sockets");
        using ProcessState state = new();
        state.CreateOwnerOnly();
        const string Planted = "PLANTED-uicheck-path-25";
        _ = Directory.CreateDirectory(System.IO.Path.Combine(state.SocketPath, Planted));
        using Process host = detached ? state.StartHost("--detached") : state.StartHost();
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        Task<string> output = host.StandardOutput.ReadToEndAsync(timeout.Token);
        string error = await host.StandardError.ReadToEndAsync(timeout.Token);
        await host.WaitForExitAsync(timeout.Token);
        string console = (await output + error).Trim();
        string log = File.Exists(state.LogPath)
            ? await File.ReadAllTextAsync(state.LogPath, TestContext.Current.CancellationToken)
            : string.Empty;
        (string type, string text) = BindFailure(state.SocketPath);
        string line = "the channel of the host failed: " + type;

        Assert.Equal(3, host.ExitCode);
        if (detached)
        {
            Assert.Equal(string.Empty, console);
            Assert.Contains(" host left: " + line + "\n", log, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(line, console);
        }

        Assert.NotEmpty(text);
        foreach (string said in new[] { console, log })
        {
            Assert.DoesNotContain(text, said, StringComparison.Ordinal);
            Assert.DoesNotContain(Planted, said, StringComparison.Ordinal);
            Assert.DoesNotContain(state.Path, said, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(state.PidPath));
    }

    // The type and the text of the failure the pipe API gives for a socket at that path.
    private static (string Type, string Text) BindFailure(string socketPath)
    {
        try
        {
            using System.IO.Pipes.NamedPipeServerStream listener = new(
                socketPath,
                System.IO.Pipes.PipeDirection.InOut,
                System.IO.Pipes.NamedPipeServerStream.MaxAllowedServerInstances,
                System.IO.Pipes.PipeTransmissionMode.Byte,
                System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        }
        catch (Exception exception) when (
            exception is System.Net.Sockets.SocketException or IOException or UnauthorizedAccessException)
        {
            return (exception.GetType().ToString(), exception.Message);
        }

        Assert.Fail("the obstacle did not stop the pipe");
        return default;
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

    private static string Ms(TimeSpan elapsed) =>
        ((long)elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

    [GeneratedRegex(@"^host pid=(?<pid>\d+) up=\d+s sessions=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PingLine { get; }

    // A short state directory and the process helpers of the tests; on dispose it kills a host
    // that is still up, so no test leaves one behind.
    private sealed class ProcessState : IDisposable
    {
        private readonly List<Process> _started = [];
        private readonly bool _borrowed;

        // A short root of the state (UICHECK_STATE_DIR) and the state directory of the site "default" below it (#32).
        public ProcessState()
        {
            string name = "uct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
            Root = OperatingSystem.IsWindows()
                ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), name)
                : System.IO.Path.Combine("/tmp", name);
            Site = "default";
            Path = System.IO.Path.Combine(Root, Site);
        }

        // A root that exists already and is not the test's to clean: dispose leaves it alone. The client is given the
        // root as it is written and the site (by --site when it is not the default one).
        public ProcessState(string existingRoot, string site = "default")
        {
            Root = existingRoot;
            Site = site;
            Path = System.IO.Path.Combine(existingRoot, site);
            _borrowed = true;
        }

        // The root of the state of the sites: what UICHECK_STATE_DIR names.
        public string Root { get; }

        // The site of the client.
        public string Site { get; }

        // The state directory of the site: the directory of its name below the root.
        public string Path { get; }

        public string SocketPath => System.IO.Path.Combine(Path, "host.sock");

        public string PidPath => System.IO.Path.Combine(Path, "host.pid");

        public string LogPath => System.IO.Path.Combine(Path, "host.log");

        // Makes the root ahead of the client, owner-only.
        [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
        public void CreateRootOwnerOnly() =>
            _ = Directory.CreateDirectory(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // Makes the state directory ahead of the client, owner-only, and the root above it.
        [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
        public void CreateOwnerOnly()
        {
            CreateRootOwnerOnly();
            _ = Directory.CreateDirectory(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        public static int PidOf(string pingLine)
        {
            Match match = PingLine.Match(pingLine);
            Assert.True(match.Success, pingLine);
            return int.Parse(match.Groups["pid"].Value, CultureInfo.InvariantCulture);
        }

        public static async Task SignalAsync(string signal, int pid)
        {
            ProcessStartInfo info = new("kill") { UseShellExecute = false };
            info.ArgumentList.Add("-" + signal);
            info.ArgumentList.Add(pid.ToString(CultureInfo.InvariantCulture));
            using Process kill = Process.Start(info) ?? throw new InvalidOperationException("kill did not start");
            await kill.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        // Waits until the process is gone; a host that no client of this test started is not
        // a child of it, and the wait works for it all the same.
        public static async Task<bool> WaitGoneAsync(int pid)
        {
            using CancellationTokenSource timeout =
                CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                using Process process = Process.GetProcessById(pid);
                await process.WaitForExitAsync(timeout.Token);
                return true;
            }
            catch (ArgumentException)
            {
                // No such process: it is gone already.
                return true;
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        // Waits until a file exists; reads only.
        public static async Task<bool> WaitForFileAsync(string path)
        {
            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(50));
            using CancellationTokenSource timeout =
                CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                while (!File.Exists(path))
                {
                    _ = await timer.WaitForNextTickAsync(timeout.Token);
                }

                return true;
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        // Runs the client to the end; the line is its output.
        public async Task<(int Code, string Line)> RunAsync(params string[] arguments)
        {
            using Process process = Start(arguments, redirectInput: false);
            using CancellationTokenSource timeout =
                CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            string output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output.Trim());
        }

        // The host in the foreground; SIGINT is at its default disposition (no shell in between).
        public Process StartForegroundHost() => StartHost();

        // The host with the options of the test (none: the foreground host); dispose kills it if it is still up.
        public Process StartHost(params string[] options)
        {
            Process process = Start(["host", .. options], redirectInput: true);
            _started.Add(process);
            return process;
        }

        public void Dispose()
        {
            if (_borrowed)
            {
                return;
            }

            KillHost();
            foreach (Process process in _started)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        _ = process.WaitForExit(10_000);
                    }
                }
                catch (InvalidOperationException)
                {
                    // The test disposed the process object already: it has been waited for.
                }

                process.Dispose();
            }

            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
                // A test directory that stays is not a failure of the test.
            }
        }

        private static bool IsAlive(int pid)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string UicheckOutputDir()
        {
            foreach (System.Reflection.AssemblyMetadataAttribute metadata in
                System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(
                    typeof(HostProcessTests).Assembly))
            {
                if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
                {
                    return value;
                }
            }

            throw new InvalidOperationException("UicheckOutputDir metadata is missing");
        }

        private Process Start(string[] arguments, bool redirectInput)
        {
            ProcessStartInfo info = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardInput = redirectInput,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.Environment["UICHECK_STATE_DIR"] = Root;
            info.ArgumentList.Add(System.IO.Path.Combine(UicheckOutputDir(), "uicheck.dll"));
            if (Site is not "default")
            {
                info.ArgumentList.Add("--site");
                info.ArgumentList.Add(Site);
            }

            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            return Process.Start(info) ?? throw new InvalidOperationException("uicheck did not start");
        }

        // Kills the host this test left up (its pid is in the state directory).
        private void KillHost()
        {
            try
            {
                if (File.Exists(PidPath)
                    && int.TryParse(File.ReadAllText(PidPath).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
                    && IsAlive(pid))
                {
                    using Process host = Process.GetProcessById(pid);
                    host.Kill();
                    _ = host.WaitForExit(10_000);
                }
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
            {
                // The host is gone already.
            }
        }
    }
}
