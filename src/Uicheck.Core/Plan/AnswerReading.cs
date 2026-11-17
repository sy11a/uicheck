using System.Text.Json;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

// The documented answer lines of the commands, read the way the commands write them (decision
// Q-B). A reader that meets anything else gives up with null: the text of a page is never
// interpreted, only compared.
internal static class AnswerReading
{
    // The heads of the answer of a restart of the browser or of the page (BrowserCommand).
    private static readonly string[] _restartHeads = ["browser restarted: ", "page restarted: "];

    // The end of the head of a restart, before the answer of the command itself.
    private const string RestartTail = ", marks lost; ";

    // The answer of the command without the head of a restart; restarted tells whether one was there.
    internal static string WithoutRestart(string line, out bool restarted)
    {
        restarted = false;
        foreach (string head in _restartHeads)
        {
            int tail = line.IndexOf(RestartTail, StringComparison.Ordinal);
            if (line.StartsWith(head, StringComparison.Ordinal) && tail > 0)
            {
                restarted = true;
                return line[(tail + RestartTail.Length)..];
            }
        }

        return line;
    }

    // The text of a get whose whole answer is one quote of page text p"...": the unescaped text,
    // and whether the quote was cut (…(+N)). Null when the answer is no such quote.
    internal static string? Quote(string line, out bool cut)
    {
        cut = false;
        AnswerScanner scanner = new(line);
        string? quote = scanner.Quote();
        if (quote is null || !scanner.AtEnd)
        {
            return null;
        }

        string json = quote[1..];
        cut = IsCut(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.GetString();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Not a quote that reads, or one whose text is no valid UTF-16 (a lone surrogate
            // p"\ud800" makes GetString throw InvalidOperationException): no text, a normal fail.
            return null;
        }
    }

    // The rows of a grid: "N rows", maybe with the counter of the grid "(p"...")".
    internal static int? Rows(string line)
    {
        AnswerScanner scanner = new(line);
        if (scanner.Number() is not { } rows || !scanner.Take(" rows"))
        {
            return null;
        }

        if (scanner.AtEnd)
        {
            return rows;
        }

        return scanner.Take(" (") && scanner.Quote() is not null && scanner.Take(")") && scanner.AtEnd ? rows : null;
    }

    // The counts of an errors: "C console, P page errors since mark M", then the listed errors.
    internal static (int Console, int Page)? Errors(string line)
    {
        AnswerScanner scanner = new(line);
        if (scanner.Number() is not { } console || !scanner.Take(" console, ")
            || scanner.Number() is not { } page || !scanner.Take(" page errors since mark ") || scanner.Number() is null)
        {
            return null;
        }

        return (console, page);
    }

    // The count of a find: "N match[es]: ..." or a miss "0 matches: ..." / "0 visible; ...".
    internal static int? Find(string line)
    {
        if (line.StartsWith("0 matches: ", StringComparison.Ordinal) || line.StartsWith("0 visible; ", StringComparison.Ordinal))
        {
            return 0;
        }

        AnswerScanner scanner = new(line);
        if (scanner.Number() is not { } count)
        {
            return null;
        }

        return scanner.Take(count is 1 ? " match: " : " matches: ") ? count : null;
    }

    // The stale verdict of a cache: yes, no or unknown after "build=<b> page=<b> stale=" at the
    // start of the line, a build being a quote of page text or a word; null when the answer is no
    // cache line. A stale= inside a quote never counts.
    internal static string? Stale(string line)
    {
        AnswerScanner scanner = new(line);
        bool head = scanner.Take("build=") && scanner.QuoteOrWord() is not null
            && scanner.Take(" page=") && scanner.QuoteOrWord() is not null
            && scanner.Take(" stale=");
        return head ? scanner.Word() : null;
    }

    // The reading of a net with its JSON path.
    internal static NetReading? Net(string line, string? path) => NetAnswerReader.Read(line, path);

    // The value of a JSON path of a net as the plan compares it: a quote of page text
    // unescaped, or the bare word (a number, a boolean, missing, not-json).
    internal static string? NetValue(string token)
    {
        if (!token.StartsWith("p\"", StringComparison.Ordinal))
        {
            return token;
        }

        return Quote(token, out bool cut) is { } text && !cut ? text : null;
    }

    // The why of an answer that missed its address (section 5): miss, hidden, or null.
    internal static string? Miss(string line)
    {
        if (line.StartsWith("unknown field: ", StringComparison.Ordinal)
            || line.StartsWith("not found: ", StringComparison.Ordinal)
            || line.StartsWith("0 matches: ", StringComparison.Ordinal)
            || line.StartsWith("unknown ref: ", StringComparison.Ordinal))
        {
            return "miss";
        }

        return line.StartsWith("not shown: ", StringComparison.Ordinal) || line.StartsWith("0 visible; ", StringComparison.Ordinal)
            ? "hidden"
            : null;
    }

    // The build an open answered, as its quote: build=p"..." ; null when it named none.
    internal static string? Build(string line)
    {
        int at = line.IndexOf(" build=p\"", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        AnswerScanner scanner = new(line[(at + " build=".Length)..]);
        return scanner.Quote();
    }

    // Tells whether the JSON string of a quote ends with the mark of a cut, …(+N).
    private static bool IsCut(string json)
    {
        int open = json.LastIndexOf("…(+", StringComparison.Ordinal);
        if (open < 0 || !json.EndsWith(")\"", StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> digits = json.AsSpan(open + 3, json.Length - open - 5);
        return digits.Length > 0 && !digits.ContainsAnyExceptInRange('0', '9');
    }
}
