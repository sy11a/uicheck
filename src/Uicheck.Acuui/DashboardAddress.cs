using System.Globalization;
using System.Text;

namespace Uicheck.Acuui;

/// <summary>
/// The grammar of the widget addresses of a dashboard. Pure: no input or output.
/// <code>
/// address   = "Widget[" key "]" [ row cell ]
/// key       = string | "#" guid
/// row       = "[" ( index | string ) "]"
/// cell      = "." column [ "@" attribute ]
/// attribute = "title" | "aria-label"
/// column    = word | string
/// word      = ASCII letter { ASCII letter | digit | "_" }        (1-128 characters)
/// index     = 1-999999999, no leading zero
/// string    = "'" ... "'" | '"' ... '"', with the escapes \' \" \\  (1-128 characters, not blank)
/// guid      = 8-4-4-4-12 hexadecimal digits, either case
/// </code>
/// An address is at most 256 characters, with no whitespace outside its strings and nothing
/// after its end. A string holds no control or format character, no line or paragraph
/// separator and no lone surrogate. A text that does not start with <c>Widget[</c> and then
/// <c>'</c>, <c>"</c>, <c>#</c> or <c>]</c> is not one: the other addresses of the layer and the
/// core take it (<c>Widget[2].Current</c> stays a <c>View[row].Field</c> address).
/// </summary>
internal static class DashboardAddress
{
    /// <summary>
    /// The longest address, as the address of a plan step.
    /// </summary>
    public const int MaxAddress = 256;

    /// <summary>
    /// The longest string or word of an address.
    /// </summary>
    public const int MaxString = 128;

    // The start of every widget address; the name is case-sensitive.
    private const string Prefix = "Widget[";

    // The attributes of a cell an address may read.
    private const string TitleAttribute = "title";
    private const string AriaLabelAttribute = "aria-label";

    // The names a later version may give a meaning: refused now.
    private const string NotInV1 = "not in v1";

    /// <summary>
    /// Parses a widget address.
    /// </summary>
    /// <param name="text">The address as the agent typed it.</param>
    /// <returns>Null when the text is not a widget address; otherwise the address, or the reason
    /// it is refused.</returns>
    public static WidgetParse? Parse(string? text)
    {
        if (text is null
            || text.Length <= Prefix.Length
            || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || text[Prefix.Length] is not ('\'' or '"' or '#' or ']'))
        {
            return null;
        }

        if (text.Length > MaxAddress)
        {
            return Refused("over 256 characters");
        }

        int at = Prefix.Length;
        if (Key(text, ref at, out string? caption, out Guid? id) is { } keyRefusal)
        {
            return Refused(keyRefusal);
        }

        if (at == text.Length)
        {
            return new(new WidgetAddress(caption, id, RowIndex: null, RowName: null, Column: null, Attribute: null), Refusal: null);
        }

        if (AfterWidget(text, at) is { } widgetRefusal)
        {
            return Refused(widgetRefusal);
        }

        at++;
        if (Row(text, ref at, out int? index, out string? name) is { } rowRefusal)
        {
            return Refused(rowRefusal);
        }

        if (Cell(text, ref at, out string? column, out string? attribute) is { } cellRefusal)
        {
            return Refused(cellRefusal);
        }

        return new(new WidgetAddress(caption, id, index, name, column, attribute), Refusal: null);
    }

    // The key of the widget and the bracket that closes it; the reason when it is refused.
    private static string? Key(string text, ref int at, out string? caption, out Guid? id)
    {
        caption = null;
        id = null;
        if (text[at] is '#')
        {
            int close = text.IndexOf(']', at);
            string guid = close < 0 ? text[(at + 1)..] : text[(at + 1)..close];
            if (!WidgetAddress.IsGuidText(guid))
            {
                return "not a GUID";
            }

            id = Guid.ParseExact(guid, "D");
            at += 1 + guid.Length;
        }
        else if (text[at] is not ']')
        {
            if (Quoted(text, ref at, out string value) is { } refusal)
            {
                return refusal;
            }

            caption = value;
        }

        if (caption is not null ? WidgetAddress.Visible(caption).Length is 0 : id is null)
        {
            return "empty caption";
        }

        return Next(text, ref at, ']') ? null : "no ] after the widget";
    }

    // What may follow the widget: a row; the reason when something else does.
    private static string? AfterWidget(string text, int at)
    {
        return text[at] switch
        {
            '[' => null,
            '@' when text[(at + 1)..] is "parameters" or "filters" => NotInV1,
            '@' or '.' => "a column or attribute needs a row",
            _ => "text after the address",
        };
    }

