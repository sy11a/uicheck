using System.Globalization;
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
            SnapshotLine? line = ParseLine(raw.TrimEnd('\r'));
            if (line is not null)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    // A line of the snapshot: null when the line does not name an element of the page.
    private static SnapshotLine? ParseLine(string line)
    {
        int indent = 0;
        while (indent < line.Length && line[indent] == ' ')
        {
            indent++;
        }

        if (indent >= line.Length || line[indent] != '-')
        {
            // The text of the page and the empty lines are not elements.
            return null;
        }

        string rest = line[(indent + 1)..].TrimStart();
        int end = 0;
        while (end < rest.Length && (char.IsAsciiLetterOrDigit(rest[end]) || rest[end] == '-'))
        {
            end++;
        }

        if (end is 0)
        {
            return null;
        }

        string role = rest[..end];
        string tail = rest[end..].TrimStart();

        string? name = null;
        if (tail.StartsWith('"'))
        {
            (string? quoted, string after) = ReadQuoted(tail);
            name = quoted;
            tail = after.TrimStart();
        }

        (List<string> attributes, string afterAttributes) = ReadAttributes(tail);
        string? value = ReadValue(afterAttributes);
        string shown = attributes.Count is 0
            ? string.Empty
            : " " + string.Join(' ', attributes);
        return new SnapshotLine(indent / SpacesPerLevel, role, name, line, value, shown);
    }

    // The attributes of a line and the tail of it: the brackets that hold a name of
    // lower-case letters and dashes, and a value of letters, digits and dashes when they
    // have one. A bracket that holds anything else is dropped, and so is the reference of
    // Playwright: the answer appends its own reference to the line.
    private static (List<string> Attributes, string Tail) ReadAttributes(string tail)
    {
        List<string> attributes = [];
        while (tail.StartsWith('['))
        {
            int close = tail.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
            {
                break;
            }

            string bracket = tail[..(close + 1)];
            if (IsAttribute(bracket) && !IsReference(bracket))
            {
                attributes.Add(bracket);
            }

            tail = tail[(close + 1)..].TrimStart();
        }

        return (attributes, tail);
    }

    // The value of a line: the text after the colon, with the quotes of the snapshot
    // read when it has them. A line whose colon opens the children of an element has no
    // value.
    private static string? ReadValue(string tail)
    {
        if (!tail.StartsWith(':'))
        {
            return null;
        }

        string rest = tail[1..].TrimStart();
        if (rest.Length is 0)
        {
            return null;
        }

        if (!rest.StartsWith('"'))
        {
            return rest.TrimEnd();
        }

        (string? quoted, string _) = ReadQuoted(rest);
        return quoted;
    }

    // The text of a quoted text of the snapshot and the tail of the line: the quotes are
    // read and the escapes of the snapshot are undone.
    private static (string? Text, string Tail) ReadQuoted(string text)
    {
        StringBuilder builder = new();
        int index = 1;
        while (index < text.Length)
        {
            char character = text[index];
            if (character == '\\' && index + 1 < text.Length)
            {
                char escaped = text[index + 1];
                index += 2;
                if (escaped is 'x' && index + 1 < text.Length)
                {
                    // The escape of a control character: \xNN.
                    string hex = text.Substring(index, 2);
                    if (int.TryParse(
                        hex,
                        NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture,
                        out int code))
                    {
                        builder.Append((char)code);
                        index += 2;
                        continue;
                    }
                }

                builder.Append(Unescape(escaped));
                continue;
            }

            if (character == '"')
            {
                return (builder.ToString(), text[(index + 1)..]);
            }

            builder.Append(character);
            index++;
        }

        // The quote never ends: the text is not there.
        return (null, string.Empty);
    }

    // The character of an escape of the snapshot.
    private static char Unescape(char escaped)
    {
        return escaped switch
        {
            'b' => '\b',
            'f' => '\f',
            'n' => '\n',
            'r' => '\r',
            't' => '\t',
            _ => escaped,
        };
    }

    // Tells whether an attribute of a line may reach an answer: the brackets hold a name
    // of lower-case letters and dashes, and a value of letters, digits and dashes when
    // they have one.
    private static bool IsAttribute(string bracket)
    {
        string inner = bracket[1..^1];
        int equal = inner.IndexOf('=', StringComparison.Ordinal);
        string name = equal < 0 ? inner : inner[..equal];
        if (name.Length is 0 || !IsLower(name))
        {
            return false;
        }

        if (equal < 0)
        {
            return true;
        }

        string value = inner[(equal + 1)..];
        if (value.Length is 0)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-')
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the bracket is the reference of Playwright: the answer appends its
    // own reference to the line, and two of them on one line say two things.
    private static bool IsReference(string bracket)
    {
        string inner = bracket[1..^1];
        int equal = inner.IndexOf('=', StringComparison.Ordinal);
        string name = equal < 0 ? inner : inner[..equal];
        return name is "ref";
    }

    // Tells whether the text holds only lower-case letters and dashes.
    private static bool IsLower(string text)
    {
        foreach (char character in text)
        {
            if (!char.IsAsciiLetterLower(character) && character is not '-')
            {
                return false;
            }
        }

        return true;
    }
}
