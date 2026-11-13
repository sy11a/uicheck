using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A pipe server in the place of the host, for the tests of the client: it takes one client, reads its request
// and writes back the bytes the test gives, or nothing at all. The pipe stays open until dispose.
internal sealed class FakeHost : IAsyncDisposable
{
    private readonly NamedPipeServerStream _pipe;

    public FakeHost(HostPaths paths)
    {
        _pipe = new NamedPipeServerStream(
            paths.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }

    // One frame: a length header that says the declared length, then the body.
    public static byte[] Frame(int declaredLength, byte[] body)
    {
        byte[] frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, declaredLength);
        body.CopyTo(frame, 4);
        return frame;
    }

    // One frame whose body is that text.
    public static byte[] Frame(string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        return Frame(body.Length, body);
    }

    // Waits for the client and reads its whole request frame.
    public async Task<byte[]> AcceptAsync(CancellationToken cancellationToken)
    {
        await _pipe.WaitForConnectionAsync(cancellationToken);
        byte[] header = new byte[4];
        await _pipe.ReadExactlyAsync(header, cancellationToken);
        byte[] body = new byte[BinaryPrimitives.ReadInt32LittleEndian(header)];
        await _pipe.ReadExactlyAsync(body, cancellationToken);
        return body;
    }

    // Writes raw bytes back to the client.
    public async Task WriteAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        await _pipe.WriteAsync(bytes, cancellationToken);
        await _pipe.FlushAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync() => await _pipe.DisposeAsync();
}
