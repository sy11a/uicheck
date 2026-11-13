using System.Globalization;

namespace Uicheck.Core.Shots;

/// <summary>
/// The comparison of two pictures of the shot command, pixel by pixel. The command line and
/// the helpers of a parked test call it, so both print the same line.
/// </summary>
public static class ShotDiff
{
    /// <summary>
    /// The largest tolerance: the difference of one channel is never larger.
    /// </summary>
    public const int MaxTolerance = 255;

    /// <summary>
    /// Compares two PNG files. A file that is not read gives its verdict, the first file
    /// first; pictures of different sizes give the size verdict without pixel work.
    /// </summary>
    /// <param name="pathA">The path of the first picture.</param>
    /// <param name="pathB">The path of the second picture.</param>
    /// <param name="tolerance">The largest difference of one channel that still counts as the same, 0-255.</param>
    /// <returns>The answer of the comparison.</returns>
    public static ShotDiffResult Compare(string pathA, string pathB, int tolerance)
    {
        ArgumentNullException.ThrowIfNull(pathA);
        ArgumentNullException.ThrowIfNull(pathB);
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tolerance, MaxTolerance);

        PngImage a = PngImage.Read(pathA);
        if (Failure(a.Status, ShotDiffKind.NoFileA, ShotDiffKind.BadA, ShotDiffKind.UnsupportedA) is { } failedA)
        {
            return new ShotDiffResult(failedA, 0, 0, 0, 0, 0, 0);
        }

        PngImage b = PngImage.Read(pathB);
        if (Failure(b.Status, ShotDiffKind.NoFileB, ShotDiffKind.BadB, ShotDiffKind.UnsupportedB) is { } failedB)
        {
            return new ShotDiffResult(failedB, 0, 0, a.Width, a.Height, 0, 0);
        }

        return Compare(a, b, tolerance);
    }

    /// <summary>
    /// The answer line of a comparison: <c>diff=37 of 2880 1.28% size=120x24</c>,
    /// <c>diff=size a=120x24 b=118x24</c>, or <c>no file: a</c>, <c>bad png: b</c>,
    /// <c>unsupported png: a</c>. The line never names a path.
    /// </summary>
    /// <param name="result">The answer of the comparison.</param>
    /// <returns>The line.</returns>
    public static string Format(ShotDiffResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Kind switch
        {
            ShotDiffKind.Same or ShotDiffKind.Different => string.Create(
                CultureInfo.InvariantCulture,
                $"diff={result.DifferentPixels} of {result.TotalPixels} {Percent(result)}% size={result.WidthA}x{result.HeightA}"),
            ShotDiffKind.Size => string.Create(
                CultureInfo.InvariantCulture,
                $"diff=size a={result.WidthA}x{result.HeightA} b={result.WidthB}x{result.HeightB}"),
            ShotDiffKind.NoFileA => "no file: a",
            ShotDiffKind.NoFileB => "no file: b",
            ShotDiffKind.BadA => "bad png: a",
            ShotDiffKind.BadB => "bad png: b",
            ShotDiffKind.UnsupportedA => "unsupported png: a",
            ShotDiffKind.UnsupportedB => "unsupported png: b",
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };
    }

    // The comparison of two decoded pictures: the pixels where any of the four channels
    // differs by more than the tolerance.
    internal static ShotDiffResult Compare(PngImage a, PngImage b, int tolerance)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            return new ShotDiffResult(ShotDiffKind.Size, 0, 0, a.Width, a.Height, b.Width, b.Height);
        }

        byte[] left = a.Rgba;
        byte[] right = b.Rgba;
        long different = 0;
        for (int pixel = 0; pixel < left.Length; pixel += 4)
        {
            if (Math.Abs(left[pixel] - right[pixel]) > tolerance ||
                Math.Abs(left[pixel + 1] - right[pixel + 1]) > tolerance ||
                Math.Abs(left[pixel + 2] - right[pixel + 2]) > tolerance ||
                Math.Abs(left[pixel + 3] - right[pixel + 3]) > tolerance)
            {
                different++;
            }
        }

        long total = (long)a.Width * a.Height;
        ShotDiffKind kind = different is 0 ? ShotDiffKind.Same : ShotDiffKind.Different;
        return new ShotDiffResult(kind, different, total, a.Width, a.Height, b.Width, b.Height);
    }

    // The verdict of a picture that was not decoded; null when it was.
    private static ShotDiffKind? Failure(
        PngStatus status,
        ShotDiffKind noFile,
        ShotDiffKind bad,
        ShotDiffKind unsupported)
    {
        return status switch
        {
            PngStatus.Ok => null,
            PngStatus.NoFile => noFile,
            PngStatus.Unsupported => unsupported,
            _ => bad,
        };
    }

    // The share of the differing pixels, in percent with two decimals.
    private static string Percent(ShotDiffResult result)
    {
        return result.TotalPixels is 0
            ? "0.00"
            : (100.0 * result.DifferentPixels / result.TotalPixels).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