    // The row of the widget after its bracket, and the bracket that closes it; the reason when it
    // is refused.
    private static string? Row(string text, ref int at, out int? index, out string? name)
    {
        index = null;
        name = null;
        if (at < text.Length && text[at] is '\'' or '"')
        {
            if (Quoted(text, ref at, out string value) is { } refusal)
            {
                return refusal;
            }

            if (WidgetAddress.Visible(value).Length is 0)
            {
                return "empty row name";
            }

            name = value;
        }
        else if (at < text.Length && char.IsAsciiDigit(text[at]))
        {
            int start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }

            string digits = text[start..at];
            if (digits[0] is '0' || digits.Length > 9)
            {
                return "index outside 1-999999999";
            }

            index = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        else
        {
            return "a row is an index from 1 or a quoted name";
        }

        return Next(text, ref at, ']') ? null : "no ] after the row";
    }

    // The column of the row and the attribute of the cell, to the end of the text; the reason
    // when they are refused.
    private static string? Cell(string text, ref int at, out string? column, out string? attribute)
    {
        column = null;
        attribute = null;
        if (at < text.Length && text[at] is '@')
        {
            return "an attribute follows a column";
        }

        if (!Next(text, ref at, '.'))
        {
            return "a row needs .Column";
        }

        if (Column(text, ref at, out column) is { } refusal)
        {
            return refusal;
        }

        if (at == text.Length)
        {
            return null;
        }

        if (text[at] is not '@')
        {
            return "text after the address";
        }

        string name = text[(at + 1)..];
        if (name is TitleAttribute or AriaLabelAttribute)
        {
            attribute = name;
            return null;
        }

        return name is "state" ? NotInV1 : "attribute not in v1: title or aria-label";
    }

    // The column: a word or a string; the reason when it is refused.
    private static string? Column(string text, ref int at, out string? column)
    {
        column = null;
        if (at == text.Length)
        {
            return "empty column";
        }

        if (text[at] is '\'' or '"')
        {
            if (Quoted(text, ref at, out string value) is { } refusal)
            {
                return refusal;
            }

            if (WidgetAddress.Visible(value).Length is 0)
            {
                return "empty column";
            }

            column = value;
            return null;
        }

        if (!char.IsAsciiLetter(text[at]))
        {
            return "a bare column starts with a letter";
        }

        int start = at;
        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_'))
        {
            at++;
        }

        if (at - start > MaxString)
        {
            return "a column is over 128 characters";
        }

        column = text[start..at];
        return null;
    }

    // A quoted string at the place, unescaped; the place moves past its closing quote. The reason
    // when it is refused.
    private static string? Quoted(string text, ref int at, out string value)
    {
        char quote = text[at];
        StringBuilder builder = new();
        value = string.Empty;
        at++;
        while (true)
        {
            if (at >= text.Length)
            {
                return "bad string: no closing quote";
            }

            char character = text[at];
            if (character == quote)
            {
                at++;
                break;
            }

            if (character is '\\')
            {
                if (at + 1 >= text.Length || text[at + 1] is not ('\'' or '"' or '\\'))
                {
                    return "bad string: an escape is \\' \\\" or \\\\";
                }

                _ = builder.Append(text[at + 1]);
                at += 2;
                continue;
            }

            int length = Allowed(text, at);
            if (length is 0)
            {
                return "bad string: a control or format character";
            }

            _ = builder.Append(text, at, length);
            at += length;
        }

        if (builder.Length > MaxString)
        {
            return "bad string: over 128 characters";
        }

        value = builder.ToString();
        return null;
    }

    // The number of the UTF-16 units of the character at the place a string may hold: 1, 2 for a
    // pair of surrogates, 0 for a control or format character, a line or paragraph separator, or
    // a lone surrogate.
    private static int Allowed(string text, int at)
    {
        char character = text[at];
        if (char.IsHighSurrogate(character))
        {
            return at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]) ? 2 : 0;
        }

        return char.GetUnicodeCategory(character) switch
        {
            UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.Surrogate => 0,
            _ => 1,
        };
    }

    // Takes the character at the place when it is the one expected.
    private static bool Next(string text, ref int at, char expected)
    {
        if (at >= text.Length || text[at] != expected)
        {
            return false;
        }

        at++;
        return true;
    }

    private static WidgetParse Refused(string reason) => new(Address: null, Refusal: reason);
}
