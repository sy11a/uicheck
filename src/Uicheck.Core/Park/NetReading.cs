namespace Uicheck.Core.Park;

// The answer of a net step as the park reads it: the count of the matches and the
// matches the answer lists.
internal sealed record NetReading(int Count, IReadOnlyList<NetReading.Match> Matches)
{
    // Tells whether the answer lists every match: false when the rest spilled. An expectation
    // of every match (a status, a value) holds only on a whole reading: a match that was not
    // listed was not seen.
    internal bool Whole => Matches.Count == Count;

    // One listed match: the method, the status and the value of the JSON path (null when
    // no path was given).
    internal sealed record Match(string Method, int Status, string? Value);
}
