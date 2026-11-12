using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The address of an element of the page: the logical one, which is what the agent
/// typed, and the concrete one, which is the selector that finds the same element again
/// (decision 0002 B5).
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
}
