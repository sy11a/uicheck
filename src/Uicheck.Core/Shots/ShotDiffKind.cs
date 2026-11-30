namespace Uicheck.Core.Shots;

/// <summary>
/// The verdict of the comparison of two pictures.
/// </summary>
public enum ShotDiffKind
{
    /// <summary>
    /// The pictures have the same size and no pixel differs beyond the tolerance.
    /// </summary>
    Same,

    /// <summary>
    /// The pictures have the same size and at least one pixel differs beyond the tolerance.
    /// </summary>
    Different,

    /// <summary>
    /// The pictures have different sizes; no pixel was compared.
    /// </summary>
    Size,

    /// <summary>
    /// The first picture is no regular file.
    /// </summary>
    NoFileA,

    /// <summary>
    /// The second picture is no regular file.
    /// </summary>
    NoFileB,

    /// <summary>
    /// The first picture is no well-formed PNG.
    /// </summary>
    BadA,

    /// <summary>
    /// The second picture is no well-formed PNG.
    /// </summary>
    BadB,

    /// <summary>
    /// The first picture is a PNG the decoder does not read (only 8-bit RGB or RGBA).
    /// </summary>
    UnsupportedA,

    /// <summary>
    /// The second picture is a PNG the decoder does not read (only 8-bit RGB or RGBA).
    /// </summary>
    UnsupportedB,
}
