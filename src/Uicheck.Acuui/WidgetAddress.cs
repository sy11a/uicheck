using System.Text;

namespace Uicheck.Acuui;

/// <summary>
/// An address of a widget of a dashboard as the agent typed it: the widget by its caption or
/// its GUID, and optionally a row of it, a column of that row and an attribute of that cell.
/// The strings hold the text the agent typed, unescaped; they are matched against the page as
/// visible text (<see cref="Visible"/>).
/// </summary>
/// <param name="Caption">The caption of the widget; null when the address names it by its GUID.</param>
/// <param name="Id">The GUID of the widget; null when the address names it by its caption.</param>
/// <param name="RowIndex">The row of the widget, from 1; null when the address names no row by its place.</param>
/// <param name="RowName">The text of the first named cell of the row; null when the address names no row by it.</param>
/// <param name="Column">The column of the row, by the visible text of its header; null when the address names no cell.</param>
/// <param name="Attribute">The attribute of the cell (<c>title</c> or <c>aria-label</c>); null for the cell itself.</param>
internal sealed record WidgetAddress(
    string? Caption,
    Guid? Id,
    int? RowIndex,
    string? RowName,
    string? Column,
    string? Attribute)
{
    /// <summary>
    /// Gets a value indicating whether the address names a row of the widget.
    /// </summary>
    public bool HasRow => RowIndex is not null || RowName is not null;

    /// <summary>
    /// Tells whether a widget is the one the address names: by its GUID, compared as a GUID
    /// (ignoring case), or by its caption, compared as visible text.
    /// </summary>
    /// <param name="id">The GUID of the widget.</param>
    /// <param name="caption">The caption of the widget; null when it has none.</param>
    /// <returns>True when the address names the widget.</returns>
    public bool Names(Guid id, string? caption)
    {
        if (Id is { } wanted)
        {
            return wanted == id;
        }

        return Caption is not null
            && caption is not null
            && string.Equals(Visible(Caption), Visible(caption), StringComparison.Ordinal);
    }

    /// <summary>
    /// The visible form of a text: trimmed, with every run of whitespace collapsed to one space.
    /// Captions, row names and column headers of the page and of the address compare in this form,
    /// ordinally.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The visible form.</returns>
    public static string Visible(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder builder = new(text.Length);
        bool space = false;
        foreach (char character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                _ = builder.Append(' ');
                space = false;
            }

            _ = builder.Append(character);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Tells whether a text is a GUID in the form the addresses and the page use: 8-4-4-4-12
    /// hexadecimal digits with dashes, in either case, and nothing else.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True when the text is such a GUID.</returns>
    public static bool IsGuidText(string? text)
    {
        if (text is not { Length: 36 })
        {
            return false;
        }

        for (int index = 0; index < text.Length; index++)
        {
            bool dash = index is 8 or 13 or 18 or 23;
            if (dash ? text[index] is not '-' : !char.IsAsciiHexDigit(text[index]))
            {
                return false;
            }
        }

        return true;
    }
}
