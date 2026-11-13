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
            _ = Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            _ = Directory.CreateSymbolicLink(state.Path, target);
            using ProcessState slashed = new(state.Path + "/");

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
            Assert.Equal("state directory is inside a git work tree: " + state, line);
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
        using ProcessState state = new("/tmp");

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

    [GeneratedRegex(@"^host pid=(?<pid>\d+) up=\d+s sessions=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PingLine { get; }

    // A short state directory and the process helpers of the tests; on dispose it kills a host
    // that is still up, so no test leaves one behind.
    private sealed class ProcessState : IDisposable
    {
        private readonly List<Process> _started = [];
        private readonly bool _borrowed;

        public ProcessState()
        {
            string name = "uct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
            Path = OperatingSystem.IsWindows()
                ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), name)
                : System.IO.Path.Combine("/tmp", name);
        }

        // A directory that exists already and is not the test's to clean: dispose leaves it alone.
        public ProcessState(string existingPath)
        {
            Path = existingPath;
            _borrowed = true;
        }

        public string Path { get; }

        public string SocketPath => System.IO.Path.Combine(Path, "host.sock");

        public string PidPath => System.IO.Path.Combine(Path, "host.pid");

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
        public Process StartForegroundHost()
        {
            Process process = Start(["host"], redirectInput: true);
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
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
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
            info.Environment["UICHECK_STATE_DIR"] = Path;
            info.ArgumentList.Add(System.IO.Path.Combine(UicheckOutputDir(), "uicheck.dll"));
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
