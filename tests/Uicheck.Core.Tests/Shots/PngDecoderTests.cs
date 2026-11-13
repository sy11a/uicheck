using System.Diagnostics;
using Uicheck.Core.Output;
using Uicheck.Core.Shots;
using Xunit;

namespace Uicheck.Core.Tests.Shots;

// The decoder through its public door (ShotDiff.Compare on two files): a decoded picture is checked against a
// reference file of the same pixels written with the filter None, so a wrong unfilter shows as a differing pixel.
// Hostile or broken files give one fixed line and nothing of the file.
public sealed class PngDecoderTests : IDisposable
{
    private const int GoodScanlineBytes = 4 * 16;

    private static readonly Dictionary<string, Func<byte[]>> _bad = new(StringComparer.Ordinal)
    {
        ["signature"] = () => WrongSignature(),
        ["crc"] = () => Around(PngBuilder.Chunk("IDAT", PngBuilder.Zlib(new byte[GoodScanlineBytes]), breakCrc: true)),
        ["truncated-tail"] = () => Good()[..^7],
        ["truncated-head"] = () => Good()[..20],
        ["no-idat"] = () => PngBuilder.Join(PngBuilder.Signature, Ihdr(), Iend()),
        ["no-iend"] = () => PngBuilder.Join(PngBuilder.Signature, Ihdr(), Idat()),
        ["after-iend"] = () => PngBuilder.Join(Good(), [0x00]),
        ["ihdr-not-first"] = () => PngBuilder.Join(PngBuilder.Signature, Text(), Ihdr(), Idat(), Iend()),
        ["second-ihdr"] = () => PngBuilder.Join(PngBuilder.Signature, Ihdr(), Ihdr(), Idat(), Iend()),
        ["zero-width"] = () => PngBuilder.FileOfScanlines(0, 4, new byte[GoodScanlineBytes]),
        ["zero-height"] = () => PngBuilder.FileOfScanlines(5, 0, []),
        ["filter-5"] = () => FilterFive(),
        ["too-short"] = () => Scan(new byte[GoodScanlineBytes - 1]),
        ["too-long"] = () => Scan(new byte[GoodScanlineBytes + 1]),
        ["idat-apart"] = () => IdatApart(),
        ["empty"] = () => [],
        ["garbage-zlib"] = () => Around(PngBuilder.Chunk("IDAT", [1, 2, 3, 4, 5, 6, 7, 8])),
        ["short-ihdr"] = () => PngBuilder.Join(PngBuilder.Signature, PngBuilder.Chunk("IHDR", new byte[12]), Idat(), Iend()),
    };

    private static readonly Dictionary<string, Func<byte[]>> _unsupported = new(StringComparer.Ordinal)
    {
        ["interlaced"] = () => WithHeader(PngBuilder.Header(1, 1, 8, 2, interlace: 1)),
        ["depth-16"] = () => WithHeader(PngBuilder.Header(1, 1, 16, 2)),
        ["grey"] = () => WithHeader(PngBuilder.Header(1, 1, 8, 0)),
        ["palette"] = () => WithHeader(PngBuilder.Header(1, 1, 8, 3)),
        ["grey-alpha"] = () => WithHeader(PngBuilder.Header(1, 1, 8, 4)),
        ["wide"] = () => WithHeader(PngBuilder.Header(16385, 1)),
        ["tall"] = () => WithHeader(PngBuilder.Header(1, 16385)),
        ["unknown-critical"] = () => WithHeader(PngBuilder.Header(1, 1), PngBuilder.Chunk("ABCD", [1, 2])),
    };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uicheck-png-tests-" + Guid.NewGuid().ToString("N"));

    public PngDecoderTests() => _ = Directory.CreateDirectory(_dir);

    public static TheoryData<string> BadCases => [.. _bad.Keys];

