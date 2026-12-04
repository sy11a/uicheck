using System.Globalization;
using System.Text;

namespace Uicheck.Core.Output;

/// <summary>
/// Writes the answers of the commands: one line, never longer than the cap, and spilled
/// to the out directory when the answer does not fit.
/// </summary>
public sealed class AnswerWriter
{
    // The room the tail of a spilled answer takes in the cap.
    private const int SpillReserve = 200;

    // The name of a spill whose command is empty.
    private const string FallbackCommand = "out";

    // The marker of a paragraph in a one-line answer.
    private const string ParagraphMark = " ¶ ";

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _outDirectory;
    private readonly int _cap;
    private readonly int _topItems;
    private readonly string _sessionHint;
    private readonly Lock _gate = new();
    private int _nextSequence;

    // The tail of the spill that ends the last answer the writer wrote: the hint of a spilled
    // line or of a spilled list; null when that answer ended with none. An answer that ends with
    // it already spilled, and is never spilled again. Under the gate.
    private string? _lastTail;

    /// <summary>
    /// Starts a writer for the answers of one session.
    /// </summary>
    /// <param name="outDirectory">The directory the spills go to: the out directory of the session.</param>
    /// <param name="cap">The number of characters an answer may hold.</param>
    /// <param name="topItems">The number of items an answer shows before it spills.</param>
    /// <param name="session">
    /// The session the hint of a spill names (<c>uicheck more &lt;seq&gt; --session &lt;s&gt;</c>);
    /// null when the hint names none. The caller passes a fixed name of its own, never input.
    /// </param>
    public AnswerWriter(string outDirectory, int cap = 8000, int topItems = 10, string? session = null)
    {
        ArgumentNullException.ThrowIfNull(outDirectory);

        _outDirectory = outDirectory;
        _cap = cap;
        _topItems = topItems;
        _sessionHint = session is null ? string.Empty : " --session " + session;
        _nextSequence = NextFreeSequence(outDirectory) - 1;
    }

    /// <summary>
    /// Writes one line: the text of a single answer, with the newlines shown as paragraph marks.
    /// A text that does not fit the cap spills, and the line points to the spill.
    /// </summary>
    /// <param name="text">The text of the answer.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="command">The name of the command: it names the spill file.</param>
    /// <returns>The answer, never longer than the cap.</returns>
    public Answer Line(string text, ExitCode code = ExitCode.Ok, string command = "") =>
        LineKeepingEnd(text, string.Empty, code, command);

    /// <summary>
    /// Writes one line as <see cref="Line"/> does, with an end that stays visible: the end takes
    /// its room in the cap before the text is cut, and follows the tail of the spill when the
    /// line spills. The spill holds the text and the end. An end longer than the room it has is
    /// cut after the tail of the spill, so the line never passes the cap. A text that ends with
    /// the tail of the spill of the last answer the writer wrote (a list or a line it spilled
    /// already, maybe with words in front of it) is not spilled again: the text before that tail
    /// is cut to the room left (with a mark of the cut), and the tail and the end follow it.
    /// </summary>
    /// <param name="text">The text of the answer.</param>
    /// <param name="end">The end of the line; empty for none.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="command">The name of the command: it names the spill file.</param>
    /// <returns>The answer, never longer than the cap.</returns>
    public Answer LineKeepingEnd(string text, string end, ExitCode code, string command)
    {
        ArgumentNullException.ThrowIfNull(end);

        lock (_gate)
        {
            string content = text ?? string.Empty;
            string line = SingleLine(content);
            string kept = SingleLine(end);
            string? spilled = _lastTail;
            _lastTail = null;
            if (line.Length + kept.Length <= _cap)
            {
                return new Answer(line + kept, code);
            }

            if (spilled is not null && spilled.Length + kept.Length < _cap && line.EndsWith(spilled, StringComparison.Ordinal))
            {
                string before = line[..^spilled.Length];
                return new Answer(CutMarked(before, _cap - spilled.Length - kept.Length) + spilled + kept, code);
            }

            (int sequence, string path) = Spill(content + end, command);
            string tail = string.Create(
                CultureInfo.InvariantCulture,
                $" … (spilled {path}; uicheck more {sequence}{_sessionHint})");
            string written = Fit(Cut(line, _cap - SpillReserve - kept.Length), tail + kept);
            if (kept.Length is 0 && written.EndsWith(tail, StringComparison.Ordinal))
            {
                _lastTail = tail;
            }

            return new Answer(written, code);
        }
    }

