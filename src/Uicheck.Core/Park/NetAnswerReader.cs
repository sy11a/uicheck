namespace Uicheck.Core.Park;

// The reader of the answer of a net step, exactly as the net command writes it:
// "<count> match[es]", then ": " and the listed matches separated by "; ", then maybe
// "; +<rest> more: <spill>". One match: <method> <path> <status> <size>[ <jsonPath>=<value>].
// The value keeps its token verbatim. Anything else, a pending request or a value that was not
// read gives up: null.
internal static class NetAnswerReader
{
    // The methods the net command writes as bare words; a step with any other is refused.
    private static readonly string[] _methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    // The reading of the answer; null when it cannot be read whole.
    internal static NetReading? Read(string answer, string? path)
    {
        AnswerScanner scanner = new(answer);
        if (scanner.Number() is not { } count || !scanner.Take(count is 1 ? " match" : " matches"))
        {
            return null;
        }

        if (count is 0)
        {
            return scanner.AtEnd ? new NetReading(0, []) : null;
        }

        return scanner.Take(": ") ? Matches(scanner, count, path) : null;
    }

    // The listed matches, then the end of the answer or the tail of the spill.
    private static NetReading? Matches(AnswerScanner scanner, int count, string? path)
    {
        List<NetReading.Match> matches = [];
        while (true)
        {
            NetReading.Match? match = Item(scanner, path);
            if (match is null)
            {
                return null;
            }

            matches.Add(match);
            if (scanner.AtEnd)
            {
                return matches.Count == count ? new NetReading(count, matches) : null;
            }

            if (scanner.Take("; +"))
            {
                return Spill(scanner, count, matches);
            }

            if (!scanner.Take("; "))
            {
                return null;
            }
        }
    }

    // The tail of a spilled answer: the rest must be the matches that are not listed.
    private static NetReading? Spill(AnswerScanner scanner, int count, List<NetReading.Match> matches)
    {
        bool read = scanner.Number() is { } rest && scanner.Take(" more: ") && rest == count - matches.Count;
        return read ? new NetReading(count, matches) : null;
    }

    // One listed match.
    private static NetReading.Match? Item(AnswerScanner scanner, string? path)
    {
        string? method = Method(scanner);
        bool read = method is not null
            && scanner.Take(" ") && scanner.QuoteOrWord() is not null
            && scanner.Take(" ");
        if (!read || scanner.Number() is not { } status || !scanner.Take(" ") || !Size(scanner))
        {
            // A pending request has no status: its answer is no answer to assert.
            return null;
        }

        if (path is null)
        {
            return new NetReading.Match(method!, status, Value: null);
        }

        // A value whose body did not come in was not read: like a pending request, it is no
        // answer to assert. A string of the body that says pending is a quote, never this word.
        string? value = scanner.Take(" " + path + "=") ? Value(scanner) : null;
        return value is null || string.Equals(value, NetWords.Pending, StringComparison.Ordinal)
            ? null
            : new NetReading.Match(method!, status, value);
    }

    // The method: a bare word of the standard list; a quoted method gives up.
    private static string? Method(AnswerScanner scanner)
    {
        if (scanner.AtQuote)
        {
            return null;
        }

        string? word = scanner.Word();
        return word is not null && _methods.Contains(word, StringComparer.Ordinal) ? word : null;
    }

    // The size of the body: "pending" or the number of bytes with " B".
    private static bool Size(AnswerScanner scanner) =>
        scanner.Take("pending") || (scanner.Size() && scanner.Take(" B"));

    // The value of the JSON path: its token verbatim, a whole quote of page text or a word,
    // so a string, a number, a boolean and a missing path stay distinct.
    private static string? Value(AnswerScanner scanner) => scanner.QuoteOrWord();
}