    public static TheoryData<string> UnsupportedCases => [.. _unsupported.Keys];

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // A directory that stays is not a failure of the test.
        }
    }

    private static string Compare(string a, string b, int tolerance = 0) =>
        ShotDiff.Format(ShotDiff.Compare(a, b, tolerance));

    // Rows of a 5 x 4 picture with values that make Average and Paeth use left, up and up-left.
    private static byte[][] Pixels(int channels)
    {
        byte[][] rows = new byte[4][];
        for (int y = 0; y < rows.Length; y++)
        {
            rows[y] = new byte[5 * channels];
            for (int x = 0; x < rows[y].Length; x++)
            {
                rows[y][x] = (byte)((x * 53) + (y * 97) + (x * y * 29) + 7);
            }
        }

        return rows;
    }

    private static byte[] Good() => PngBuilder.File(Pixels(3), [0, 1, 2, 3]);

    private static byte[] Ihdr() => PngBuilder.Chunk("IHDR", PngBuilder.Header(5, 4));

    private static byte[] Idat() =>
        PngBuilder.Chunk("IDAT", PngBuilder.Zlib(PngBuilder.Scanlines(Pixels(3), [0, 0, 0, 0], 3)));

    private static byte[] Iend() => PngBuilder.Chunk("IEND", []);

    private static byte[] Text() => PngBuilder.Chunk("tEXt", "a\0b"u8.ToArray());

    private static byte[] Around(byte[] idat) => PngBuilder.Join(PngBuilder.Signature, Ihdr(), idat, Iend());

    private static byte[] Scan(byte[] scanlines) => PngBuilder.FileOfScanlines(5, 4, scanlines);

    private static byte[] WrongSignature()
    {
        byte[] wrong = Good();
        wrong[0] = 0x88;
        return wrong;
    }

    private static byte[] FilterFive()
    {
        byte[] raw = new byte[GoodScanlineBytes];
        raw[16] = 5;
        return Scan(raw);
    }

    private static byte[] IdatApart()
    {
        byte[] data = PngBuilder.Zlib(new byte[GoodScanlineBytes]);
        return PngBuilder.Join(
            PngBuilder.Signature,
            Ihdr(),
            PngBuilder.Chunk("IDAT", data[..4]),
            Text(),
            PngBuilder.Chunk("IDAT", data[4..]),
            Iend());
    }

    // A well-formed file of 1x1 whose header is the one given.
    private static byte[] WithHeader(byte[] header, byte[]? extraChunk = null)
    {
        return PngBuilder.Join(
            PngBuilder.Signature,
            PngBuilder.Chunk("IHDR", header),
            extraChunk ?? [],
            PngBuilder.Chunk("IDAT", PngBuilder.Zlib(new byte[4])),
            Iend());
    }

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // The line of the comparison of a file (as a) with a good picture (as b).
    private string LineOf(byte[] bytes)
    {
        string a = Write("a.png", bytes);
        string b = Write("b.png", PngBuilder.Solid(2, 2, 1, 2, 3));
        string line = Compare(a, b);
        Assert.DoesNotContain(_dir, line, StringComparison.Ordinal);
        return line;
    }

    private string ReferenceOf(byte[][] rows, bool alpha) =>
        Write("ref.png", PngBuilder.File(rows, new byte[rows.Length], alpha));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void Decode_EachFilter_GivesTheKnownPixels(int filter, bool alpha)
    {
        byte[][] rows = Pixels(alpha ? 4 : 3);
        string reference = ReferenceOf(rows, alpha);
        string filtered = Write("f.png", PngBuilder.File(rows, [(byte)filter, (byte)filter, (byte)filter, (byte)filter], alpha));

        Assert.Equal("diff=0 of 20 0.00% size=5x4", Compare(filtered, reference));

        // The reference is not vacuous: one changed channel is one differing pixel.
        byte[][] changed = [.. rows.Select(row => (byte[])row.Clone())];
        changed[2][7] ^= 0x40;
        Assert.Equal("diff=1 of 20 5.00% size=5x4", Compare(filtered, ReferenceOf(changed, alpha)));
    }

    [Fact]
    public void Decode_AMixOfFiltersRowByRow_GivesTheKnownPixels()
    {
        byte[][] rows = Pixels(4);
        string reference = ReferenceOf(rows, alpha: true);
        string mixed = Write("m.png", PngBuilder.File(rows, [4, 3, 1, 2], alpha: true));

        Assert.Equal("diff=0 of 20 0.00% size=5x4", Compare(mixed, reference));
    }

    [Fact]
    public void Decode_SeveralIdatChunks_AreJoined()
    {
        byte[][] rows = Pixels(3);
        byte[] data = PngBuilder.Zlib(PngBuilder.Scanlines(rows, [4, 4, 4, 4], 3));
        int third = data.Length / 3;
        byte[] file = PngBuilder.Join(
            PngBuilder.Signature,
            Ihdr(),
            PngBuilder.Chunk("IDAT", data[..third]),
            PngBuilder.Chunk("IDAT", data[third..(2 * third)]),
            PngBuilder.Chunk("IDAT", data[(2 * third)..]),
            Iend());

        Assert.Equal("diff=0 of 20 0.00% size=5x4", Compare(Write("s.png", file), ReferenceOf(rows, alpha: false)));
    }

    [Fact]
    public void Decode_AncillaryChunks_AreSkipped()
    {
        byte[][] rows = Pixels(3);
        byte[] data = PngBuilder.Zlib(PngBuilder.Scanlines(rows, [0, 0, 0, 0], 3));
        byte[] file = PngBuilder.Join(
            PngBuilder.Signature,
            Ihdr(),
            Text(),
            PngBuilder.Chunk("IDAT", data),
            PngBuilder.Chunk("tIME", new byte[7]),
            Iend());

        Assert.Equal("diff=0 of 20 0.00% size=5x4", Compare(Write("n.png", file), ReferenceOf(rows, alpha: false)));
    }

    [Theory]
    [MemberData(nameof(BadCases))]
    public void Decode_ABrokenFile_IsBadPngAWithNothingOfTheFile(string name) =>
        Assert.Equal("bad png: a", LineOf(_bad[name]()));

    [Fact]
    public void Decode_ABrokenFileAsB_IsBadPngB()
    {
        string good = Write("good.png", PngBuilder.Solid(2, 2, 1, 2, 3));
        string bad = Write("bad.png", _bad["crc"]());

        ShotDiffResult result = ShotDiff.Compare(good, bad, 0);

        Assert.Equal("bad png: b", ShotDiff.Format(result));
        Assert.Equal(ExitCode.Usage, result.Code);
    }

    [Fact]
    public void Decode_TheBombGuard_StopsAtTheDeclaredSizeAndIsFast()
    {
        // A 1x1 picture is declared, a megabyte of zeros is inflated behind the one row: bad, and quickly.
        byte[] file = PngBuilder.FileOfScanlines(1, 1, new byte[1024 * 1024]);

        Stopwatch watch = Stopwatch.StartNew();
        string line = LineOf(file);

        Assert.Equal("bad png: a", line);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }

    [Theory]
    [MemberData(nameof(UnsupportedCases))]
    public void Decode_AWellFormedFileOfAnotherKind_IsUnsupportedPngA(string name)
    {
        Stopwatch watch = Stopwatch.StartNew();

        string line = LineOf(_unsupported[name]());

        Assert.Equal("unsupported png: a", line);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }

    [Fact]
    public void Decode_UnsupportedAsB_IsUnsupportedPngB()
    {
        string good = Write("good.png", PngBuilder.Solid(2, 2, 1, 2, 3));
        string other = Write("other.png", _unsupported["depth-16"]());

        Assert.Equal("unsupported png: b", Compare(good, other));
    }

    [Fact]
    public void Decode_TheWidestPictureThatIsAllowed_IsNotUnsupported()
    {
        // 16384 x 1 is on the limit: decoded, not refused.
        string wide = Write("w.png", PngBuilder.Solid(16384, 1, 9, 9, 9));

        Assert.Equal("diff=0 of 16384 0.00% size=16384x1", Compare(wide, wide));
    }

    [Fact]
    public void Decode_AMissingPath_IsNoFile()
    {
        string good = Write("good.png", PngBuilder.Solid(2, 2, 1, 2, 3));
        string missing = Path.Combine(_dir, "missing.png");

        ShotDiffResult result = ShotDiff.Compare(missing, good, 0);

        Assert.Equal("no file: a", ShotDiff.Format(result));
        Assert.Equal(ExitCode.Usage, result.Code);
        Assert.Equal("no file: b", Compare(good, missing));
    }

    [Fact]
    public void Decode_ADirectory_IsNoFile()
    {
        string good = Write("good.png", PngBuilder.Solid(2, 2, 1, 2, 3));
        string directory = Path.Combine(_dir, "dir.png");
        _ = Directory.CreateDirectory(directory);

        Assert.Equal("no file: a", Compare(directory, good));
        Assert.Equal("no file: b", Compare(good, directory));
    }

    [Fact]
    public void Decode_AFileOfSizeZero_IsBadPng() => Assert.Equal("bad png: a", LineOf([]));
}
