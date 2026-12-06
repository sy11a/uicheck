using System.Globalization;
using System.Text;

namespace Uicheck.Core.Output;

/// <summary>
/// The page text that reaches the agent is data, never instructions:
/// it is quoted, cut and marked as page content, so it is never shown unquoted.
/// </summary>
public static class PageText
{
    // The marker that says the text comes from the page.
    private const string Marker = "p";

    // The start of the mark of a cut quote, …(+N): the count of the dropped characters follows.
    private const string CutMark = "…(+";

    /// <summary>
    /// Shows the path of a page as it may reach an answer: the path holds no query and no
    /// fragment, the matrix parameters after the first <c>;</c> are dropped, it is cut to
    /// <paramref name="max"/> characters, and it is quoted as page content when it holds
    /// a character that may not reach an answer.
    /// </summary>
    /// <param name="path">The path of the page.</param>
    /// <param name="max">The number of characters the path may hold.</param>
    /// <returns>The path, for example <c>/api/save</c> or <c>p"/a b"</c>.</returns>
    public static string Path(string? path, int max = 80)
    {
        if (path is null)
        {
            return string.Empty;
        }

        // The matrix parameters of a path may hold tokens: they never reach an answer.
        int matrix = path.IndexOf(';', StringComparison.Ordinal);
        string trimmed = matrix < 0 ? path : path[..matrix];

        // The cut cannot split a pair of surrogates: it is reached only for a safe path,
        // and a safe path holds the ASCII letters, the digits and the marks of a path.
        string cut = trimmed.Length <= max ? trimmed : trimmed[..Math.Max(max - 1, 0)] + "…";
        return IsSafe(trimmed) ? cut : Quote(trimmed, max);
    }

    /// <summary>
    /// Shows a local file path as it may reach an answer: the path is the agent's own, never
    /// page content. It is shown as is when it holds only the ASCII letters, the digits and
    /// the marks of a path on Linux or Windows (<c>/ \ : . _ ~ -</c>), cut to
    /// <paramref name="max"/> characters; otherwise it is quoted as a value of the agent
    /// (<see cref="QuoteOwn"/>), escaped and cut without the marker of page content.
    /// </summary>
    /// <param name="path">The local file path.</param>
    /// <param name="max">The number of characters the path may hold.</param>
    /// <returns>The path, for example <c>C:\Users\lab\x</c> or <c>"/a b"</c>.</returns>
    public static string LocalPath(string? path, int max = 80)
    {
        if (path is null)
        {
            return string.Empty;
        }

        if (!IsSafeLocal(path))
        {
            return QuoteOwn(path, max);
        }

        // The cut cannot split an escape or a pair of surrogates: a safe path holds only ASCII.
        return path.Length <= max ? path : path[..Math.Max(max - 1, 0)] + "…";
    }

    /// <summary>
    /// Quotes the text of the page: trimmed, with the whitespace runs collapsed to one space,
    /// escaped the JSON way, cut to <paramref name="max"/> characters and marked as page content.
    /// The escape writes every code point that may not reach an answer as <c>\uXXXX</c>: the
    /// control, format, surrogate, private use and unassigned code points, the line and the
    /// paragraph separators, the code points that hide or reorder the text and the code points
    /// that are invisible by default. The cut falls between the text elements, so it never ends
    /// inside an escape, between the halves of a pair of surrogates nor between a character
    /// and its combining marks.
    /// A <see langword="null"/> text gives an empty quote.
    /// </summary>
    /// <param name="text">The text as it was seen on the page.</param>
    /// <param name="max">The number of characters the quote may hold.</param>
    /// <returns>The quoted text, for example <c>p"Save"</c>.</returns>
    public static string Quote(string? text, int max = 80)
    {
        if (text is null)
        {
            return Marker + "\"\"";
        }

        return Marker + Escaped(Collapse(text), max);
    }

