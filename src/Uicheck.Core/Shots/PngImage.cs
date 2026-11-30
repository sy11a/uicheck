using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Uicheck.Core.Shots;

// A picture of the shot command, decoded with the base library alone: 8 bits per channel,
// RGB or RGBA, not interlaced, which is what Chromium writes. The decoder never throws for
// the content of a file: it answers the pixels, or which of the failures it met.
internal sealed class PngImage
{
    // The largest file that is read.
    internal const long MaxFileBytes = 32L * 1024 * 1024;

    // The largest width and height that are decoded.
    internal const int MaxSide = 16384;

    // The eight bytes every PNG file starts with.
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // The CRC-32 table of the PNG chunks (polynomial 0xEDB88320).
    private static readonly uint[] _crcTable = BuildCrcTable();

    private PngImage(PngStatus status, int width, int height, byte[] rgba)
    {
        Status = status;
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    // Whether the picture was decoded, or why not.
    internal PngStatus Status { get; }

    // The width in pixels; 0 when the picture was not decoded.
    internal int Width { get; }

    // The height in pixels; 0 when the picture was not decoded.
    internal int Height { get; }

    // The pixels, four bytes each (R, G, B, A), row after row; empty when not decoded.
    internal byte[] Rgba { get; }

    // Reads and decodes the file. Only a regular file with bytes in it, no larger than
    // 32 MB, is opened: a pipe or a device has no size, so the open never waits on it.
    internal static PngImage Read(string path)
    {
        try
        {
            FileInfo info = new(path);
            if (!info.Exists)
            {
                return Failed(PngStatus.NoFile);
            }

            if (info.Length is <= 0 or > MaxFileBytes)
            {
                return Failed(PngStatus.Bad);
            }

            using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is <= 0 or > MaxFileBytes)
            {
                return Failed(PngStatus.Bad);
            }

            byte[] bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            return Decode(bytes);
        }
        catch (EndOfStreamException)
        {
            // The file shrank while it was read.
            return Failed(PngStatus.Bad);
        }
        catch (Exception exception) when (
            exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // The file went away before it was opened.
            return Failed(PngStatus.NoFile);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The path cannot be read: it names no picture the tool can open.
            return Failed(PngStatus.NoFile);
        }
    }

