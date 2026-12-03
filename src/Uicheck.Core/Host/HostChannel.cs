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

    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);
    private readonly HostPaths _paths;
    private readonly HostDispatcher _dispatcher;
    private readonly HostLog _log;
    private NamedPipeServerStream? _listener;

    // Whether the listening instance holds a connection already: it keeps it when it breaks.
    private bool _slotHeld;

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
            // The host stops: the channel stops with it.
        }
        finally
        {
            // The listening instance goes with the channel; the instances that serve a
            // client go when their client is answered.
            if (_listener is not null)
            {
                await _listener.DisposeAsync().ConfigureAwait(false);
                _listener = null;
            }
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
            _ = Task.Run(
                async () => await ServeAsync(accepted, cancellationToken).ConfigureAwait(false),
                CancellationToken.None);
        }

        return true;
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
