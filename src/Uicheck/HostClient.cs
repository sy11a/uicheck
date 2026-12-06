using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The client of the host: it talks to the pipe of the site and sends one request.
internal sealed class HostClient
{
    // The name of the command that stops the host.
    private const string StopCommandName = "stop";

    // The time a connection attempt waits.
    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(2);

    // The time the client waits for a host that it started itself.
    private static readonly TimeSpan _startTimeout = TimeSpan.FromSeconds(10);

    // The time between two connection attempts while the host starts.
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(100);

    // The time between two looks at the process of the host while the client waits for
    // its reply: the wait has no end of its own, a command may run for hours, and only a
    // host that is gone ends it.
    private static readonly TimeSpan _hostWatch = TimeSpan.FromSeconds(1);

    // The longest time the client waits for a host to be gone (after a stop, a connection the
    // host closed before its reply, or a reply that it leaves), and the time between two looks:
    // the next command then finds no host and starts a new one at once. The way out of a host
    // waits for the connections it serves and for the end of its browser, each within a bound
    // of its own, and this wait covers both. The wait ends as soon as the host is gone.
    private static readonly TimeSpan _goneTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _stopCheck = TimeSpan.FromMilliseconds(20);

    private readonly HostPaths _paths;
    private readonly string _session;

    internal HostClient(HostPaths paths, string session)
    {
        _paths = paths;
        _session = session;
    }

    // Sends one command to the host of the site. It returns null when there is no host and
    // none was asked for. A host that answers that it leaves took no request: the command did
    // not run there, so it goes once more, once that host is gone, to the next host (started
    // when the caller asked for one). The answer of that second try is the answer.
    internal async Task<HostReply?> SendAsync(
        string command,
        string[] args,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        HostReply? reply = await SendOnceAsync(command, args, startIfMissing, cancellationToken).ConfigureAwait(false);
        return IsLeaving(reply)
            ? await SendOnceAsync(command, args, startIfMissing, cancellationToken).ConfigureAwait(false)
            : reply;
    }

    // Tells whether the reply is the one of a host that leaves and took no request.
    private static bool IsLeaving(HostReply? reply)
    {
        return reply is { Code: (int)ExitCode.Unavailable }
            && string.Equals(reply.Line, HostProtocol.Leaving, StringComparison.Ordinal);
    }

    // Sends one command to the host of the site once, as SendAsync says.
    private async Task<HostReply?> SendOnceAsync(
        string command,
        string[] args,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        // A path that is too long for a Unix socket is refused before the pipe is touched:
        // the pipe API would throw, and the tool answers one line instead.
        if (_paths.SocketPathTooLongMessage is { } tooLong)
        {
            return new HostReply(tooLong, (int)ExitCode.Unavailable);
        }

        // A site with no host answers at once: the pipe API would wait the whole connect
        // timeout for a socket that is not there.
        (ConnectResult result, NamedPipeClientStream? pipe) = HostMayBeThere()
            ? await ConnectAsync(_connectTimeout, cancellationToken).ConfigureAwait(false)
            : (ConnectResult.NoHost, null);
        if (result is ConnectResult.ForeignHost)
        {
            // The pipe belongs to another user: the client does not talk to it, and it
            // does not start a host that would lose the pipe anyway.
            return new HostReply("host unavailable", (int)ExitCode.Unavailable);
        }

        if (pipe is null && !startIfMissing)
        {
            return null;
        }

        if (pipe is null)
        {
            return await StartHostAndAskAsync(command, args, cancellationToken).ConfigureAwait(false);
        }

        // The host that answers wrote its process number before it opened the pipe.
        int processId = HostLock.RunningProcessId(_paths);
        HostReply reply;
        await using (pipe)
        {
            reply = await AskAsync(pipe, processId, command, args, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(command, StopCommandName, StringComparison.Ordinal) && reply.Code is (int)ExitCode.Ok)
        {
            // The stop returns when the host is gone: its socket, its process number and
            // its lock are free, and the next command starts a new host at once.
            await WaitForStopAsync(processId, _goneTimeout, cancellationToken).ConfigureAwait(false);
        }

        return reply;
    }

    // Starts a host of the site and asks it the one question.
    private async Task<HostReply> StartHostAndAskAsync(
        string command,
        string[] args,
        CancellationToken cancellationToken)
    {
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            _paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            // The guard gives the code of the refusal: a state directory inside a git
            // work tree is a usage error, the other refusals are a site that is not there.
            return new HostReply(check.Message, (int)check.Code);
        }

        using IDisposable? host = StartHost();
        (ConnectResult result, NamedPipeClientStream? pipe) =
            await WaitForHostAsync(_startTimeout, cancellationToken).ConfigureAwait(false);
        if (result is ConnectResult.ForeignHost)
        {
            // The pipe belongs to another user: the host that was started cannot win it
            // either.
            return new HostReply("host unavailable", (int)ExitCode.Unavailable);
        }

        if (pipe is null)
        {
            return new HostReply("host did not start", (int)ExitCode.Unavailable);
        }

        await using (pipe)
        {
            int processId = HostLock.RunningProcessId(_paths);
            return await AskAsync(pipe, processId, command, args, cancellationToken).ConfigureAwait(false);
        }
    }

