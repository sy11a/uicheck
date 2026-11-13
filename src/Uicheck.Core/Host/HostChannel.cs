using System.Globalization;
using System.IO.Pipes;

namespace Uicheck.Core.Host;

// The channel of the host: the pipe the clients talk to (decision 0002 B1). The host makes
// one server instance per connection it serves, so a client that waits does not hold the
// others up.
internal sealed class HostChannel : IDisposable
{
    // The number of server instances the pipe takes: the most the pipe allows.
    private const int ServerInstances = NamedPipeServerStream.MaxAllowedServerInstances;

    // The number of connections the host serves at the same time. The pipe counts the
    // instances it has open and says that all of them are busy when the host asks for one
    // more than it may have; the host waits for a free connection instead of dying. The
    // number stays well under the limit of the pipe.
    private const int MaxConnections = 100;

    // The number of failures in a row the host takes before it gives up: a pipe that
    // breaks again and again is a pipe that is not there any more.
    private const int MaxFailures = 10;

    // The time the host waits after a failure before it asks the pipe for a new instance.
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(50);

    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);
    private readonly HostPaths _paths;
    private readonly HostDispatcher _dispatcher;
    private readonly HostLog _log;
    private NamedPipeServerStream? _listener;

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
                // A connection of its own: the host waits for a free one before it asks the
                // pipe for another instance.
                await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                NamedPipeServerStream? listener = null;
                try
                {
                    listener = NextListener();
                    _listener = listener;

                    if (!await WaitForClientAsync(listener, cancellationToken).ConfigureAwait(false))
                    {
                        // The host stops while it waits for a client.
                        await ReleaseAsync(listener).ConfigureAwait(false);
                        return;
                    }

                    // The instance belongs to the client that is here; the channel waits for
                    // the next one.
                    _listener = null;
                    failures = 0;
                    _ = Task.Run(
                        async () => await ServeAsync(listener, cancellationToken).ConfigureAwait(false),
                        CancellationToken.None);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    // The instance is broken: it goes back to the host, which keeps the
                    // connections it already serves.
                    await ReleaseAsync(listener).ConfigureAwait(false);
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

    // The instance goes back to the host: the listener is closed and the slot is free.
    private async Task ReleaseAsync(NamedPipeServerStream? listener)
    {
        _listener = null;
        if (listener is not null)
        {
            await listener.DisposeAsync().ConfigureAwait(false);
        }

        try
        {
            _ = _slots.Release();
        }
        catch (ObjectDisposedException)
        {
            // The host left while the connection was given back.
        }
    }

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

    // The socket file of the pipe belongs to the user alone (decision 0002 B14).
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
