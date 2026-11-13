using System.Buffers.Binary;
using System.IO.Compression;

namespace Uicheck.Core.Tests.Shots;

// A tiny PNG writer for the tests: every byte of a case is chosen here. Pixels are given as raw channel rows
// (RGB or RGBA); the filter of each row is chosen by the test and applied here, so the decoder has to undo it.
internal static class PngBuilder
{
    internal static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] _table = BuildTable();

    // A chunk: length, type, body, CRC-32 of type and body.
    internal static byte[] Chunk(string type, byte[] body, bool breakCrc = false)
    {
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        byte[] result = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(result, (uint)body.Length);
        typeBytes.CopyTo(result, 4);
        body.CopyTo(result, 8);
        uint crc = Crc(typeBytes, body);
        if (breakCrc)
        {
            crc ^= 1;
        }

        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8 + body.Length), crc);
        return result;
    }

    internal static byte[] Header(uint width, uint height, byte depth = 8, byte colour = 2, byte interlace = 0)
    {
        byte[] body = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(body, width);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(4), height);
        body[8] = depth;
        body[9] = colour;
        body[12] = interlace;
        return body;
    }

    internal static byte[] Zlib(byte[] raw)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        return output.ToArray();
    }

    internal static byte[] Join(params byte[][] parts) => [.. parts.SelectMany(part => part)];

    // The filtered scanlines (filter byte + filtered bytes per row) of raw rows.
    internal static byte[] Scanlines(byte[][] rows, byte[] filters, int channels)
    {
        List<byte> result = [];
        byte[] previous = new byte[rows[0].Length];
        for (int y = 0; y < rows.Length; y++)
        {
            byte[] row = rows[y];
            result.Add(filters[y]);
            for (int x = 0; x < row.Length; x++)
            {
                int a = x >= channels ? row[x - channels] : 0;
                int b = previous[x];
                int c = x >= channels ? previous[x - channels] : 0;
                int predicted = filters[y] switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => 0,
                };
                result.Add((byte)(row[x] - predicted));
            }

            previous = row;
        }

        return [.. result];
    }

    // A whole file from rows: signature, IHDR, the scanlines in one IDAT, IEND.
    internal static byte[] File(byte[][] rows, byte[] filters, bool alpha = false)
    {
        int channels = alpha ? 4 : 3;
        byte[] data = Zlib(Scanlines(rows, filters, channels));
        return Join(
            Signature,
            Chunk("IHDR", Header((uint)(rows[0].Length / channels), (uint)rows.Length, 8, alpha ? (byte)6 : (byte)2)),
            Chunk("IDAT", data),
            Chunk("IEND", []));
    }

    // A file around raw (already filtered) scanline bytes, for the hand-broken cases.
    internal static byte[] FileOfScanlines(uint width, uint height, byte[] scanlines, byte colour = 2)
    {
        return Join(
            Signature,
            Chunk("IHDR", Header(width, height, 8, colour)),
            Chunk("IDAT", Zlib(scanlines)),
            Chunk("IEND", []));
    }

    // A solid RGB picture: every pixel the same; the filter is None.
    internal static byte[] Solid(int width, int height, byte r, byte g, byte b, bool alpha = false, byte a = 255)
    {
        byte[] pixel = alpha ? [r, g, b, a] : [r, g, b];
        byte[][] rows = [.. Enumerable.Range(0, height).Select(_ => Join([.. Enumerable.Repeat(pixel, width)]))];
        return File(rows, new byte[height], alpha);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static uint Crc(byte[] type, byte[] body)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in type.Concat(body))
        {
            crc = _table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
