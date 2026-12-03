using System.IO.Pipes;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// A raw client of the host: it connects, then sends one command, and its reply comes when the host answers. The reply
// is null when the host closed the connection without one.
internal sealed class ChannelClient : IAsyncDisposable
{
    // The time a closing client gives its exchange to end before its connection goes.
    private static readonly TimeSpan _closeWait = TimeSpan.FromSeconds(5);

    private readonly NamedPipeClientStream _pipe;
    private readonly TaskCompletionSource<HostReply?> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ChannelClient(HostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _pipe = new NamedPipeClientStream(".", paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    }

    // Whether the exchange ended: a reply, a connection closed without one, or a failure.
    public bool HasEnded => _reply.Task.IsCompleted;

    // Connects to the host, then sends the command; done once the socket took the connection, before the host serves
    // it. The reply comes later.
    public async Task SendAsync(string command, CancellationToken cancellationToken)
    {
        await _pipe.ConnectAsync(10_000, cancellationToken);
        _ = ExchangeAsync(command, cancellationToken);
    }

    // Whether the exchange ends within the window, and its reply: null when the host closed the connection without
    // one, when the exchange failed or was cut off by its limit, or when it still runs after the window.
    public async Task<(bool Ended, HostReply? Reply)> EndWithinAsync(TimeSpan window)
    {
        try
        {
            return (true, await _reply.Task.WaitAsync(window, TimeProvider.System, TestContext.Current.CancellationToken));
        }
        catch (TimeoutException)
        {
            return (false, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The exchange ended with a failure, or was cut off by its limit.
            return (true, null);
        }
    }

    // The exchange ends, within a short wait, before the connection goes.
    public async ValueTask DisposeAsync()
    {
        _ = await EndWithinAsync(_closeWait);
        await _pipe.DisposeAsync();
    }

    private async Task ExchangeAsync(string command, CancellationToken cancellationToken)
    {
        try
        {
            _ = _reply.TrySetResult(await HostProtocol.SendAsync(_pipe, command, [], "default", cancellationToken));
        }
        catch (IOException)
        {
            // The host reset the connection: no reply.
            _ = _reply.TrySetResult(null);
        }
        catch (OperationCanceledException exception)
        {
            _ = _reply.TrySetCanceled(exception.CancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _ = _reply.TrySetException(exception);
        }
    }
}
