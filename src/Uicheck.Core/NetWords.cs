using Uicheck.Core.Output;

namespace Uicheck.Core;

/// <summary>
/// The words of the answer of the net command, shared by the command, the plans, the checks and
/// the parked tests. The value of a JSON path is a quote of page text (a string, an object or an
/// array), a bare number, boolean or null, or one of the bare words here, which tell what the
/// command found instead of a value.
/// </summary>
public static class NetWords
{
    /// <summary>
    /// The value token of a JSON path that is not in a body that is JSON.
    /// </summary>
    public const string Missing = "missing";

    /// <summary>
    /// The value token of a body that came in and is not JSON, cannot be read, or is over the
    /// cap.
    /// </summary>
    public const string NotJson = "not-json";

    /// <summary>
    /// The value token of a JSON path in a body that was not read because it did not come in
    /// within the wait: a bare word, never the quote of a string of the body, and never
    /// <c>not-json</c>. No expectation passes on it.
    /// </summary>
    public const string Pending = "pending";

    /// <summary>
    /// Tells whether a text is one of the bare words of the answer that stand for no value:
    /// <see cref="Missing"/>, <see cref="NotJson"/> or <see cref="Pending"/>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True for one of the words.</returns>
    public static bool IsWord(string? text) => text is Missing or NotJson or Pending;

    // The mark that ends a number of a body the command cut to its cap.
    internal const char NumberCut = '…';

    // The start of a quote of page text.
    private const string QuoteStart = "p\"";

    /// <summary>
    /// Tells whether the command cut a value token to its cap: a quote of page text that ends
    /// with the mark of a cut (<see cref="PageText.IsCut"/>), or a bare number that ends with
    /// <c>…</c>. A cut value shows the start of the value only, so no expectation is read from
    /// it and none passes on it.
    /// </summary>
    /// <param name="token">The value token as the answer printed it.</param>
    /// <returns>True when the token was cut.</returns>
    public static bool IsCut(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return token.StartsWith(QuoteStart, StringComparison.Ordinal)
            ? PageText.IsCut(token)
            : token.EndsWith(NumberCut);
    }
}
