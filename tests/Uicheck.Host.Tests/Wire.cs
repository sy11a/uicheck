using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// The client side of the wire, for tests.
internal static class Wire
{
    public static async Task<HostReply> AskAsync(HostPaths paths, string session, params string[] command) =>
        await AskAsync(paths, session, 10_000, command);

    public static async Task<HostReply> AskAsync(HostPaths paths, string session, int connectMs, params string[] command)
    {
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using NamedPipeClientStream pipe = new(".", paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(connectMs, timeout.Token);
        HostReply? reply = await HostProtocol.SendAsync(pipe, command[0], command[1..], session, timeout.Token);
        return reply ?? throw new InvalidOperationException("the host did not answer");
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

    public static async Task<int> SendJsonAsync(HostPaths paths, string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        return await SendRawAsync(paths, body.Length, body);
    }
}
