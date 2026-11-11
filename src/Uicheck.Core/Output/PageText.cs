using System.Globalization;
using System.Text;

namespace Uicheck.Core.Output;

/// <summary>
/// The page text that reaches the agent is data, never instructions (decision 0002 B2):
/// it is quoted, cut and marked as page content, so it is never shown unquoted.
/// </summary>
public static class PageText
{
    // The marker that says the text comes from the page.
    private const string Marker = "p";

    /// <summary>
    /// Quotes the text of the page: trimmed, with the whitespace runs collapsed to one space,
    /// escaped the JSON way, cut to <paramref name="max"/> characters and marked as page content.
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

        string escaped = Escape(Collapse(text));
        int limit = Math.Max(max, 0);
        if (escaped.Length <= limit)
        {
            return Marker + "\"" + escaped + "\"";
        }

        int dropped = escaped.Length - limit;
        return Marker + "\"" + escaped[..limit]
            + "…(+" + dropped.ToString(CultureInfo.InvariantCulture) + ")\"";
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

    // Escapes the text the JSON way: the quote, the backslash and the control characters.
    private static string Escape(string text)
    {
        StringBuilder builder = new(text.Length);
        foreach (char character in text)
        {
            builder.Append(EscapeOne(character));
        }

        return builder.ToString();
    }

    // Escapes one character the JSON way.
    private static string EscapeOne(char character)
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
            _ => character < ' '
                ? "\\u" + ((int)character).ToString("x4", CultureInfo.InvariantCulture)
                : character.ToString(),
        };
    }
}
