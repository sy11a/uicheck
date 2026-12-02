namespace Uicheck.Core.Park;

// The reader of the notes of the tabs at the end of an answer, exactly as the browser commands
// write them, one per "; ":
//   opened tab t<n> <url>[ loading]
//   closed tab t<n>[ (crashed|cap|unfollowed)]
//   <n> other tab[s] lost
//   <n> new tab[s] closed (cap)
//   +<n> more tab notes: tabs
// A URL is one or two pieces, each a quote of page text or a run of plain marks; no note holds a
// ";" (the URL drops its matrix parameters, a quote of an origin holds none). The notes are read
// from the end: a note is taken off only when the whole rest of the line after its "; " is one,
// so the text of a page (always quoted, its quotes escaped) can never end the line as a note.
internal static class TabNoteReader
{
    // The separator in front of every note.
    private const string Separator = "; ";

    // The answer without the notes of the tabs at its end.
    internal static string Without(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string rest = line;
        while (true)
        {
            int at = rest.LastIndexOf(Separator, StringComparison.Ordinal);
            if (at < 0 || !IsNote(rest[(at + Separator.Length)..]))
            {
                return rest;
            }

            rest = rest[..at];
        }
    }

    // Tells whether the text is one note, whole.
    private static bool IsNote(string text)
    {
        AnswerScanner scanner = new(text);
        if (scanner.Take("opened tab t"))
        {
            return Opened(scanner);
        }

        if (scanner.Take("closed tab t"))
        {
            return Closed(scanner);
        }

        return scanner.Take("+") ? More(scanner) : Count(scanner);
    }

    // The rest of a tab that came: its number, its URL, maybe loading.
    private static bool Opened(AnswerScanner scanner)
    {
        if (scanner.Number() is null || !scanner.Take(" ") || !Url(scanner))
        {
            return false;
        }

        return scanner.AtEnd || (scanner.Take(" loading") && scanner.AtEnd);
    }

    // The rest of a tab that went: its number, maybe why.
    private static bool Closed(AnswerScanner scanner)
    {
        if (scanner.Number() is null)
        {
            return false;
        }

        bool why = scanner.AtEnd || scanner.Take(" (crashed)") || scanner.Take(" (cap)") || scanner.Take(" (unfollowed)");
        return why && scanner.AtEnd;
    }

    // The rest of the count of the notes past the most shown.
    private static bool More(AnswerScanner scanner) =>
        scanner.Number() is not null && scanner.Take(" more tab notes: tabs") && scanner.AtEnd;

    // A count of tabs lost with a replaced browser, or closed at once over the cap.
    private static bool Count(AnswerScanner scanner)
    {
        if (scanner.Number() is null)
        {
            return false;
        }

        bool counted = scanner.Take(" other tab lost") || scanner.Take(" other tabs lost")
            || scanner.Take(" new tab closed (cap)") || scanner.Take(" new tabs closed (cap)");
        return counted && scanner.AtEnd;
    }

    // Reads the URL of a tab: one or two pieces, each a quote of page text or a run of plain
    // marks (an origin and a path, either of them quoted).
    private static bool Url(AnswerScanner scanner)
    {
        if (!Piece(scanner))
        {
            return false;
        }

        _ = Piece(scanner);
        return true;
    }

    // Reads one piece of a URL.
    private static bool Piece(AnswerScanner scanner) =>
        scanner.AtQuote ? scanner.Quote() is not null : scanner.Plain() is not null;
}
