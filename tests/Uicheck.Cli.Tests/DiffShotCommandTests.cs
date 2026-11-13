using System.IO.Compression;
using Xunit;

namespace Uicheck.Cli.Tests;

// The diff-shot command through the entry point, in a sandbox: no site, no sites.json, no host, no browser. The console
// and the environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class DiffShotCommandTests
{
    // A PNG of a width x height RGB picture, one colour, filter None, written with the base library alone.
    private static byte[] Png(int width, int height, byte red, int differing = 0)
    {
        List<byte> raw = [];
        for (int y = 0; y < height; y++)
        {
            raw.Add(0);
            for (int x = 0; x < width; x++)
            {
                raw.Add((y * width) + x < differing ? (byte)(red ^ 0xFF) : red);
                raw.Add(20);
                raw.Add(30);
            }
        }

        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write([.. raw]);
        }

        byte[] header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        header[8] = 8;
        header[9] = 2;
        return
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            .. Chunk("IHDR", header),
            .. Chunk("IDAT", compressed.ToArray()),
            .. Chunk("IEND", []),
        ];
    }

    private static byte[] Chunk(string type, byte[] body)
    {
        byte[] typeAndBody = [.. System.Text.Encoding.ASCII.GetBytes(type), .. body];
        uint crc = 0xFFFFFFFFu;
        foreach (byte value in typeAndBody)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        byte[] result = new byte[12 + body.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(result, (uint)body.Length);
        typeAndBody.CopyTo(result, 4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8 + body.Length), crc ^ 0xFFFFFFFFu);
        return result;
    }

    private static string Put(CliSandbox sandbox, string name, byte[] bytes)
    {
        _ = Directory.CreateDirectory(sandbox.Root);
        string path = Path.Combine(sandbox.Root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void DiffShot_TwoSamePictures_AnswersDiffZeroAndExitZero_WithNoSiteAndNoSitesJson()
    {
        using CliSandbox sandbox = new();
        string a = Put(sandbox, "a.png", Png(120, 24, 10));
        string b = Put(sandbox, "b.png", Png(120, 24, 10));

        (int exitCode, string output, string error) = sandbox.Run("diff-shot", a, b);

        Assert.False(File.Exists(sandbox.SitesFile));
        Assert.Equal(0, exitCode);
        Assert.Empty(error);
        Assert.Equal("diff=0 of 2880 0.00% size=120x24", output.TrimEnd('\n'));
    }

    [Fact]
    public void DiffShot_DifferingPixels_AnswersTheCountAndPercentAndExitOne()
    {
        using CliSandbox sandbox = new();
        string a = Put(sandbox, "a.png", Png(120, 24, 10));
        string b = Put(sandbox, "b.png", Png(120, 24, 10, differing: 37));

        (int exitCode, string output, string error) = sandbox.Run("diff-shot", a, b);

        Assert.Equal(1, exitCode);
        Assert.Empty(error);
        Assert.Equal("diff=37 of 2880 1.28% size=120x24", output.TrimEnd('\n'));
    }

    [Fact]
    public void DiffShot_DifferentSizes_AnswersTheSizeLineAndExitOne()
    {
        using CliSandbox sandbox = new();
        string a = Put(sandbox, "a.png", Png(120, 24, 10));
        string b = Put(sandbox, "b.png", Png(118, 24, 10));

        (int exitCode, string output, string _) = sandbox.Run("diff-shot", a, b);

        Assert.Equal(1, exitCode);
        Assert.Equal("diff=size a=120x24 b=118x24", output.TrimEnd('\n'));
    }

    [Fact]
    public void DiffShot_FilesThatFail_AnswerOneFixedLineAndExitTwo_NeverThePathOrTheBytes()
    {
        using CliSandbox sandbox = new();
        string good = Put(sandbox, "good.png", Png(2, 2, 10));
        string bad = Put(sandbox, "bad-SECRETNAME.png", System.Text.Encoding.ASCII.GetBytes("SECRETBYTES not a png at all"));
        string missing = Path.Combine(sandbox.Root, "missing-SECRETNAME.png");
        (string[] Arguments, string Line)[] cases =
        [
            ([missing, good], "no file: a"),
            ([good, missing], "no file: b"),
            ([bad, good], "bad png: a"),
            ([good, bad], "bad png: b"),
            ([bad, missing], "bad png: a"),
            ([missing, bad], "no file: a"),
        ];

        foreach ((string[] arguments, string line) in cases)
        {
            (int exitCode, string output, string error) = sandbox.Run(["diff-shot", .. arguments]);

            Assert.Equal(2, exitCode);
            Assert.Empty(error);
            Assert.Equal(line, output.TrimEnd('\n'));
            Assert.DoesNotContain("SECRET", output, StringComparison.Ordinal);
            Assert.DoesNotContain(sandbox.Root, output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DiffShot_AWellFormedPictureOfAnotherKind_IsUnsupportedWithExitTwo()
    {
        using CliSandbox sandbox = new();
        byte[] grey = Png(1, 1, 10);
        // Colour type 0 in IHDR (byte 25) with a matching CRC.
        byte[] header = new byte[13];
        header[3] = 1;
        header[7] = 1;
        header[8] = 8;
        byte[] idat = grey[(8 + 25)..^12];
        byte[] file = [.. grey[..8], .. Chunk("IHDR", header), .. idat, .. Chunk("IEND", [])];
        string a = Put(sandbox, "grey.png", file);
        string good = Put(sandbox, "good.png", Png(1, 1, 10));

        (int first, string firstOutput, string _) = sandbox.Run("diff-shot", a, good);
        (int second, string secondOutput, string _) = sandbox.Run("diff-shot", good, a);

        Assert.Equal(2, first);
        Assert.Equal("unsupported png: a", firstOutput.TrimEnd('\n'));
        Assert.Equal(2, second);
        Assert.Equal("unsupported png: b", secondOutput.TrimEnd('\n'));
    }

    [Fact]
    public void DiffShot_Tolerance_CountsOnlyDifferencesBeyondIt()
    {
        using CliSandbox sandbox = new();
        string a = Put(sandbox, "a.png", Png(4, 4, 100));
        string near = Put(sandbox, "near.png", Png(4, 4, 103));

        (int zero, string zeroOutput, string _) = sandbox.Run("diff-shot", a, near);
        (int three, string threeOutput, string _) = sandbox.Run("diff-shot", a, near, "--tolerance", "3");
        (int two, string twoOutput, string _) = sandbox.Run("diff-shot", a, near, "--tolerance", "2");

        Assert.Equal(1, zero);
        Assert.Equal("diff=16 of 16 100.00% size=4x4", zeroOutput.TrimEnd('\n'));
        Assert.Equal(0, three);
        Assert.Equal("diff=0 of 16 0.00% size=4x4", threeOutput.TrimEnd('\n'));
        Assert.Equal(1, two);
        Assert.Equal("diff=16 of 16 100.00% size=4x4", twoOutput.TrimEnd('\n'));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("255", 0)]
    [InlineData("256", 2)]
    [InlineData("-1", 2)]
    [InlineData("abc", 2)]
    [InlineData("", 2)]
    [InlineData("1.5", 2)]
    [InlineData("99999999999", 2)]
    public void DiffShot_ToleranceOfTheEdges_IsAcceptedOrTheBadToleranceLine(string tolerance, int expected)
    {
        using CliSandbox sandbox = new();
        string a = Put(sandbox, "a.png", Png(2, 2, 10));

        (int exitCode, string output, string _) = sandbox.Run("diff-shot", a, a, "--tolerance", tolerance);

        Assert.Equal(expected, exitCode);
        Assert.Equal(
            expected is 0 ? "diff=0 of 4 0.00% size=2x2" : "bad tolerance: use 0-255",
            output.TrimEnd('\n'));
    }
}
