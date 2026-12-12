using Microsoft.Playwright;

namespace Uicheck.Core;

/// <summary>
/// The address of an element of the page: the logical one, which is what the agent
/// typed, and the concrete one, which is the selector that finds the same element again.
/// </summary>
public sealed record Address
{
    /// <summary>
    /// The locator that finds the element.
    /// </summary>
    [CLSCompliant(false)]
    public required ILocator Locator { get; init; }

    /// <summary>
    /// The address as the agent typed it.
    /// </summary>
    public required string Logical { get; init; }

    /// <summary>
    /// The selector that finds the same element again.
    /// </summary>
    public required string Concrete { get; init; }

    /// <summary>
    /// The number of elements the address matches: more than one means that the first
    /// one is used and that the answer says how many there were.
    /// </summary>
    public int Count { get; init; }

    /// <summary>
    /// The locator of the whole address: every element the address matches, for the read
    /// that counts them; null when the address was made without one.
    /// </summary>
    [CLSCompliant(false)]
    public ILocator? Matches { get; init; }

    /// <summary>
    /// The suffix of a read the address carries: the count of the matches, or the box or
    /// the style of the first one; null when the address carries none.
    /// </summary>
    public ElementSuffix? Suffix { get; init; }
}