    /// <summary>
    /// Writes a list: the count first, then the top items, then the path of the spill and the
    /// command that reads the rest. The full list spills when there are more items than the
    /// writer shows.
    /// </summary>
    /// <param name="command">The name of the command: it names the spill file.</param>
    /// <param name="noun">The noun of the count: the kind of the items.</param>
    /// <param name="items">The items of the list.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <returns>The answer, never longer than the cap.</returns>
    public Answer List(string command, string noun, IReadOnlyList<string> items, ExitCode code = ExitCode.Ok)
    {
        ArgumentNullException.ThrowIfNull(items);

        return Items(command, string.Create(CultureInfo.InvariantCulture, $"{items.Count} {noun}"), items, code);
    }

    /// <summary>
    /// Writes a list under a head the caller gives: the head first, then the top items, then
    /// the path of the spill and the command that reads the rest, as <see cref="List"/> does
    /// when the head is the count of the items.
    /// </summary>
    /// <param name="command">The name of the command: it names the spill file.</param>
    /// <param name="head">The head of the list: it keeps its place, the items are cut.</param>
    /// <param name="items">The items of the list.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <returns>The answer, never longer than the cap.</returns>
    public Answer Items(string command, string head, IReadOnlyList<string> items, ExitCode code = ExitCode.Ok)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(items);

