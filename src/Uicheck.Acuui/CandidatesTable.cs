using System.Text;
using System.Text.Json;

namespace Uicheck.Acuui;

/// <summary>
/// A candidates table: the rows of every capability, as one read of the layer takes them. The
/// table of a command holds the rows that cover the build of the page; a row a read composes
/// from that is not there makes the capability of the row stale for that read: the read answers
/// as it answers a page that shows none of the markers of the row, and the answers of the layer
/// say so in a note.
/// </summary>
/// <param name="Capabilities">The capability of each name.</param>
internal sealed record CandidatesTable(IReadOnlyDictionary<string, CandidateCapability> Capabilities)
{
    // The value of a row, when the row is there and carries the kind asked for; a row of the
    // other kind is as a row that is not there: the read it serves matches nothing.
    private string? ValueOf(string capability, string id, bool prefix)
    {
        return Capabilities.TryGetValue(capability, out CandidateCapability? found)
            && found.Rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.Ordinal)) is { } row
            && row.IsPrefix == prefix
                ? row.Value
                : null;
    }

    /// <summary>
    /// The CSS selector of a row of the table; null when the row is not there or carries a prefix.
    /// </summary>
    public string? Selector(string capability, string id) => ValueOf(capability, id, prefix: false);

    /// <summary>
    /// The literal prefix of a row of the table; null when the row is not there or carries a selector.
    /// </summary>
    public string? Prefix(string capability, string id) => ValueOf(capability, id, prefix: true);

    // Tells whether the read has the row of an id: the table of a read holds the rows that cover
    // the build of the page alone, so an id that is not here is a row the table carries for no
    // build, or one the overlay took out. A row of a composed id always carries the payload the
    // read takes from it: the reader refuses the other kind at the line it is on.
    private bool Has(string capability, string id)
    {
        return Capabilities.TryGetValue(capability, out CandidateCapability? found)
            && found.Rows.Any(row => string.Equals(row.Id, id, StringComparison.Ordinal));
    }

    // The notes of an answer that consumed rows of the table, by the capability and the id of
    // each: `; candidates stale <name>` for each capability one of whose ids the read needed
    // is no row of the table, in the order the capabilities are given, empty when every id came
    // from a covering row. The names are the reader's own, so the notes are never page text.
    public string Notes(params (string Capability, string Id)[] composed)
    {
        ArgumentNullException.ThrowIfNull(composed);
        StringBuilder builder = new();
        foreach (string capability in composed.Select(part => part.Capability).Distinct(StringComparer.Ordinal))
        {
            if (composed.Any(part => string.Equals(part.Capability, capability, StringComparison.Ordinal)
                && !Has(capability, part.Id)))
            {
                builder.Append("; candidates stale ").Append(capability);
            }
        }

        return builder.ToString();
    }

    // A selector that matches what any of the parts matches: the parts that are there, joined.
    // Null when no part is there: no query can match, as today no element matches.
    public static string? AnyOf(params string?[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        List<string> known = [.. parts.Where(part => part is not null).Select(part => part!)];
        return known.Count is 0 ? null : string.Join(", ", known);
    }

    // A text of the table as a literal of a script: a selector or a prefix as a string of the
    // script, and nothing as null, so a read without its row takes the road of no match.
    public static string Literal(string? value) => value is null ? "null" : JsonSerializer.Serialize(value);
}
