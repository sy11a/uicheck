namespace Uicheck.Core;

/// <summary>
/// The suffix of an address of the core that asks a read of the element: the count of the
/// matches of the address, or the box or the computed style of its first one. The resolver
/// of the addresses splits it off the text of the address, and the get command answers it.
/// </summary>
public sealed record ElementSuffix
{
    /// <summary>
    /// The read the suffix asks for.
    /// </summary>
    public required ElementSuffixKind Kind { get; init; }

    /// <summary>
    /// The properties of a style read; empty on the other reads.
    /// </summary>
    public IReadOnlyList<string> Properties { get; init; } = [];
}
