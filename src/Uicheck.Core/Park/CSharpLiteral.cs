using System.Globalization;
using System.Text;

namespace Uicheck.Core.Park;

/// <summary>
/// The C# literals of a parked test: the text of the journal is the text of the page, so it
/// reaches the source of a test only as a regular string literal in which every unit of
/// UTF-16 outside a short list of plain characters is written as <c>\uXXXX</c>. No verbatim,
/// raw or interpolated literal is ever written.
/// </summary>
public static class CSharpLiteral
{
    /// <summary>
    /// The number of units of UTF-16 a text may hold to become a literal.
    /// </summary>
    public const int MaxUnits = 4096;

    /// <summary>
    /// The regular C# string literal of a text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The literal, quotes included, for example <c>"Save"</c>.</returns>
    /// <exception cref="ArgumentException">The text holds more than <see cref="MaxUnits"/> units.</exception>
    public static string Of(string text)
    {
        if (!TryOf(text, out string literal))
        {
            throw new ArgumentException("The text is too long for a literal.", nameof(text));
        }

        return literal;
    }

    /// <summary>
    /// The regular C# string literal of a text, when the text is not too long.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="literal">The literal, quotes included; empty when the text is too long.</param>
    /// <returns>False when the text holds more than <see cref="MaxUnits"/> units.</returns>
    public static bool TryOf(string text, out string literal)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > MaxUnits)
        {
            literal = string.Empty;
            return false;
        }

        StringBuilder builder = new(text.Length + 2);
        builder.Append('"');
        foreach (char unit in text)
        {
            if (IsPlain(unit))
            {
                builder.Append(unit);
            }
            else
            {
                builder.Append("\\u").Append(((int)unit).ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        builder.Append('"');
        literal = builder.ToString();
        return true;
    }

    /// <summary>
    /// The C# literal of a whole number: its invariant decimal text.
    /// </summary>
    /// <param name="number">The number.</param>
    /// <returns>The literal, for example <c>42</c> or <c>-1</c>.</returns>
    public static string Of(int number) => number.ToString(CultureInfo.InvariantCulture);

    // Tells whether the unit is kept as it is: the ASCII letters and digits, the space and
    // a few marks that mean nothing inside a regular literal.
    private static bool IsPlain(char unit)
    {
        return char.IsAsciiLetterOrDigit(unit)
            || unit is ' ' or '_' or '.' or ',' or ':' or ';' or '/' or '#' or '(' or ')'
                or '[' or ']' or '=' or '*' or '?' or '!' or '@' or '+' or '-';
    }
}
