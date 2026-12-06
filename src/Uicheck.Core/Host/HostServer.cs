using System.Globalization;
using System.Net.Sockets;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The host of a site: it holds the lock, the pipe and the sessions, and it leaves when it
/// is told to or when it stays idle too long.
/// </summary>
public sealed class HostServer : IDisposable
{
    // The line of a host that cannot write the file of its process number.
    private const string PidNotWritten = "the host could not write its process number";

    // The time between two looks at the idle timeout.
    private static readonly TimeSpan _idleCheck = TimeSpan.FromMilliseconds(500);

    // The names a command of a layer may take although the core may know them: the map of
    // the site. Any other name the core knows stays the command of the
    // core, and a layer that takes one fails the start of the host.
    private static readonly string[] _layerNames = ["map"];

    private readonly HostPaths _paths;
    private readonly HostOptions _options;
    private readonly int _processId;
    private readonly TimeProvider _time;
    private readonly HostContext _context;
    private readonly HostQueue _queue;
    private readonly HostBrowserRegistry _browser;
    private readonly CancellationTokenSource _shutdown = new();
    private int _browserClosed;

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
        if (Refuse(out Dictionary<string, IHostCommand>? commands) is { } refused)
        {
            return refused;
        }

        HostLock? hostLock = null;
        try
        {
            hostLock = HostLock.TryAcquire(_paths, _processId, out bool pidFailed);
            if (hostLock is null)
            {
                // A host whose process number cannot be written is a host the clients
                // cannot find: it does not start, and the lock already went back.
                return new HostOutcome(
                    (int)ExitCode.Unavailable,
                    pidFailed ? PidNotWritten : AlreadyRunning());
            }

            using HostLog log = new(_paths.LogPath, _time);
            _context.Log = log;
            using HostChannel channel = new(_paths, Dispatcher(log, commands!), log);

            // The socket file of a dead host goes away; the lock keeps that safe.
            DeleteSocket();
            try
            {
                await RunLoopAsync(channel, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is IOException or SocketException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // The channel broke: the host leaves with a line that says so. The line
                // names the kind of the failure and never its text: the text may hold a
                // path of the disk.
                return new HostOutcome(
                    (int)ExitCode.Unavailable,
                    "the channel of the host failed: " + exception.GetType());
            }
        }
        finally
        {
            // The way out of the host is the same everywhere: the channel is closed by the
            // using above, the browser closes, the socket file goes, the lock is free for
            // the next host. A host that never took the lock touches nothing: the socket of
            // the host that holds it stays. The browser closes while the host still holds
            // the lock: a stop returns once the old browser is gone, and no new host
            // starts next to it. The file of the process number goes before the lock:
            // once the lock is free, the file belongs to the next host.
            if (hostLock is not null)
            {
                CloseBrowser();
                DeleteSocket();
                DeleteFile(_paths.PidPath);
            }

            hostLock?.Dispose();
        }

        return new HostOutcome((int)ExitCode.Ok, string.Empty);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        CloseBrowser();
        _shutdown.Dispose();
        _queue.Dispose();
    }

    // Closes the browser of the host once: a host that ran closes it on its way out, a
    // host that never ran closes it here. A browser that fails to close never fails the
    // way out of the host: the process of the host ends anyway.
    private void CloseBrowser()
    {
        if (Interlocked.Exchange(ref _browserClosed, 1) is not 0)
        {
            return;
        }

        try
        {
            _browser.Browser?.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The browser is left to the end of the process.
        }
    }

