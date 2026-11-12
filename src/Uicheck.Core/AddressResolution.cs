using Uicheck.Core.Output;

namespace Uicheck.Core;

/// <summary>
/// The answer of the resolver: the address of the element, or the answer of the caller
/// when the address names no element (decision 0002 B5).
/// </summary>
public sealed record AddressResolution
{
    /// <summary>
    /// The address of the element; null when the address names no element.
    /// </summary>
    public Address? Address { get; init; }

    /// <summary>
    /// The answer of the caller; null when the address names an element.
    /// </summary>
    public Answer? Failure { get; init; }

    /// <summary>
    /// The answer of the layer: it comes instead of the address of an element, because
    /// the layer answered the question without an element. Null when the address names an
    /// element.
    /// </summary>
    public Answer? Direct { get; init; }

    /// <summary>
    /// Tells whether the address names an element.
    /// </summary>
    public bool IsOk => Address is not null;
}
