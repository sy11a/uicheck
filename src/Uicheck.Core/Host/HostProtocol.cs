using System.Buffers.Binary;
using System.Text.Json;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The wire of the host: one request per connection, a length and the JSON of the request,
/// the same for the reply.
/// </summary>
public static class HostProtocol
{
    /// <summary>
    /// The largest frame the host takes; a bigger one drops the connection.
    /// </summary>
    public const int MaxFrame = 1024 * 1024;

    /// <summary>
    /// The line of the client when the reply of the host is not a reply: a frame over the
    /// cap of the host, or bytes that are not the JSON of a reply.
    /// </summary>
    public const string MalformedReply = "host reply malformed";

    /// <summary>
    /// The line of a host that leaves (its idle time ran out, or it stops) to a client whose
    /// request it took no more: the command did not run, and runs again with the next host.
    /// </summary>
    public const string Leaving = "host leaving: run the command again";

    // The number of bytes of the length that leads a frame.
    private const int HeaderLength = 4;

    /// <summary>
    /// Sends one request over a pipe and reads the reply of the host. The reply is checked
    /// the way the host checks a request: a frame over the cap, or a frame that is not the
    /// JSON of a reply with a line and a known exit code, gives the fixed line of a
    /// malformed reply instead of an exception.
    /// </summary>
    /// <param name="stream">The pipe of the host.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="cancellationToken">The token that stops the call.</param>
    /// <returns>The reply of the host, or null when it closed the pipe before a whole reply.</returns>
    public static async Task<HostReply?> SendAsync(
        Stream stream,
        string command,
        IReadOnlyList<string> args,
        string session,
        CancellationToken cancellationToken)
    {
        byte[] payload = EncodeRequest(command, args, session);
        try
        {
            await WriteFrameAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The host closed the pipe before it had the whole request: nothing came back.
            return null;
        }

        (FrameStatus status, byte[]? reply) = await ReadCheckedFrameAsync(stream, cancellationToken).ConfigureAwait(false);
        if (status is FrameStatus.Closed)
        {
            return null;
        }

        HostReply? decoded = status is FrameStatus.Read ? DecodeReply(reply!) : null;
        if (decoded is null || decoded.Line is null || !Enum.IsDefined((ExitCode)decoded.Code))
        {
            // The reply is not one of the host: the client says so in a fixed line.
            return new HostReply(MalformedReply, (int)ExitCode.Unavailable);
        }

        return decoded;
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
        (FrameStatus status, byte[]? payload) =
            await ReadCheckedFrameAsync(stream, cancellationToken).ConfigureAwait(false);
        return status is FrameStatus.Read ? payload : null;
    }

    // Reads one frame of the pipe and tells a frame over the cap from a pipe that closed.
    private static async Task<(FrameStatus Status, byte[]? Payload)> ReadCheckedFrameAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderLength];
        if (!await ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return (FrameStatus.Closed, null);
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxFrame)
        {
            return (FrameStatus.TooBig, null);
        }

        byte[] payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false))
        {
            return (FrameStatus.Closed, null);
        }

        return (FrameStatus.Read, payload);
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

    // Reads until the buffer is full; false when the other end went away. A pipe that
    // breaks before the first byte went away too.
    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            }
            catch (IOException) when (offset is 0)
            {
                // The other end broke the pipe before it sent anything.
                return false;
            }

            if (read is 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    // What the read of a frame found: a whole frame, a pipe that closed before it, or a
    // length over the cap.
    private enum FrameStatus
    {
        Read,
        Closed,
        TooBig,
    }
}