    // Decodes the bytes of a PNG file.
    internal static PngImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Signature.Length || !bytes[..Signature.Length].SequenceEqual(Signature))
        {
            return Failed(PngStatus.Bad);
        }

        PngLayout? layout = Walk(bytes[Signature.Length..]);
        if (layout is null)
        {
            return Failed(PngStatus.Bad);
        }

        PngStatus header = CheckHeader(layout);
        if (header is not PngStatus.Ok)
        {
            return Failed(header);
        }

        byte[]? rgba = Inflate(layout);
        return rgba is null
            ? Failed(PngStatus.Bad)
            : new PngImage(PngStatus.Ok, (int)layout.Width, (int)layout.Height, rgba);
    }

    // The answer of a picture that was not decoded.
    private static PngImage Failed(PngStatus status) => new(status, 0, 0, []);

    // The walk over the chunks: IHDR first, the IDAT chunks one after the other, IEND last
    // and nothing after it, every CRC right. Null when the file is malformed.
    private static PngLayout? Walk(ReadOnlySpan<byte> chunks)
    {
        int offset = 0;
        if (!NextChunk(chunks, ref offset, out ReadOnlySpan<byte> type, out ReadOnlySpan<byte> body) ||
            !type.SequenceEqual("IHDR"u8) || body.Length is not 13)
        {
            // IHDR comes first, and it is 13 bytes long.
            return null;
        }

        WalkState state = new(PngLayout.FromHeader(body));
        while (NextChunk(chunks, ref offset, out type, out body))
        {
            if (type.SequenceEqual("IEND"u8))
            {
                // IEND is empty and last, and IDAT came before it.
                return body.IsEmpty && state.HasData && offset == chunks.Length ? state.Finish() : null;
            }

            if (!state.Take(type, body))
            {
                return null;
            }
        }

        // Truncated, or a chunk whose length or CRC is wrong: the file ends before IEND.
        return null;
    }

    // The next chunk at the offset, its CRC checked; false when the file is truncated there
    // or the CRC is wrong.
    private static bool NextChunk(
        ReadOnlySpan<byte> chunks,
        ref int offset,
        out ReadOnlySpan<byte> type,
        out ReadOnlySpan<byte> body)
    {
        type = default;
        body = default;
        if (chunks.Length - offset < 12)
        {
            return false;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(chunks[offset..]);
        if (length > (uint)(chunks.Length - offset - 12))
        {
            return false;
        }

        ReadOnlySpan<byte> typeAndData = chunks.Slice(offset + 4, 4 + (int)length);
        uint crc = BinaryPrimitives.ReadUInt32BigEndian(chunks[(offset + 8 + (int)length)..]);
        if (Crc32(typeAndData) != crc)
        {
            return false;
        }

        type = typeAndData[..4];
        body = typeAndData[4..];
        offset += 12 + (int)length;
        return true;
    }

    // The verdict of the header: bad when the PNG standard forbids it, unsupported when it
    // is allowed but not 8-bit RGB or RGBA without interlace, or too large.
    private static PngStatus CheckHeader(PngLayout layout)
    {
        bool depthAllowed = layout.ColourType switch
        {
            0 => layout.BitDepth is 1 or 2 or 4 or 8 or 16,
            3 => layout.BitDepth is 1 or 2 or 4 or 8,
            2 or 4 or 6 => layout.BitDepth is 8 or 16,
            _ => false,
        };
        if (layout.Width is 0 or > int.MaxValue || layout.Height is 0 or > int.MaxValue ||
            !depthAllowed || layout.Compression is not 0 || layout.Filter is not 0 || layout.Interlace > 1)
        {
            return PngStatus.Bad;
        }

        if (layout.BitDepth is not 8 || layout.ColourType is not (2 or 6) || layout.Interlace is not 0 ||
            layout.UnknownCritical || layout.Width > MaxSide || layout.Height > MaxSide)
        {
            return PngStatus.Unsupported;
        }

        return PngStatus.Ok;
    }

    // The inflate of the joined IDAT data and the undo of the row filters, row by row. The
    // inflate stops at height * (stride + 1) bytes: one byte more, or one byte less, is a
    // bad file. Null when the data is bad.
    private static byte[]? Inflate(PngLayout layout)
    {
        int channels = layout.ColourType is 6 ? 4 : 3;
        int width = (int)layout.Width;
        int height = (int)layout.Height;
        int stride = width * channels;
        byte[] rgba = new byte[(long)width * height * 4];
        byte[] row = new byte[stride + 1];
        byte[] previous = new byte[stride];
        try
        {
            using MemoryStream compressed = new(layout.Data, writable: false);
            using ZLibStream inflate = new(compressed, CompressionMode.Decompress);
            for (int y = 0; y < height; y++)
            {
                if (inflate.ReadAtLeast(row, row.Length, throwOnEndOfStream: false) != row.Length)
                {
                    return null;
                }

                Span<byte> current = row.AsSpan(1);
                if (!PngFilter.Undo(row[0], current, previous, channels))
                {
                    return null;
                }

                Expand(current, rgba.AsSpan(y * width * 4, width * 4), channels);
                current.CopyTo(previous);
            }

            // The bomb guard: the data holds nothing beyond the last row.
            Span<byte> extra = stackalloc byte[1];
            return inflate.Read(extra) is 0 ? rgba : null;
        }
        catch (InvalidDataException)
        {
            // The compressed data is corrupt.
            return null;
        }
    }

    // Copies one unfiltered row into the RGBA pixels: an RGB pixel reads as alpha 255.
    private static void Expand(ReadOnlySpan<byte> row, Span<byte> target, int channels)
    {
        if (channels is 4)
        {
            row.CopyTo(target);
            return;
        }

        for (int source = 0, pixel = 0; source < row.Length; source += 3, pixel += 4)
        {
            target[pixel] = row[source];
            target[pixel + 1] = row[source + 1];
            target[pixel + 2] = row[source + 2];
            target[pixel + 3] = 255;
        }
    }

    // The CRC-32 of the type and the data of a chunk.
    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in bytes)
        {
            crc = _crcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    // The table of the CRC-32 of the PNG standard.
    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) is not 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    // What the walk over the chunks has seen after IHDR: the joined IDAT data, and whether a
    // critical chunk the decoder does not know came by.
    private sealed class WalkState(PngLayout layout)
    {
        private readonly ArrayBufferWriter<byte> _data = new();
        private bool _dataDone;
        private bool _unknownCritical;

        // Whether an IDAT chunk came by.
        internal bool HasData { get; private set; }

        // Takes one chunk between IHDR and IEND; false when the file is malformed there: a
        // second IHDR, or IDAT chunks that are not one after the other.
        internal bool Take(ReadOnlySpan<byte> type, ReadOnlySpan<byte> body)
        {
            bool isData = type.SequenceEqual("IDAT"u8);
            if (type.SequenceEqual("IHDR"u8) || (isData && _dataDone))
            {
                return false;
            }

            if (isData)
            {
                HasData = true;
                _data.Write(body);
                return true;
            }

            _dataDone |= HasData;

            // A critical chunk this decoder does not know (upper case first letter); PLTE is
            // a suggested palette for RGB and changes no pixel.
            _unknownCritical |= (type[0] & 0x20) is 0 && !type.SequenceEqual("PLTE"u8);
            return true;
        }

        // The layout of the walked file.
        internal PngLayout Finish() => layout with { Data = _data.WrittenSpan.ToArray(), UnknownCritical = _unknownCritical };
    }

    // The fields of the header and the joined IDAT data of a walked file.
    private sealed record PngLayout(
        uint Width,
        uint Height,
        byte BitDepth,
        byte ColourType,
        byte Compression,
        byte Filter,
        byte Interlace)
    {
        // The joined data of the IDAT chunks.
        internal byte[] Data { get; init; } = [];

        // Whether the file holds a critical chunk the decoder does not know.
        internal bool UnknownCritical { get; init; }

        // The fields of the 13 bytes of IHDR.
        internal static PngLayout FromHeader(ReadOnlySpan<byte> body)
        {
            return new(
                BinaryPrimitives.ReadUInt32BigEndian(body),
                BinaryPrimitives.ReadUInt32BigEndian(body[4..]),
                body[8],
                body[9],
                body[10],
                body[11],
                body[12]);
        }
    }
}
