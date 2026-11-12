using System.Globalization;
using System.Net.Sockets;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The host of a site: it holds the lock, the pipe and the sessions, and it leaves when it
/// is told to or when it stays idle too long (decision 0002 B1, B14).
/// </summary>
public sealed class HostServer : IDisposable
{
    // The time between two looks at the idle timeout.
    private static readonly TimeSpan _idleCheck = TimeSpan.FromMilliseconds(500);

    private readonly HostPaths _paths;
    private readonly HostOptions _options;
    private readonly int _processId;
    private readonly TimeProvider _time;
    private readonly HostContext _context;
    private readonly HostQueue _queue;
    private readonly HostBrowserRegistry _browser;
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// Starts the host of a site.
    /// </summary>
    /// <param name="paths">The paths of the site.</param>
    /// <param name="options">The options of the host.</param>
    /// <param name="processId">The process number of the host.</param>
    /// <param name="time">The clock of the host.</param>
    public HostServer(HostPaths paths, HostOptions options, int processId, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);

        _paths = paths;
        _options = options;
        _processId = processId;
        _time = time ?? TimeProvider.System;
        _context = new HostContext(paths, options, processId, _time);
        _queue = new HostQueue(options.BusyWait, _time);

        // The browser of the host comes from the layer that owns the process: a host
        // without a browser knows the commands of the host alone.
        _browser = options.BrowserFactory?.Invoke(options.Profile) is { } made
            ? new HostBrowserRegistry(made.Browser, made.Commands)
            : HostBrowserRegistry.Empty;
    }

    /// <summary>
    /// Runs the host until it is told to stop or until it stays idle too long.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the host.</param>
    /// <returns>The exit code of the host and the line it says on the way out.</returns>
    public async Task<HostOutcome> RunAsync(CancellationToken cancellationToken)
    {
        // A path that is too long for a Unix socket is refused before the pipe is touched:
        // the pipe API would throw, and the tool answers one line instead.
        if (_paths.SocketPathTooLongMessage is { } tooLong)
        {
            return new HostOutcome((int)ExitCode.Unavailable, tooLong);
        }

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            _paths.StateDirectory,
            _options.IsPrivileged,
            _options.StateDirectoryOwner);
        if (!check.IsReady)
        {
            return new HostOutcome((int)check.Code, check.Message);
        }

        HostLock? hostLock = null;
        try
        {
            hostLock = HostLock.TryAcquire(_paths, _processId);
            if (hostLock is null)
            {
                return new HostOutcome((int)ExitCode.Unavailable, AlreadyRunning());
            }

            using HostLog log = new(_paths.LogPath, _time);
            using HostChannel channel = new(_paths, Dispatcher(log), log);

            // The socket file of a dead host goes away; the lock keeps that safe.
            DeleteSocket();
            try
            {
                await RunLoopAsync(channel, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is IOException or SocketException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // The channel broke: the host leaves with a line that says so.
                return new HostOutcome(
                    (int)ExitCode.Unavailable,
                    "the channel of the host failed: " + exception.Message);
            }
        }
        finally
        {
            // The way out of the host is the same everywhere: the channel is closed by the
            // using above, the socket file goes, the lock is free for the next host. A
            // host that never took the lock touches nothing: the socket of the host that
            // holds it stays.
            if (hostLock is not null)
            {
                DeleteSocket();
            }

            hostLock?.Dispose();
        }

        return new HostOutcome((int)ExitCode.Ok, string.Empty);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _browser.Browser?.Dispose();
        _shutdown.Dispose();
        _queue.Dispose();
    }

    // The line a second host says when it finds the lock taken.
    private string AlreadyRunning()
    {
        int processId = HostLock.RunningProcessId(_paths);
        return processId > 0
            ? string.Create(CultureInfo.InvariantCulture, $"host already running (pid {processId})")
            : "host already running";
    }

    // The dispatcher of the host: it reads the requests and runs the commands.
    private HostDispatcher Dispatcher(HostLog log)
    {
        return new(
            _context,
            _queue,
            Commands(),
            log,
            new HostJournal(_paths.StateDirectory, _time),
            _time,
            _shutdown);
    }

    // The commands the host knows; the table grows with the commands of the site layers.
    private Dictionary<string, IHostCommand> Commands()
    {
        PingCommand ping = new();
        StopCommand stop = new();
        MarkCommand mark = new();
        Dictionary<string, IHostCommand> commands = new(StringComparer.Ordinal)
        {
            [ping.Name] = ping,
            [stop.Name] = stop,
            [mark.Name] = mark,
        };

        foreach (IHostCommand command in _browser.Commands)
        {
            commands[command.Name] = command;
        }

        // The commands of the layer come after the commands of the browser: a command of
        // the layer replaces a command of the core that has the same name.
        if (_options.SiteLayer is IHostLayer { } layer && _browser.Browser is { } browser)
        {
            foreach (IHostCommand command in layer.Commands(browser))
            {
                commands[command.Name] = command;
            }
        }

        return commands;
    }

    // The channel and the idle watch run together; both end when the host stops.
    private async Task RunLoopAsync(HostChannel channel, CancellationToken cancellationToken)
    {
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        Task accept = channel.RunAsync(linked.Token);
        Task idle = WatchIdleAsync(linked.Token);

        // The host stops when the channel stops or when the idle watch stops: the other
        // one is cancelled with it, and the host does not wait for the idle timeout when
        // the channel is gone.
        _ = await Task.WhenAny(accept, idle).ConfigureAwait(false);
        await linked.CancelAsync().ConfigureAwait(false);
        await accept.ConfigureAwait(false);
    }

    // The host leaves when no request arrived for the idle timeout.
    private async Task WatchIdleAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_idleCheck, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_context.SinceLastRequest > _options.IdleTimeout)
            {
                await _shutdown.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    // The socket file of a dead host goes away; the lock keeps that safe.
    private void DeleteSocket()
    {
        try
        {
            if (File.Exists(_paths.SocketPath))
            {
                File.Delete(_paths.SocketPath);
            }
        }
        catch (IOException)
        {
            // The next host takes the socket over.
        }
        catch (UnauthorizedAccessException)
        {
            // The next host takes the socket over.
        }
    }
}