        lock (_gate)
        {
            _lastTail = null;
            int count = items.Count;
            string prefix = CutHead(head, _cap);
            if (count is 0)
            {
                return new Answer(prefix, code);
            }

            int shown = Math.Min(count, _topItems);
            int rest = count - shown;
            string more = string.Empty;
            if (rest > 0)
            {
                (int sequence, string path) = Spill(JoinLines(items), command);
                more = string.Create(
                    CultureInfo.InvariantCulture,
                    $"; +{rest} more: {path}, uicheck more {sequence}{_sessionHint} --from {_topItems}");
            }

            // The items take what is left of the cap; the count and the hint keep their place.
            int budget = _cap - prefix.Length - 2 - more.Length;
            if (budget < 0)
            {
                // The hint alone does not fit: the hint gives way, the count does not.
                more = Cut(more, Math.Max(_cap - prefix.Length - 2, 0));
                budget = Math.Max(_cap - prefix.Length - 2 - more.Length, 0);
            }

            string body = FitItems(items, shown, budget);
            string line = body.Length > 0 ? prefix + ": " + body + more : prefix + more;
            if (more.Length > 0)
            {
                _lastTail = more;
            }

            return new Answer(line, code);
        }
    }

    /// <summary>
    /// Reserves the next number of the out directory and gives the path of a file of
    /// that number: a picture of the session goes there as well, and so does the spill of
    /// a command of a site layer.
    /// </summary>
    /// <param name="extension">The extension of the file.</param>
    /// <param name="command">The name of the command: it names the file.</param>
    /// <returns>The path of the file; the file itself is not made yet.</returns>
    public string ReserveFile(string extension, string command)
    {
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(command);

        lock (_gate)
        {
            Directory.CreateDirectory(_outDirectory);
            int sequence = Interlocked.Increment(ref _nextSequence);
            string name = string.Create(
                CultureInfo.InvariantCulture,
                $"{sequence:D4}-{Sanitise(command)}{extension}");
            return Path.Combine(_outDirectory, name);
        }
    }

    // Puts the head and the tail together, keeping the cap.
    private string Fit(string head, string tail)
    {
        if (head.Length + tail.Length <= _cap)
        {
            return head + tail;
        }

        if (tail.Length >= _cap)
        {
            return tail[.._cap];
        }

        return string.Concat(head.AsSpan(0, _cap - tail.Length), tail);
    }

    // Cuts a text to the given number of characters between two code points, with the mark that
    // says it was cut; a text within them stays as it is.
    private static string CutMarked(string text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        return limit <= 0 ? string.Empty : PageText.CutBetweenCodePoints(text, limit - 1) + "…";
    }

    // Cuts the text to the given number of characters.
    private static string Cut(string text, int limit)
    {
        if (limit <= 0)
        {
            return string.Empty;
        }

        return text.Length <= limit ? text : text[..limit];
    }

    // Cuts a head longer than the cap between two code points, with the mark that says it was
    // cut; a head within the cap stays as it is. The hint and the items give way to such a head.
    private static string CutHead(string head, int cap)
    {
        if (head.Length <= cap)
        {
            return head;
        }

        return cap <= 0 ? string.Empty : PageText.CutBetweenCodePoints(head, cap - 1) + "…";
    }

    // Shows the items within the budget: the items are cut, the count and the hint are not.
    private static string FitItems(IReadOnlyList<string> items, int shown, int budget)
    {
        if (shown <= 0 || budget <= 0)
        {
            return string.Empty;
        }

        int separators = (shown - 1) * 2;
        int textBudget = budget - separators;
        if (textBudget < 0)
        {
            // Not even the separators fit: the list is cut where it is.
            StringBuilder plain = new(budget);
            for (int index = 0; index < shown; index++)
            {
                if (index > 0)
                {
                    plain.Append("; ");
                }

                plain.Append(items[index]);
                if (plain.Length >= budget)
                {
                    break;
                }
            }

            return Cut(plain.ToString(), budget);
        }

        int share = textBudget / shown;
        int rest = textBudget - (share * shown);
        StringBuilder builder = new(budget);
        for (int index = 0; index < shown; index++)
        {
            if (index > 0)
            {
                builder.Append("; ");
            }

            int room = share + (index < rest ? 1 : 0);
            builder.Append(CutItem(items[index], room));
        }

        return builder.ToString();
    }

    // Cuts one item to the room it has, with a mark that says it was cut.
    private static string CutItem(string item, int room)
    {
        if (room <= 0)
        {
            return string.Empty;
        }

        if (item.Length <= room)
        {
            return item;
        }

        return room is 1 ? "…" : item[..(room - 1)] + "…";
    }

    // Turns the text into one line: a newline becomes a paragraph mark.
    private static string SingleLine(string text)
    {
        if (text.IndexOf('\n', StringComparison.Ordinal) < 0
            && text.IndexOf('\r', StringComparison.Ordinal) < 0)
        {
            return text;
        }

        return text.Replace("\r\n", ParagraphMark, StringComparison.Ordinal)
            .Replace("\r", ParagraphMark, StringComparison.Ordinal)
            .Replace("\n", ParagraphMark, StringComparison.Ordinal);
    }

    // Writes the content to the next spill file and gives its number and its path.
    private (int Sequence, string Path) Spill(string content, string command)
    {
        Directory.CreateDirectory(_outDirectory);
        int sequence = Interlocked.Increment(ref _nextSequence);
        string name = string.Create(CultureInfo.InvariantCulture, $"{sequence:D4}-{Sanitise(command)}.txt");
        string path = Path.Combine(_outDirectory, name);
        File.WriteAllText(path, Normalise(content), _utf8);
        return (sequence, path);
    }

    // Puts one item per line, the way the list was shown.
    private static string JoinLines(IReadOnlyList<string> items)
    {
        StringBuilder builder = new();
        for (int index = 0; index < items.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('\n');
            }

            builder.Append(items[index]);
        }

        return builder.ToString();
    }

    // The line ends of a spill file are the line feed alone.
    private static string Normalise(string content) =>
        content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    // The name of the command in a file name: the lower-case letters, the digits and the dash.
    private static string Sanitise(string command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return FallbackCommand;
        }

        StringBuilder builder = new(command.Length);
        foreach (char character in command)
        {
            builder.Append(char.IsAsciiLetterOrDigit(character) || character is '-'
                ? char.ToLowerInvariant(character)
                : '-');
        }

        return builder.Length is 0 ? FallbackCommand : builder.ToString();
    }

    // The first free number of the out directory: every file counts (the spills and the shots
    // share the counter), so a new writer of the same folder never reuses a number.
    private static int NextFreeSequence(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return 1;
        }

        int highest = 0;
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            int dash = name.IndexOf('-', StringComparison.Ordinal);
            if (dash <= 0)
            {
                continue;
            }

            if (int.TryParse(name.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out int sequence)
                && sequence > highest)
            {
                highest = sequence;
            }
        }

        return highest + 1;
    }
}
