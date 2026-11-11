using System.Buffers.Binary;
using System.Text.Json;

namespace Uicheck.Core.Host;

/// <summary>
/// The wire of the host: one request per connection, a length and the JSON of the request,
/// the same for the reply (decision 0002 B1).
/// </summary>
public static class HostProtocol
{
    /// <summary>
    /// The largest frame the host takes; a bigger one drops the connection.
    /// </summary>
    public const int MaxFrame = 1024 * 1024;

    // The number of bytes of the length that leads a frame.
    private const int HeaderLength = 4;

    /// <summary>
    /// Sends one request over a pipe and reads the reply of the host.
    /// </summary>
    /// <param name="stream">The pipe of the host.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="cancellationToken">The token that stops the call.</param>
    /// <returns>The reply of the host, or null when it did not answer.</returns>
    public static async Task<HostReply?> SendAsync(
        Stream stream,
        string command,
        IReadOnlyList<string> args,
        string session,
        CancellationToken cancellationToken)
    {
        byte[] payload = EncodeRequest(command, args, session);
        await WriteFrameAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        byte[]? reply = await ReadFrameAsync(stream, cancellationToken).ConfigureAwait(false);
        return reply is null ? null : DecodeReply(reply);
    }

    // The bytes of the request of a command.
    internal static byte[] EncodeRequest(string command, IReadOnlyList<string> args, string session)
    {
        List<string> all = [command];
        all.AddRange(args);
        return JsonSerializer.SerializeToUtf8Bytes(new HostRequest([.. all], session));
    }

    // The request of a client: null when the bytes are not a request the host can serve.
    internal static HostRequest? DecodeRequest(byte[] payload)
    {
        try
        {
            HostRequest? request = JsonSerializer.Deserialize<HostRequest>(payload);
            if (request is null || request.Args is null || request.Session is null)
            {
                // A request without arguments or without a session is not a request.
                return null;
            }

            return request;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The bytes of the reply of the host.
    internal static byte[] EncodeReply(HostReply reply) =>
        JsonSerializer.SerializeToUtf8Bytes(reply);

    // The reply of the host.
    internal static HostReply? DecodeReply(byte[] payload)
    {
        try
        {
            return JsonSerializer.Deserialize<HostReply>(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Reads one frame of the pipe; null when the frame is too big or the client went away.
    internal static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderLength];
        if (!await ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxFrame)
        {
            return null;
        }

        byte[] payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return payload;
    }

    // Writes one frame of the pipe.
    internal static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    // Reads until the buffer is full; false when the client went away.
    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read is 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }
}
