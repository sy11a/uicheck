using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;

namespace Uicheck.Core.Host;

// The channel of the host: the pipe the clients talk to. The host makes
// one server instance per connection it serves, so a client that waits does not hold the
// others up.
internal sealed class HostChannel : IDisposable
{
    // The number of server instances the pipe takes: the most the pipe allows.
    private const int ServerInstances = NamedPipeServerStream.MaxAllowedServerInstances;

    // The number of connections the host serves at the same time. The pipe counts the
    // instances it has open and says that all of them are busy when the host asks for one
    // more than it may have; the host waits for a free connection instead of dying. The
    // instances open at once are these connections and the listening instance of the
    // channel, with its replacement while a broken one goes back: well under the limit of
    // the pipe.
    private const int MaxConnections = 100;

    // The number of failures in a row the host takes before it gives up: a pipe that
    // breaks again and again is a pipe that is not there any more. A pass of the accept loop
    // counts as a failure when the pipe breaks or gives no instance, while the channel makes
    // its listening instance, waits for a client or makes the next instance after it took
    // one. Only a pass that ends with a client taken and the next instance open sets the
    // count back to zero. A pass that took a client and then got no next instance counts as
    // a failure: the client is served, but the pipe gave no instance, and a pipe that gives
    // none again and again is a pipe that is not there any more.
    private const int MaxFailures = 10;

    // The time the host waits after a failure before it asks the pipe for a new instance.
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(50);

    // The time the host waits on its way out for the connections it still serves: past it the
    // connections still open are closed, and their clients see the host gone.
    private static readonly TimeSpan _closeLimit = TimeSpan.FromSeconds(3);

