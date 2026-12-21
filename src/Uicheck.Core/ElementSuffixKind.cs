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

    /// <summary>
    /// The state of the first match in fixed words: disabled, read-only, visible or hidden,
    /// checked, unchecked or mixed, expanded or collapsed, focused; only the ones that apply.
    /// </summary>
    State,
}
