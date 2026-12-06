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

    // The time a dispose waits for the way out of a run that still goes: the steps of the way out
    // of the channel one after the other, the wait for its connections (3 s), the end of the
    // driver of the browser (10 s) and the wait for the clients it told that the host leaves
    // (2 s), and a margin.
    private static readonly TimeSpan _runEnd = TimeSpan.FromSeconds(20);

    private readonly HostPaths _paths;
    private readonly HostOptions _options;
    private readonly int _processId;
    private readonly TimeProvider _time;
    private readonly HostContext _context;
    private readonly HostQueue _queue;
    private readonly HostBrowserRegistry _browser;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Lock _gate = new();
    private int _browserClosed;

    // The end of the run that goes now, null when none was started; set once the run took
    // everything of the host, read by the dispose. Both under the gate, with the mark of the
    // dispose: a run never starts on a disposed host, and a dispose sees every run that started.
    private Task? _running;
    private bool _disposed;

    // The end of the tasks that serve the connections of every run so far, under the gate: a task
    // that outlived the limit of the way out of its run may still use the queue and the token of
    // the stop after the run returned, so the dispose lets go of those only once this ended.
    private Task _served = Task.CompletedTask;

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

    // The number of requests the host has read and decoded and that have not ended yet.
    internal int RequestsTaken => _context.RequestsTaken;

    /// <summary>
    /// Runs the host until it is told to stop or until it stays idle too long.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the host.</param>
    /// <returns>The exit code of the host and the line it says on the way out.</returns>
    /// <exception cref="ObjectDisposedException">The host was disposed.</exception>
    /// <exception cref="InvalidOperationException">A run of the host still goes.</exception>
    public async Task<HostOutcome> RunAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // One run at a time: the dispose stops the run that goes, and a second run would
            // hide the first one from it. A run after one that ended may start. After a run that
            // ended on a stop command or an idle leave the host stays leaving and its stop stays
            // cancelled, so a later run ends at once and serves nothing; after a run that ended
            // otherwise, a later run serves.
            if (_running is { IsCompleted: false })
            {
                throw new InvalidOperationException("the host runs already");
            }

            _running = ended.Task;
        }

        try
        {
            return await RunCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The way out of the run is over: a dispose that waits for it goes on.
            _ = ended.TrySetResult();
        }
    }

    // The run itself: the lock, the channel, the way out.
    private async Task<HostOutcome> RunCoreAsync(CancellationToken cancellationToken)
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
            // using above, the browser closes (in the channel's way out when it ran), the
            // socket file goes, the lock is free for the next host. A host that never took the lock touches nothing: the socket of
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
    /// <remarks>
    /// A run that still goes is stopped first, as a stop does: its way out answers or closes the
    /// connections it serves, closes the browser and frees the lock, and the dispose waits for
    /// it on the thread of the caller, 20 s at most. A run whose way out does not end in time
    /// keeps what it still uses (the token of the stop and the queue are left to it), and the
    /// browser is closed under it. A connection the way out closed after its limit may still be
    /// served by a command that did not heed the stop, also after its run returned: the token of
    /// the stop and the queue go once every such command ended, and stay with one that never
    /// ends; the dispose does not wait for them. A run never starts on a disposed host.
    /// </remarks>
    public void Dispose()
    {
        Task? running;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            running = _running;
        }

        if (running is { IsCompleted: false } && !StopRun(running))
        {
            CloseBrowser();
            return;
        }

        CloseBrowser();

        // The run ended, so the tasks of its connections are all in here: no run starts any more.
        Task served;
        lock (_gate)
        {
            served = _served;
        }

        if (!served.IsCompleted)
        {
            // A command that did not heed the stop still holds a connection: the token of the stop
            // and the queue go when the last such command ended, on its thread.
            _ = served.ContinueWith(
                done =>
                {
                    _ = done.Exception;
                    _shutdown.Dispose();
                    _queue.Dispose();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }

        // A failure of a task that served a connection is read here.
        _ = served.Exception;
        _shutdown.Dispose();
        _queue.Dispose();
    }

    // Keeps the end of the tasks that serve the connections of a run, along with those of the runs
    // before it.
    private void KeepServed(Task served)
    {
        lock (_gate)
        {
            _served = Task.WhenAll(_served, served);
        }
    }

    // Stops the run that still goes and waits for its way out within the bound, on the thread of
    // the caller. The stop runs its callbacks on the pool, so no part of the way out runs on
    // this thread; the wait covers both the stop and the way out. True when the run ended.
    private bool StopRun(Task running)
    {
        Task stopped = _shutdown.CancelAsync();
        return ((IAsyncResult)Task.WhenAll(stopped, running)).AsyncWaitHandle.WaitOne(_runEnd);
    }

    // Closes the browser of the host once: a host that ran closes it on its way out (on the
    // thread of the way out of its channel), a host that never ran closes it in its dispose. A browser that fails to close never fails the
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
            // The browser closes inside the way out of the channel, while the channel still
            // tells the clients that come that the host leaves: the socket stays until the
            // browser is gone, and no client starts a host that loses the lock to this one.
            try
            {
                await channel.CloseAsync(() => CloseBrowser()).ConfigureAwait(false);
            }
            finally
            {
                // The connections of the run may outlive it: the dispose lets go of what they use
                // only once they ended.
                KeepServed(channel.Served);
            }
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

            // A stop whose connection did not end the run (its client went away) ends it here.
            if (_context.StopRequested || _context.LeaveIfIdle(_options.IdleTimeout))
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