    // The time the way out waits for the clients it told that the host leaves: each answer has a
    // bound of its own (1 s), and this one holds past it.
    private static readonly TimeSpan _toldLimit = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);
    private readonly HostPaths _paths;
    private readonly HostDispatcher _dispatcher;
    private readonly HostLog _log;
    private NamedPipeServerStream? _listener;

    // The tasks that serve the connections the channel took. Only the accept loop adds to it
    // (one pass at a time) and drops the ended ones; the way out reads it once the accept loop
    // ended, when no task is added any more: the list needs no lock.
    private readonly List<Task> _serving = [];

    // The connections handed to a serving task and not yet given back: each is added before its
    // task starts and removed by that task when it is done, so a removal never comes before its
    // add. The way out closes the ones still here after its limit.
    private readonly ConcurrentDictionary<NamedPipeServerStream, byte> _open = new();

    // Whether the listening instance holds a connection already: it keeps it when it breaks.
    private bool _slotHeld;

    // The end of the tasks that serve the connections the channel took: set by the way out, once
    // the accept loop ended and no task is added any more. A task past the limit of the way out
    // may still use the queue and the stop of the host after the run returned; the host keeps
    // those until this ends.
    public Task Served { get; private set; } = Task.CompletedTask;

    // Starts the channel of a host.
    public HostChannel(HostPaths paths, HostDispatcher dispatcher, HostLog log)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);

        _paths = paths;
        _dispatcher = dispatcher;
        _log = log;
    }

    // Takes the connections of the clients until the host stops. A failure on one
    // connection never takes the host with it: the instance goes back, the host says so
    // in one line and asks the pipe for another instance.
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        int failures = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (!await AcceptAsync(cancellationToken).ConfigureAwait(false))
                    {
                        // The host stops while it waits for a client.
                        return;
                    }

                    failures = 0;
                }
                catch (Exception exception) when (IsChannelFailure(exception))
                {
                    // The instance is broken, or the pipe gave no next one: the broken one goes
                    // back to the host, which keeps the connections it already serves, and the
                    // channel asks for a listening instance at once, so the pipe is not left
                    // without one while the host waits. The connection the instance held stays
                    // with the channel for the next instance.
                    await ReleaseAsync(cancellationToken).ConfigureAwait(false);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        // The host leaves: the failure is part of the leaving.
                        return;
                    }

                    // The kind of the failure, never its text: the text may hold a path.
                    failures++;
                    _log.WriteNote(string.Create(
                        CultureInfo.InvariantCulture,
                        $"the channel failed {failures} times in a row: {exception.GetType()}"));
                    if (failures >= MaxFailures)
                    {
                        // The pipe is not there any more: the host leaves with the failure.
                        throw;
                    }

                    await Task.Delay(_retryDelay, TimeProvider.System, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The host stops: the channel stops with it. The listening instance stays open:
            // the way out (CloseAsync) takes it over, so the pipe keeps an instance while the
            // host leaves, and the dispose of the channel ends it when no way out came. The
            // instances that serve a client go when their client is answered.
        }
    }

    // Takes one client and hands it to a task that serves it; false when the host stops
    // while it waits. The channel always holds one listening instance of its own, from the
    // first pass until the host stops, and makes the next one before it hands an accepted
    // one to its client. On Unix the pipe closes its listening socket, with the clients that
    // wait in it, and deletes the socket file when its last instance goes: with one instance
    // always open, a client that connects while every connection is busy waits, connected,
    // until one is free. The listening instance holds a connection of its own before it
    // takes a client, so the channel waits for a free connection with the instance open.
    private async Task<bool> AcceptAsync(CancellationToken cancellationToken)
    {
        _listener ??= NextListener();

        // A connection of its own: the host waits for a free one before it takes the next
        // client, while the listening instance stays open.
        if (!_slotHeld)
        {
            await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
            _slotHeld = true;
        }

        if (!await WaitForClientAsync(_listener, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // The instance and its connection belong to the client that is here. The next
        // instance is there before the client is served, so the pipe never runs out of
        // instances while the host runs; the client is served even when the pipe gives no
        // next instance.
        NamedPipeServerStream accepted = _listener;
        _listener = null;
        _slotHeld = false;
        try
        {
            _listener = NextListener();
        }
        finally
        {
            // The channel keeps the task that serves the client, so the host waits for it on
            // its way out; the tasks that ended go from the list.
            _ = _open.TryAdd(accepted, 0);
            _ = _serving.RemoveAll(static task => task.IsCompleted);
            _serving.Add(Task.Run(
                async () => await ServeAsync(accepted, cancellationToken).ConfigureAwait(false),
                CancellationToken.None));
        }

        return true;
    }

    // The way out of the channel, once its accept loop ended and the host stops: no client is
    // taken into a command any more. The connections it serves end with the stop of the host (a
    // client whose request did not begin is told that the host leaves); the channel waits for
    // them within its limit, then closes the ones still open, so no client waits on a host that
    // is gone. A serving task that does not end then goes on alone, its connection closed, and
    // its failure is read when it comes. Then the host's last step before it lets go of the
    // socket runs (the close of its browser, given as whileLeaving, on this thread, within its
    // own bound). For the whole way out, the accept loop of the way out takes the clients that
    // connect and tells each that the host leaves (see LeaveAsync), so no client waits in the
    // backlog of the socket until its last instance goes and is reset there, and no client finds
    // the socket gone while the host still holds its lock. The accept loop of the way out stops
    // in any case, also when a step before it throws. The run of the host calls it once its
    // accept loop ended, and disposes the channel only after it: the accept loop of the way out
    // alone touches the listening instance meanwhile, on the pool.
    public async Task CloseAsync(Action whileLeaving)
    {
        ArgumentNullException.ThrowIfNull(whileLeaving);
        using CancellationTokenSource leaving = new();
        Task leave = LeaveAsync(leaving.Token);
        try
        {
            await CloseServedAsync().ConfigureAwait(false);
            whileLeaving();
        }
        finally
        {
            // The accept loop of the way out ends, and the clients it told end within their
            // bound.
            await leaving.CancelAsync().ConfigureAwait(false);
            await leave.ConfigureAwait(false);
        }
    }

    // Waits for the connections the channel serves within the limit, and closes the ones still
    // open past it.
    private async Task CloseServedAsync()
    {
        Task served = Task.WhenAll(_serving);
        Served = served;
        Task first = await Task
            .WhenAny(served, Task.Delay(_closeLimit, TimeProvider.System, CancellationToken.None))
            .ConfigureAwait(false);
        if (first != served)
        {
            _log.WriteNote("connections still served at the stop are closed");
            foreach (NamedPipeServerStream pipe in _open.Keys)
            {
                await ClosePipeAsync(pipe).ConfigureAwait(false);
            }
        }

        // A serving task that failed has its failure read, now or when it ends.
        _ = served.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The accept loop of the way out, until the token stops it: it takes every client that
    // connects while the host leaves, tells it that the host leaves (HostProtocol.Leaving, exit
    // 3) and runs nothing of it; the client runs its command again with the next host. Its
    // listening instance is a fresh one, open before the instance of the accept loop goes, so
    // the pipe keeps an instance all the time. The answers run on the pool, each within its own
    // bound; the loop waits for them within its limit once it stopped. A pipe that breaks or
    // gives no instance ends the loop: the clients that come then see the host gone, as they
    // did before. It never throws.
    private async Task LeaveAsync(CancellationToken cancellationToken)
    {
        List<Task> told = [];
        try
        {
            // The instance of the accept loop is let go of once the fresh one is open (or the pipe
            // gave none).
            NamedPipeServerStream? old = _listener;
            _listener = null;
            try
            {
                _listener = NextListener();
            }
            finally
            {
                if (old is not null)
                {
                    await LetGoAsync(old, told, cancellationToken).ConfigureAwait(false);
                }
            }

            while (await WaitForClientAsync(_listener, cancellationToken).ConfigureAwait(false))
            {
                // The next instance is open before the client is told, as in the accept loop of
                // the run: the pipe never runs out of instances while the host leaves. The
                // client is told even when the pipe gives no next instance.
                NamedPipeServerStream accepted = _listener;
                _listener = null;
                try
                {
                    _listener = NextListener();
                }
                finally
                {
                    told.Add(Task.Run(
                        async () => await HostDispatcher.LeavingAsync(accepted, readRequest: true).ConfigureAwait(false),
                        CancellationToken.None));
                }
            }
        }
        catch (Exception exception) when (IsChannelFailure(exception))
        {
            // The pipe gives no instance any more: the clients that come now see the host gone.
            _log.WriteNote("the channel failed while the host left: " + exception.GetType());
        }
        finally
        {
            if (_listener is not null)
            {
                await ClosePipeAsync(_listener).ConfigureAwait(false);
                _listener = null;
            }
        }

        await WaitToldAsync(told).ConfigureAwait(false);
    }

    // Lets go of the instance of the accept loop on the way out. On Unix it closes: the instances
    // share one listening socket, and a cancelled wait took no client from it. On Windows each
    // instance is a pipe of its own that a client may still connect to after its wait was
    // cancelled (an instance takes a connect without a wait, and the next wait finds the client
    // there): the way out takes it over and tells such a client that the host leaves, rather than
    // close the pipe under it; the answer joins the ones the way out waits for.
    private static async Task LetGoAsync(
        NamedPipeServerStream old,
        List<Task> told,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            await ClosePipeAsync(old).ConfigureAwait(false);
            return;
        }

        told.Add(Task.Run(
            async () => await TakeOverAsync(old, cancellationToken).ConfigureAwait(false),
            CancellationToken.None));
    }

    // The instance of the accept loop, taken over by the way out (Windows): a client that is
    // connected to it already, or that connects while the host leaves, is told that the host
    // leaves; the instance closes when the token stops the way out. It never throws.
    private static async Task TakeOverAsync(NamedPipeServerStream instance, CancellationToken cancellationToken)
    {
        bool connected;
        try
        {
            connected = await WaitForClientAsync(instance, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsChannelFailure(exception) || exception is InvalidOperationException)
        {
            // The instance is broken, or the pipe holds it in a state that takes no client.
            connected = false;
        }

        if (connected)
        {
            // The answer closes the instance.
            await HostDispatcher.LeavingAsync(instance, readRequest: true).ConfigureAwait(false);
            return;
        }

        await ClosePipeAsync(instance).ConfigureAwait(false);
    }

    // Waits for the clients the way out told that the host leaves: they end within their own
    // bound, and the wait holds past it, never longer.
    private static async Task WaitToldAsync(List<Task> told)
    {
        Task answered = Task.WhenAll(told);
        _ = await Task
            .WhenAny(answered, Task.Delay(_toldLimit, TimeProvider.System, CancellationToken.None))
            .ConfigureAwait(false);
        _ = answered.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Closes a connection that is still served at the way out: its task is past the limit,
    // and its next read or write fails and ends it.
    private static async Task ClosePipeAsync(NamedPipeServerStream pipe)
    {
        try
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (IsChannelFailure(exception))
        {
            // The connection is gone already.
        }
    }

    // The channel ends with the host.
    public void Dispose()
    {
        _listener?.Dispose();
        _listener = null;
        _slots.Dispose();
    }

    // Waits for a client on the instance; false when the host stops while it waits.
    private static async Task<bool> WaitForClientAsync(
        NamedPipeServerStream listener,
        CancellationToken cancellationToken)
    {
        try
        {
            await listener.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            // The host stops while it waits for a client.
            return false;
        }
    }

    // Makes sure the channel holds a listening instance after a failure. A broken listening
    // instance goes back to the host once the next one is open, so the pipe keeps an instance
    // while the host runs; this holds as well when the failure left no instance. A host that
    // stops asks for none. When the pipe gives none, the next pass asks again.
    private async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        NamedPipeServerStream? broken = _listener;
        _listener = null;
        try
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _listener = NextListener();
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException)
        {
            // The next pass asks the pipe again.
        }
        finally
        {
            if (broken is not null)
            {
                await broken.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // A failure of the pipe that breaks one instance and leaves the host running. The pipe on
    // Unix is a socket and may fail with the error of the socket.
    private static bool IsChannelFailure(Exception exception) =>
        exception is IOException or SocketException or UnauthorizedAccessException or ObjectDisposedException;

    // Answers one client and gives the connection back to the host.
    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            await _dispatcher.ServeAsync(pipe, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The dispatcher closed the connection: the way out has nothing to close here.
            _ = _open.TryRemove(pipe, out _);
            try
            {
                _ = _slots.Release();
            }
            catch (ObjectDisposedException)
            {
                // The host left while the client was served.
            }
        }
    }

    // A server instance of the pipe; only the user of the site may talk to it.
    private NamedPipeServerStream NextListener()
    {
        NamedPipeServerStream listener = new(
            _paths.PipeName,
            PipeDirection.InOut,
            ServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        RestrictToOwner();
        return listener;
    }

    // The socket file of the pipe belongs to the user alone.
    private void RestrictToOwner()
    {
        if (OperatingSystem.IsWindows() || !File.Exists(_paths.SocketPath))
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(_paths.SocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException)
        {
            // The state directory keeps the socket away from the others anyway.
        }
        catch (UnauthorizedAccessException)
        {
            // The state directory keeps the socket away from the others anyway.
        }
    }
}
