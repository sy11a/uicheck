namespace Uicheck.Core.Park;

// The reader of the notes of the tabs and of the native dialogs at the end of an answer, exactly
// as the browser commands write them, one per "; ":
//   opened tab t<n> <url>[ loading]
//   closed tab t<n>[ (crashed|cap|unfollowed)]
//   <n> other tab[s] lost
//   <n> new tab[s] closed (cap)
//   +<n> more tab notes: tabs
//   dialog <type> t<n> p"<message>" accepted|dismissed[ armed]
//   dialogs +<n> more
// A URL is one or two pieces, each a quote of page text or a run of plain marks; no note of a tab
// holds a ";" (the URL drops its matrix parameters, a quote of an origin holds none). The message
// of a dialog is a quote of page text and may hold "; ". The notes are read from the end: a note
// is taken off only when the whole rest of the line after its "; " is one, so the text of a page
// (always quoted, its quotes escaped) can never end the line as a note.
internal static class TabNoteReader
{
    // The separator in front of every note.
    private const string Separator = "; ";

    // The head of the note of a dialog.
    private const string DialogHead = "dialog ";

    // The types of a dialog its note names.
    private static readonly string[] _dialogTypes = ["alert", "confirm", "prompt", "beforeunload", "other"];

    // The answer without the notes of the tabs and of the dialogs at its end.
    internal static string Without(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string rest = line;
        while (Last(rest) is { } at)
        {
            rest = rest[..at];
        }

        return rest;
    }

    // Tells whether the notes at the end of the answer say a native dialog no arm answered: a
    // dialog dismissed or accepted without "armed", or a count of dialogs not shown (an arm
    // answers one dialog, and the notes show the first ones: past them at least one was not armed).
    internal static bool HasUnarmedDialog(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string rest = line;
        while (Last(rest) is { } at)
        {
            string note = rest[(at + Separator.Length)..];
            bool unarmed = note.StartsWith(DialogHead, StringComparison.Ordinal)
                ? !note.EndsWith(" armed", StringComparison.Ordinal)
                : note.StartsWith("dialogs +", StringComparison.Ordinal);
            if (unarmed)
            {
                return true;
            }

            rest = rest[..at];
        }

        return false;
    }

    // The place of the "; " in front of the last note of the text; null when the text does not end
    // with a note. The quote of the message of a dialog may hold "; ": a dialog note may start at
    // an earlier separator, when the whole rest from it is that one note.
    private static int? Last(string text)
    {
        int at = text.LastIndexOf(Separator, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        if (IsNote(text[(at + Separator.Length)..]))
        {
            return at;
        }

        for (at = text.AsSpan(0, at).LastIndexOf(Separator, StringComparison.Ordinal); at >= 0;
            at = text.AsSpan(0, at).LastIndexOf(Separator, StringComparison.Ordinal))
        {
            string rest = text[(at + Separator.Length)..];
            if (rest.StartsWith(DialogHead, StringComparison.Ordinal) && IsNote(rest))
            {
                return at;
            }
        }

        return null;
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

        if (scanner.Take(DialogHead))
        {
            return Dialog(scanner);
        }

        if (scanner.Take("dialogs +"))
        {
            return scanner.Number() is not null && scanner.Take(" more") && scanner.AtEnd;
        }

        return scanner.Take("+") ? More(scanner) : Count(scanner);
    }

    // The rest of a dialog that came: its type, its tab, its message, how it was answered, maybe
    // armed.
    private static bool Dialog(AnswerScanner scanner)
    {
        bool head = Array.Exists(_dialogTypes, type => scanner.Take(type + " t"))
            && scanner.Number() is not null && scanner.Take(" ") && scanner.Quote() is not null
            && (scanner.Take(" accepted") || scanner.Take(" dismissed"));
        return head && (scanner.AtEnd || (scanner.Take(" armed") && scanner.AtEnd));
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
