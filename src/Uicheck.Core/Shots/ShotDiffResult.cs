using Uicheck.Core.Output;

namespace Uicheck.Core.Shots;

/// <summary>
/// The answer of the comparison of two pictures: the verdict, the counts of the pixels and
/// the two sizes. It never holds a path or a byte of a file.
/// </summary>
/// <param name="Kind">The verdict.</param>
/// <param name="DifferentPixels">The pixels that differ beyond the tolerance; 0 unless both pictures were compared.</param>
/// <param name="TotalPixels">The pixels of one picture; 0 unless both pictures have the same size.</param>
/// <param name="WidthA">The width of the first picture; 0 when it was not decoded.</param>
/// <param name="HeightA">The height of the first picture; 0 when it was not decoded.</param>
/// <param name="WidthB">The width of the second picture; 0 when it was not decoded.</param>
/// <param name="HeightB">The height of the second picture; 0 when it was not decoded.</param>
public sealed record ShotDiffResult(
    ShotDiffKind Kind,
    long DifferentPixels,
    long TotalPixels,
    int WidthA,
    int HeightA,
    int WidthB,
    int HeightB)
{
    /// <summary>
    /// The exit code of the answer: ok when the pictures are the same, check false when
    /// they differ in pixels or in size, usage when a picture could not be read.
    /// </summary>
    public ExitCode Code
    {
        get
        {
            return Kind switch
            {
                ShotDiffKind.Same => ExitCode.Ok,
                ShotDiffKind.Different or ShotDiffKind.Size => ExitCode.CheckFalse,
                _ => ExitCode.Usage,
            };
        }
    }
}
