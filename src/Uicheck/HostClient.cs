using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The client of the host: it talks to the pipe of the site and sends one request
// (decision 0002 B1).
internal sealed class HostClient
{
    // The time a connection attempt waits.
    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(2);

    // The time the client waits for a host that it started itself.
    private static readonly TimeSpan _startTimeout = TimeSpan.FromSeconds(10);

    // The time between two connection attempts while the host starts.
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(100);

    private readonly HostPaths _paths;
    private readonly string _session;

    internal HostClient(HostPaths paths, string session)
    {
        _paths = paths;
        _session = session;
    }

    // Sends one command to the host of the site. It returns null when there is no host and
    // none was asked for.
    internal async Task<HostReply?> SendAsync(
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

        (ConnectResult result, NamedPipeClientStream? pipe) =
            await ConnectAsync(_connectTimeout, cancellationToken).ConfigureAwait(false);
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

        await using (pipe)
        {
            return await AskAsync(pipe, command, args, cancellationToken).ConfigureAwait(false);
        }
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

        using Process? host = StartHost();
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
            return await AskAsync(pipe, command, args, cancellationToken).ConfigureAwait(false);
        }
    }

    // Sends the request to the host that is there and reads its answer.
    private async Task<HostReply> AskAsync(
        NamedPipeClientStream pipe,
        string command,
        string[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            HostReply? reply = await HostProtocol
                .SendAsync(pipe, command, args, _session, cancellationToken)
                .ConfigureAwait(false);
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

    // Starts the host of the site: the same program, detached from this one.
    private Process? StartHost()
    {
        ProcessStartInfo info = new(Executable())
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        string assembly = Assembly.GetExecutingAssembly().Location;
        if (assembly.Length > 0 && IsDotnetHost())
        {
            info.ArgumentList.Add(assembly);
        }

        info.ArgumentList.Add("host");
        info.ArgumentList.Add("--site");
        info.ArgumentList.Add(_paths.Site);
        info.ArgumentList.Add("--detached");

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
