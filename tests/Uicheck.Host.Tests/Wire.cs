using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// The client side of the wire, for tests.
internal static class Wire
{
    public static async Task<HostReply> AskAsync(HostPaths paths, string session, int connectMs, params string[] command)
    {
        return await TryAskAsync(paths, session, connectMs, command)
            ?? throw new InvalidOperationException(
                "the host closed the connection without a reply (the connection was taken, then dropped before an answer)");
    }

    // One command; null when the connection was taken and then closed before a whole reply came back.
    public static async Task<HostReply?> TryAskAsync(HostPaths paths, string session, int connectMs, params string[] command)
    {
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using NamedPipeClientStream pipe = new(".", paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(connectMs, timeout.Token);
        try
        {
            return await HostProtocol.SendAsync(pipe, command[0], command[1..], session, timeout.Token);
        }
        catch (IOException)
        {
            // The connection was reset while the reply was read.
            return null;
        }
    }

    // Sends raw bytes as the body of one frame (with a length header) and reads until the host
    // answers or closes. Returns the number of bytes the host sent back.
    public static async Task<int> SendRawAsync(HostPaths paths, int declaredLength, byte[] body)
    {
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await using NamedPipeClientStream pipe = new(".", paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000, timeout.Token);

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, declaredLength);
        try
        {
            await pipe.WriteAsync(header, timeout.Token);
            await pipe.WriteAsync(body, timeout.Token);
            await pipe.FlushAsync(timeout.Token);
            byte[] buffer = new byte[4096];
            return await pipe.ReadAsync(buffer, timeout.Token);
        }
        catch (IOException)
        {
            // The host dropped the connection while the client was still writing.
            return 0;
        }
    }

    // Reads one reply frame of the host without sending anything: null when the host closed the connection before a
    // whole reply.
    public static async Task<HostReply?> ReadReplyAsync(Stream pipe, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        try
        {
            await pipe.ReadExactlyAsync(header, cancellationToken);
            byte[] body = new byte[BinaryPrimitives.ReadInt32LittleEndian(header)];
            await pipe.ReadExactlyAsync(body, cancellationToken);
            return JsonSerializer.Deserialize<HostReply>(body);
        }
        catch (Exception exception) when (exception is EndOfStreamException or IOException)
        {
            // The host closed the connection without a whole reply.
            return null;
        }
    }
}
