using System.Text;

namespace Uicheck.Core.Browser;

/// <summary>
/// The parser of the aria snapshot of the page: the snapshot of Playwright is a YAML-ish
/// text, and its lines name the elements of the page (decision 0002 B5).
/// </summary>
public static class Snapshot
{
    // The number of spaces of one level of the tree.
    private const int SpacesPerLevel = 2;

    /// <summary>
    /// Reads the lines of an aria snapshot.
    /// </summary>
    /// <param name="snapshot">The snapshot of Playwright.</param>
    /// <returns>The lines of the snapshot, in the order of the page.</returns>
    public static IReadOnlyList<SnapshotLine> Parse(string snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        List<SnapshotLine> lines = [];
        foreach (string raw in snapshot.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            int indent = 0;
            while (indent < line.Length && line[indent] == ' ')
            {
                indent++;
            }

            if (indent >= line.Length || line[indent] != '-')
            {
                // The text of the page and the empty lines are not elements.
                continue;
            }

            string rest = line[(indent + 1)..].TrimStart();
            int end = 0;
            while (end < rest.Length && (char.IsAsciiLetterOrDigit(rest[end]) || rest[end] == '-'))
            {
                end++;
            }

            if (end is 0)
            {
                continue;
            }

            string role = rest[..end];
            string tail = rest[end..].TrimStart();
            string? name = tail.StartsWith('"') ? ReadName(tail) : null;
            lines.Add(new SnapshotLine(indent / SpacesPerLevel, role, name, line));
        }

        return lines;
    }

    // The name of an element: the text between the quotes, with the escapes of the
    // snapshot read.
    private static string? ReadName(string tail)
    {
        StringBuilder builder = new();
        int index = 1;
        while (index < tail.Length)
        {
            char character = tail[index];
            if (character == '\\' && index + 1 < tail.Length)
            {
                builder.Append(tail[index + 1]);
                index += 2;
                continue;
            }

            if (character == '"')
            {
                return builder.ToString();
            }

            builder.Append(character);
            index++;
        }

        // The name never ends: the line is not an element with a name.
        return null;
    }
}
