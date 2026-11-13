namespace Uicheck.Core.Park;

// The answer of a net step as the park reads it: the count of the matches and the
// matches the answer lists.
internal sealed record NetReading(int Count, IReadOnlyList<NetReading.Match> Matches)
{
    // One listed match: the method, the status and the value of the JSON path (null when
    // no path was given).
    internal sealed record Match(string Method, int Status, string? Value);
}