    // Sends the request to the host that is there and reads its answer. The wait has no
    // timeout: a command may run for hours. It ends when the host answers, when the host
    // closes its end of the pipe, or when the process of the host is gone.
    // A pipe that closed before a reply is never followed by the same request to a new
    // host: the host may have run the command (a save, a set, a cache clear, a mark) and
    // died before its reply, and a second run would repeat it. The client waits for
    // that host to be gone (a bounded time), so the next command finds no host and starts a new
    // one, and answers that the host did not answer.
    private async Task<HostReply> AskAsync(
        NamedPipeClientStream pipe,
        int processId,
        string command,
        string[] args,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource watch = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<HostReply?> send = HostProtocol.SendAsync(pipe, command, args, _session, watch.Token);
        Task<bool> gone = WatchHostAsync(processId, watch.Token);
        bool closed = false;
        bool leaving = false;
        try
        {
            Task first = await Task.WhenAny(send, gone).ConfigureAwait(false);
            if (first == gone && await gone.ConfigureAwait(false))
            {
                // The process of the host is gone and the pipe did not say so.
                return new HostReply("host unavailable", (int)ExitCode.Unavailable);
            }

            HostReply? reply = await send.ConfigureAwait(false);
            closed = reply is null;
            leaving = IsLeaving(reply);
            return reply ?? new HostReply("host did not answer", (int)ExitCode.Unavailable);
        }
        catch (IOException)
        {
            // The host went away while the request ran.
            return new HostReply("host did not answer", (int)ExitCode.Unavailable);
        }
        catch (ObjectDisposedException)
        {
            // The host closed the pipe.
            return new HostReply("host did not answer", (int)ExitCode.Unavailable);
        }
        finally
        {
            // The task that did not end the wait ends with the token and with the pipe:
            // the pipe goes first, so a read that does not heed the token ends too. Its
            // failure is seen here and not left behind.
            await watch.CancelAsync().ConfigureAwait(false);
            await pipe.DisposeAsync().ConfigureAwait(false);
            _ = await Task.WhenAny(send).ConfigureAwait(false);
            _ = send.Exception;
            _ = await Task.WhenAny(gone).ConfigureAwait(false);
            if (closed)
            {
                // The pipe closed before a reply: the answer waits for the host to be gone,
                // and the request is never sent again.
                await WaitForStopAsync(processId, _goneTimeout, cancellationToken).ConfigureAwait(false);
            }

            if (leaving)
            {
                // The host leaves: the next try finds it gone and starts a new one.
                await WaitForStopAsync(processId, _goneTimeout, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Watches the process of the host while the client waits for its reply: true when
    // the host is gone, false when the wait ended otherwise. A host whose process number
    // is unknown is not watched: its end of the pipe tells.
    private async Task<bool> WatchHostAsync(int processId, CancellationToken cancellationToken)
    {
        try
        {
            if (processId <= 0)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }

            while (true)
            {
                await Task.Delay(_hostWatch, TimeProvider.System, cancellationToken).ConfigureAwait(false);
                if (HostGone(processId))
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // Waits until the host that was told to stop, that closed the pipe, or that leaves, is
    // gone, the time given at most.
    private async Task WaitForStopAsync(int processId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (processId <= 0)
        {
            return;
        }

        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        try
        {
            while (Environment.TickCount64 < deadline && !HostGone(processId))
            {
                await Task.Delay(_stopCheck, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The user stopped the wait: the host already said it stops.
        }
    }

    // Tells whether a host may be there: its process runs, or a socket is there whose
    // host is unknown. A socket left by a dead host is no host.
    private bool HostMayBeThere()
    {
        int processId = HostLock.RunningProcessId(_paths);
        if (processId > 0 && IsRunning(processId))
        {
            return true;
        }

        return !OperatingSystem.IsWindows() && processId is 0 && File.Exists(_paths.SocketPath);
    }

    // Tells whether the host of that process number is gone: its file of the process
    // number went away (the host deletes it before it frees the lock), or its process
    // does not run any more.
    private bool HostGone(int processId) => !File.Exists(_paths.PidPath) || !IsRunning(processId);

    // Tells whether a process of that number runs.
    private static bool IsRunning(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            // No process has that number.
            return false;
        }
        catch (InvalidOperationException)
        {
            // The process left while it was looked at.
            return false;
        }
        catch (Win32Exception)
        {
            // The process cannot be looked at: it is taken for one that runs.
            return true;
        }
    }

    // Connects to the pipe of the host.
    private async Task<(ConnectResult Result, NamedPipeClientStream? Pipe)> ConnectAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        // The client checks the owner of the pipe too: the pipe of another user is not the
        // host of this user, and the client does not send its request to it.
        NamedPipeClientStream pipe = new(
            ".",
            _paths.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync((int)timeout.TotalMilliseconds, cancellationToken).ConfigureAwait(false);
            return (ConnectResult.Connected, pipe);
        }
        catch (UnauthorizedAccessException)
        {
            // The pipe belongs to another user.
            await pipe.DisposeAsync().ConfigureAwait(false);
            return (ConnectResult.ForeignHost, null);
        }
        catch (TimeoutException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return (ConnectResult.NoHost, null);
        }
        catch (IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return (ConnectResult.NoHost, null);
        }
    }

    // Waits for the pipe of a host that is starting.
    private async Task<(ConnectResult Result, NamedPipeClientStream? Pipe)> WaitForHostAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            (ConnectResult result, NamedPipeClientStream? pipe) =
                await ConnectAsync(_connectTimeout, cancellationToken).ConfigureAwait(false);
            if (result is ConnectResult.Connected)
            {
                return (result, pipe);
            }

            if (result is ConnectResult.ForeignHost)
            {
                // The pipe belongs to another user: no host of this user will get it.
                return (result, null);
            }

            // The host this client started may have left because another host holds the
            // lock: the wait goes on, that other host may still come up.
            await Task.Delay(_retryDelay, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }

        return (ConnectResult.NoHost, null);
    }

    // Starts the host of the site: the same program, detached from this one. What the
    // client holds while it waits for the host (the process of the host), or null when the
    // host did not start.
    private IDisposable? StartHost()
    {
        string executable = Executable();
        List<string> arguments = [];
        string assembly = Assembly.GetExecutingAssembly().Location;
        if (assembly.Length > 0 && IsDotnetHost())
        {
            arguments.Add(assembly);
        }

        arguments.Add("host");
        arguments.Add("--site");
        arguments.Add(_paths.Site);
        arguments.Add("--detached");

        if (OperatingSystem.IsWindows())
        {
            // On Windows the host inherits no handle of this client: a start through
            // Process would pass it every inheritable handle, and a handle to the output
            // the caller of the client reads would keep that caller waiting for the host.
            return executable.Length > 0 ? WindowsHostStart.Start(executable, arguments) : null;
        }

        ProcessStartInfo info = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Spawn(info);
    }

    // Starts the process of the host, or null when it cannot be started.
    private static Process? Spawn(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info);
        }
        catch (Win32Exception)
        {
            // The program of this process cannot be started again.
            return null;
        }
    }

    // The program that runs now: the executable, or the dotnet host with the assembly.
    private static string Executable() => Environment.ProcessPath ?? string.Empty;

    // Tells whether this program runs under the dotnet host.
    private static bool IsDotnetHost()
    {
        string executable = Executable();
        return executable.Length > 0
            && Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
    }

    // What a connection attempt found: the host of this user, no host at all, or a pipe
    // that belongs to another user.
    private enum ConnectResult
    {
        Connected,
        NoHost,
        ForeignHost,
    }
}