    // The checks before the lock: null, with the table of the commands, when the host may
    // start; the outcome of the host otherwise.
    private HostOutcome? Refuse(out Dictionary<string, IHostCommand>? commands)
    {
        commands = null;

        // A path that is too long for a Unix socket is refused before the pipe is touched:
        // the pipe API would throw, and the tool answers one line instead.
        if (_paths.SocketPathTooLongMessage is { } tooLong)
        {
            return new HostOutcome((int)ExitCode.Unavailable, tooLong);
        }

        // The layer gets the profile of the site before the first command, and its commands
        // join the table: a layer that is refused fails the start of the host.
        (commands, string? refusal) = StartCommands();
        if (commands is null)
        {
            return new HostOutcome((int)ExitCode.Usage, refusal!);
        }

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            _paths.StateDirectory,
            _options.IsPrivileged,
            _options.StateDirectoryOwner);
        return check.IsReady ? null : new HostOutcome((int)check.Code, check.Message);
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
    private HostDispatcher Dispatcher(HostLog log, Dictionary<string, IHostCommand> commands)
    {
        return new(
            _context,
            _queue,
            commands,
            log,
            new HostJournal(_paths.StateDirectory, _time),
            _time,
            _shutdown);
    }

    // Gives the layer of the site the profile of the site, then makes the table of the
    // commands: null, with the line of the start, when the layer serves another site or a
    // command of it takes a name of the core or a name taken twice. A layer without a profile gets no command of
    // the browser: the commands refuse a site without a profile.
    private (Dictionary<string, IHostCommand>? Commands, string? Refusal) StartCommands()
    {
        if (_options.SiteLayer is { } layer && _options.Profile is { } profile && !layer.ForSite(profile))
        {
            return (null, "the layer serves another site");
        }

        return Commands();
    }

    // The commands the host knows; the table grows with the commands of the site layers.
    // Null, with the line of the start, when a command of the layer takes a name of the
    // core that is not one a layer may take, or a name another command of the layer took.
    private (Dictionary<string, IHostCommand>? Commands, string? Refusal) Commands()
    {
        PingCommand ping = new();
        StopCommand stop = new();
        MarkCommand mark = new();
        EndCommand end = new();
        Dictionary<string, IHostCommand> commands = new(StringComparer.Ordinal)
        {
            [ping.Name] = ping,
            [stop.Name] = stop,
            [mark.Name] = mark,
            [end.Name] = end,
        };

        foreach (IHostCommand command in _browser.Commands)
        {
            commands[command.Name] = command;
        }

        // The commands of the layer come after the commands of the browser: a command of
        // the layer replaces a command of the core only under a name of the list.
        if (_options.SiteLayer is IHostLayer { } layer && _browser.Browser is { } browser)
        {
            HashSet<string> named = [with(StringComparer.Ordinal)];
            foreach (IHostCommand command in layer.Commands(browser))
            {
                if (!named.Add(command.Name))
                {
                    return (null, "layer command named twice: " + command.Name);
                }

                if (commands.ContainsKey(command.Name) && !_layerNames.Contains(command.Name, StringComparer.Ordinal))
                {
                    return (null, "layer command takes a core name: " + command.Name);
                }

                commands[command.Name] = command;
            }
        }

        return (commands, null);
    }

    // The channel and the idle watch run together; both end when the host stops. The
    // connections the channel still serves are answered or closed before the run returns:
    // the browser, the socket file and the lock go only after them, and no client waits on a
    // host that left.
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
        try
        {
            await accept.ConfigureAwait(false);
        }
        finally
        {
            // The accept loop ended, so no connection is taken any more.
            await channel.CloseAsync().ConfigureAwait(false);
        }
    }

    // The host leaves when no request is in flight and none was answered for the idle
    // timeout: a long command never ends the host under it.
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

            if (_context.LeaveIfIdle(_options.IdleTimeout))
            {
                await _shutdown.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    // The socket file of a dead host goes away; the lock keeps that safe.
    private void DeleteSocket() => DeleteFile(_paths.SocketPath);

    // A file of the host goes away; the next host takes it over when it cannot.
    private static void DeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The next host takes the file over.
        }
        catch (UnauthorizedAccessException)
        {
            // The next host takes the file over.
        }
    }
}