    /// <summary>
    /// Quotes a value of the agent itself: escaped and cut as <see cref="Quote"/> escapes and
    /// cuts the text of the page, so the value can never break the line of the answer, but
    /// neither trimmed nor collapsed, and without the marker of page content.
    /// </summary>
    /// <param name="text">The value of the agent.</param>
    /// <param name="max">The number of characters the quote may hold.</param>
    /// <returns>The quoted value, for example <c>"Save"</c>.</returns>
    public static string QuoteOwn(string text, int max = 80)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Escaped(text, max);
    }

    /// <summary>
    /// Tells whether a quote that <see cref="Quote"/> or <see cref="QuoteOwn"/> wrote was cut:
    /// it ends with the mark of the cut, <c>…(+N)</c> before the closing quote. A text that
    /// itself ends with such a mark reads as cut too.
    /// </summary>
    /// <param name="quote">The quote, with or without the marker of page content.</param>
    /// <returns>True when the quote ends with the mark of a cut.</returns>
    public static bool IsCut(string quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        int open = quote.LastIndexOf(CutMark, StringComparison.Ordinal);
        if (open < 0 || !quote.EndsWith(")\"", StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> digits = quote.AsSpan(open + CutMark.Length, quote.Length - open - CutMark.Length - 2);
        return digits.Length > 0 && !digits.ContainsAnyExceptInRange('0', '9');
    }

    // The text escaped and cut, in its quotes. The cut keeps the text elements that fit in the
    // limit: the text element that does not fit is dropped whole. The escaped text is built
    // only up to the limit, the rest of the text is counted.
    private static string Escaped(string text, int max)
    {
        int limit = Math.Max(max, 0);
        StringBuilder builder = new();
        int used = 0;
        int index = 0;
        while (index < text.Length)
        {
            int end = index + StringInfo.GetNextTextElementLength(text, index);
            int length = Length(text, index, end);
            if (used + length > limit)
            {
                break;
            }

            while (index < end)
            {
                Piece piece = Piece.At(text, index, out int next);
                piece.Append(builder);
                index = next;
            }

            used += length;
        }

        string body = builder.ToString();
        if (index == text.Length)
        {
            return "\"" + body + "\"";
        }

        // The count of the dropped characters counts the characters of the escaped text
        // the cut did not keep: they are counted, not built.
        int dropped = Length(text, index, text.Length);
        return "\"" + body + CutMark + dropped.ToString(CultureInfo.InvariantCulture) + ")\"";
    }

    // The number of characters of the escaped text of a part of the text.
    private static int Length(string text, int start, int end)
    {
        int length = 0;
        int index = start;
        while (index < end)
        {
            Piece piece = Piece.At(text, index, out int next);
            length += piece.Length;
            index = next;
        }

        return length;
    }

    /// <summary>
    /// Cuts the text to at most <paramref name="length"/> characters between two code points:
    /// the cut never splits the halves of a pair of surrogates, so it may keep one character less.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The number of characters the text may keep.</param>
    /// <returns>The start of the text.</returns>
    internal static string CutBetweenCodePoints(string text, int length)
    {
        if (length <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= length)
        {
            return text;
        }

        bool splitsAPair = char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]);
        return text[..(splitsAPair ? length - 1 : length)];
    }

    // Tells whether the path holds only the characters that may reach an answer.
    private static bool IsSafe(string path)
    {
        foreach (char character in path)
        {
            bool safe = char.IsAsciiLetterOrDigit(character)
                || character is '/' or '.' or '_' or '~' or '-';
            if (!safe)
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the local path holds only the characters that may reach an answer as is.
    private static bool IsSafeLocal(string path)
    {
        foreach (char character in path)
        {
            bool safe = char.IsAsciiLetterOrDigit(character)
                || character is '/' or '\\' or ':' or '.' or '_' or '~' or '-';
            if (!safe)
            {
                return false;
            }
        }

        return true;
    }

    // Trims the text and turns every run of whitespace into one space.
    private static string Collapse(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length is 0)
        {
            return string.Empty;
        }

        StringBuilder builder = new(trimmed.Length);
        bool inRun = false;
        foreach (char character in trimmed)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!inRun)
                {
                    builder.Append(' ');
                    inRun = true;
                }
            }
            else
            {
                builder.Append(character);
                inRun = false;
            }
        }

        return builder.ToString();
    }

    // The JSON escape of the character, when the JSON has one for it.
    private static string? JsonEscape(char character)
    {
        return character switch
        {
            '\\' => "\\\\",
            '"' => "\\\"",
            '\b' => "\\b",
            '\f' => "\\f",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            _ => null,
        };
    }

    // The escape of one unit of UTF-16: the four hex digits of the unit.
    private static string Unit(char unit) =>
        "\\u" + ((int)unit).ToString("x4", CultureInfo.InvariantCulture);

    // Tells whether the code point may not reach an answer: the control, format, surrogate,
    // private use and unassigned code points, the line and the paragraph separators, the
    // code points that hide or reorder the text and the code points that are invisible.
    private static bool MustEscape(int codePoint)
    {
        if (codePoint is 0x2028 or 0x2029 || IsHidden(codePoint))
        {
            return true;
        }

        if (!Rune.TryCreate(codePoint, out Rune rune))
        {
            // A surrogate alone is no code point: it never reaches an answer.
            return true;
        }

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
            or UnicodeCategory.Format
            or UnicodeCategory.Surrogate
            or UnicodeCategory.PrivateUse
            or UnicodeCategory.OtherNotAssigned;
    }

    // Tells whether the code point hides or reorders the text for the one that reads it:
    // the control characters of the C1 block, the zero-width characters, the controls of
    // the direction of the text and the byte order mark.
    // The code point is given as a number: the code points that are invisible by default
    // live above the basic plane, so a character would not hold them.
    private static bool IsHidden(int codePoint)
    {
        return codePoint switch
        {
            >= 0x007f and <= 0x009f => true,
            >= 0x200b and <= 0x200f => true,
            >= 0x202a and <= 0x202e => true,
            0x2060 => true,
            >= 0x2066 and <= 0x2069 => true,
            0xfeff => true,

            // The code points that are invisible by default: they show nothing, but they
            // may carry a hidden text, so they never reach an answer.
            0x034f => true,
            >= 0x115f and <= 0x1160 => true,
            >= 0x17b4 and <= 0x17b5 => true,
            >= 0x180b and <= 0x180d => true,
            0x180f => true,
            0x3164 => true,
            >= 0xfe00 and <= 0xfe0f => true,
            0xffa0 => true,
            >= 0xe0100 and <= 0xe01ef => true,
            _ => false,
        };
    }

    // One piece of the escaped text: the code point itself when it may reach an answer,
    // the escape of it otherwise. The length of the piece is known without building it,
    // so the characters the cut drops are counted without a string per code point.
    private readonly struct Piece
    {
        private readonly PieceKind _kind;
        private readonly char _high;
        private readonly char _low;

        private Piece(PieceKind kind, int length, char high, char low)
        {
            _kind = kind;
            Length = length;
            _high = high;
            _low = low;
        }

        // The piece of the code point that starts at the index of the text, and the index
        // of the next code point.
        public static Piece At(string text, int index, out int next)
        {
            char first = text[index];
            if (char.IsSurrogatePair(text, index))
            {
                char second = text[index + 1];
                next = index + 2;
                int codePoint = char.ConvertToUtf32(highSurrogate: first, lowSurrogate: second);
                return MustEscape(codePoint)
                    ? new Piece(PieceKind.EscapedPair, 12, high: first, low: second)
                    : new Piece(PieceKind.Two, 2, high: first, low: second);
            }

            if (char.IsSurrogate(first))
            {
                // A lone surrogate is no code point: it is escaped on its own.
                next = index + 1;
                return new Piece(PieceKind.Escaped, 6, high: first, low: '\0');
            }

            next = index + 1;
            string? json = JsonEscape(first);
            if (json is not null)
            {
                return new Piece(PieceKind.Two, 2, high: json[0], low: json[1]);
            }

            return MustEscape(first)
                ? new Piece(PieceKind.Escaped, 6, high: first, low: '\0')
                : new Piece(PieceKind.Raw, 1, high: first, low: '\0');
        }

        // The length of the piece in characters.
        public int Length { get; }

        // Writes the piece of the escaped text.
        public void Append(StringBuilder builder)
        {
            switch (_kind)
            {
                case PieceKind.Raw:
                    {
                        builder.Append(_high);
                        break;
                    }

                case PieceKind.Two:
                    {
                        builder.Append(_high);
                        builder.Append(_low);
                        break;
                    }

                case PieceKind.Escaped:
                    {
                        builder.Append(Unit(_high));
                        break;
                    }

                default:
                    {
                        builder.Append(Unit(_high));
                        builder.Append(Unit(_low));
                        break;
                    }
            }
        }
    }

    // The kind of a piece of the escaped text.
    private enum PieceKind
    {
        // The raw text of a code point of the basic plane: one character.
        Raw,

        // The two characters of a piece: the raw text of the two units of a code point
        // above the basic plane, or the escape of the JSON of a character.
        Two,

        // The escape of one unit of UTF-16: six characters.
        Escaped,

        // The escapes of the two units of UTF-16 of a code point above the basic plane:
        // twelve characters.
        EscapedPair,
    }
}
