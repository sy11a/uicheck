namespace Uicheck.Core;

/// <summary>
/// The reads a suffix of an address asks for.
/// </summary>
public enum ElementSuffixKind
{
    /// <summary>
    /// The count of the whole address, and the visible among its first 50 matches.
    /// </summary>
    Count,

    /// <summary>
    /// The box of the first match.
    /// </summary>
    Box,

    /// <summary>
    /// The computed style of the first match, for the named properties.
    /// </summary>
    Style,
}
