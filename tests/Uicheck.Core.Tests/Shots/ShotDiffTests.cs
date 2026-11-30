using Uicheck.Core.Output;
using Uicheck.Core.Shots;
using Xunit;

namespace Uicheck.Core.Tests.Shots;

// The comparison and its answer line: the command line and the helpers of a parked test print the same text.
public sealed class ShotDiffTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uicheck-diff-tests-" + Guid.NewGuid().ToString("N"));

    public ShotDiffTests() => _ = Directory.CreateDirectory(_dir);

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

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // A 4x3 RGB picture of one colour with the first `changed` pixels set to another colour.
    private static byte[] Picture(int changed, byte shade = 200)
    {
        byte[][] rows = new byte[3][];
        for (int y = 0; y < 3; y++)
        {
            rows[y] = new byte[12];
            for (int x = 0; x < 4; x++)
            {
                byte value = (y * 4) + x < changed ? shade : (byte)50;
                rows[y][x * 3] = value;
                rows[y][(x * 3) + 1] = 50;
                rows[y][(x * 3) + 2] = 50;
            }
        }

        return PngBuilder.File(rows, [0, 1, 2]);
    }

    private static byte[] Pixel(byte r, byte g, byte b, byte? a)
    {
        return a is { } alpha
            ? PngBuilder.File([[r, g, b, alpha]], [0], alpha: true)
            : PngBuilder.File([[r, g, b]], [0]);
    }

    [Fact]
    public void Compare_IdenticalFiles_AreZeroWithCodeOk()
    {
        string a = Write("a.png", Picture(0));
        string b = Write("b.png", Picture(0));

        ShotDiffResult result = ShotDiff.Compare(a, b, 0);

        Assert.Equal(ShotDiffKind.Same, result.Kind);
        Assert.Equal(ExitCode.Ok, result.Code);
        Assert.Equal("diff=0 of 12 0.00% size=4x3", ShotDiff.Format(result));
    }

    [Theory]
    [InlineData(1, "diff=1 of 12 8.33% size=4x3")]
    [InlineData(3, "diff=3 of 12 25.00% size=4x3")]
    [InlineData(12, "diff=12 of 12 100.00% size=4x3")]
    public void Compare_KnownDifferingPixels_GiveTheExactLineWithCodeCheckFalse(int changed, string line)
    {
        string a = Write("a.png", Picture(0));
        string b = Write("b.png", Picture(changed));

        ShotDiffResult result = ShotDiff.Compare(a, b, 0);

        Assert.Equal(ShotDiffKind.Different, result.Kind);
        Assert.Equal(ExitCode.CheckFalse, result.Code);
        Assert.Equal(changed, result.DifferentPixels);
        Assert.Equal(12, result.TotalPixels);
        Assert.Equal(line, ShotDiff.Format(result));
    }

    [Fact]
    public void Compare_ThePercentIsInvariantCultureWithTwoDecimals()
    {
        CultureInfoScope.RunWithCommaDecimals(() =>
        {
            string a = Write("a.png", Picture(0));
            string b = Write("b.png", Picture(1));

            Assert.Equal("diff=1 of 12 8.33% size=4x3", ShotDiff.Format(ShotDiff.Compare(a, b, 0)));
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Compare_ADifferenceOfExactlyTheToleranceIsTheSame_AndOneMoreDiffers_PerChannel(int channel)
    {
        const int Tolerance = 5;
        byte[] baseColour = [100, 100, 100, 100];
        byte[] within = [.. baseColour];
        within[channel] += Tolerance;
        byte[] beyond = [.. baseColour];
        beyond[channel] += Tolerance + 1;
        string a = Write("a.png", Pixel(baseColour[0], baseColour[1], baseColour[2], baseColour[3]));
        string atTolerance = Write("b.png", Pixel(within[0], within[1], within[2], within[3]));
        string over = Write("c.png", Pixel(beyond[0], beyond[1], beyond[2], beyond[3]));

        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(a, atTolerance, Tolerance)));
        Assert.Equal("diff=1 of 1 100.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(a, over, Tolerance)));

        // The difference counts in the other direction too.
        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(atTolerance, a, Tolerance)));
        Assert.Equal("diff=1 of 1 100.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(over, a, Tolerance)));
    }

    [Fact]
    public void Compare_TheLargestTolerance_AcceptsEveryDifference()
    {
        string a = Write("a.png", Pixel(0, 0, 0, 0));
        string b = Write("b.png", Pixel(255, 255, 255, 255));

        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(a, b, 255)));
        Assert.Equal("diff=1 of 1 100.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(a, b, 254)));
    }

    [Fact]
    public void Compare_RgbAgainstRgbaWithAlpha255_IsTheSame()
    {
        string rgb = Write("rgb.png", Pixel(10, 20, 30, a: null));
        string rgba = Write("rgba.png", Pixel(10, 20, 30, a: 255));

        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(rgb, rgba, 0)));
        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(rgba, rgb, 0)));
    }

    [Fact]
    public void Compare_RgbAgainstRgbaWithAlpha254_DiffersAtToleranceZeroOnly()
    {
        string rgb = Write("rgb.png", Pixel(10, 20, 30, a: null));
        string rgba = Write("rgba.png", Pixel(10, 20, 30, a: 254));

        Assert.Equal("diff=1 of 1 100.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(rgb, rgba, 0)));
        Assert.Equal("diff=0 of 1 0.00% size=1x1", ShotDiff.Format(ShotDiff.Compare(rgb, rgba, 1)));
    }

    [Fact]
    public void Compare_DifferentSizes_AreTheSizeVerdictWithCodeCheckFalse()
    {
        string a = Write("a.png", PngBuilder.Solid(120, 24, 1, 2, 3));
        string b = Write("b.png", PngBuilder.Solid(118, 24, 1, 2, 3));

        ShotDiffResult result = ShotDiff.Compare(a, b, 0);

        Assert.Equal(ShotDiffKind.Size, result.Kind);
        Assert.Equal(ExitCode.CheckFalse, result.Code);
        Assert.Equal("diff=size a=120x24 b=118x24", ShotDiff.Format(result));
    }

    [Fact]
    public void Compare_TheSameCountOfPixelsInAnotherShape_IsTheSizeVerdict()
    {
        string a = Write("a.png", PngBuilder.Solid(4, 3, 1, 2, 3));
        string b = Write("b.png", PngBuilder.Solid(3, 4, 1, 2, 3));

        Assert.Equal("diff=size a=4x3 b=3x4", ShotDiff.Format(ShotDiff.Compare(a, b, 255)));
    }

    [Fact]
    public void Compare_BothFilesFail_ReportsA()
    {
        string a = Write("a.png", [1, 2, 3]);
        string b = Path.Combine(_dir, "missing.png");

        Assert.Equal("bad png: a", ShotDiff.Format(ShotDiff.Compare(a, b, 0)));
        Assert.Equal("no file: a", ShotDiff.Format(ShotDiff.Compare(b, a, 0)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Compare_AToleranceOutsideZeroTo255_Throws(int tolerance)
    {
        string a = Write("a.png", Picture(0));

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => ShotDiff.Compare(a, a, tolerance));
    }

    [Fact]
    public void Format_EveryKind_IsAFixedLineWithNoPathAndTheRightCode()
    {
        string secret = Path.Combine(_dir, "secret-name.png");
        (ShotDiffKind Kind, string Line, ExitCode Code)[] cases =
        [
            (ShotDiffKind.NoFileA, "no file: a", ExitCode.Usage),
            (ShotDiffKind.NoFileB, "no file: b", ExitCode.Usage),
            (ShotDiffKind.BadA, "bad png: a", ExitCode.Usage),
            (ShotDiffKind.BadB, "bad png: b", ExitCode.Usage),
            (ShotDiffKind.UnsupportedA, "unsupported png: a", ExitCode.Usage),
            (ShotDiffKind.UnsupportedB, "unsupported png: b", ExitCode.Usage),
        ];

        foreach ((ShotDiffKind kind, string line, ExitCode code) in cases)
        {
            ShotDiffResult result = new(kind, 0, 0, 0, 0, 0, 0);
            Assert.Equal(line, ShotDiff.Format(result));
            Assert.Equal(code, result.Code);
            Assert.DoesNotContain(secret, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Compare_NoAnswerLineHoldsAPathOrBytesOfTheFile()
    {
        string marker = "SECRET-MARKER-" + Guid.NewGuid().ToString("N");
        string hostile = Write("hostile-" + marker + ".png", [.. PngBuilder.Signature, .. System.Text.Encoding.ASCII.GetBytes(marker)]);
        string good = Write("good.png", Picture(0));

        string[] lines =
        [
            ShotDiff.Format(ShotDiff.Compare(hostile, good, 0)),
            ShotDiff.Format(ShotDiff.Compare(good, hostile, 0)),
            ShotDiff.Format(ShotDiff.Compare(good, good, 0)),
        ];

        foreach (string line in lines)
        {
            Assert.DoesNotContain(marker, line, StringComparison.Ordinal);
            Assert.DoesNotContain(_dir, line, StringComparison.Ordinal);
            Assert.DoesNotContain(Path.DirectorySeparatorChar, line);
        }
    }
}
