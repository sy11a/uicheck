using System.Globalization;

namespace Uicheck.Core.Plan;

// A number as a page shows it: parsed invariant with its group commas dropped, an optional
// leading ASCII sign, digits and a decimal point. A trailing % is read as the number shown, not
// divided by 100, and exact. A trailing K, M or B (uppercase only) scales the number by 10^3,
// 10^6 or 10^9 and stands for a range: the shown number rounded to its last digit, so the value
// lies within half a unit of that digit. No space may stand between the number and its suffix;
// exponents, other minus characters and other group separators are not numbers.
internal static class ShownNumber
{
    // Reads the text: the value (the middle of the range of a compact number) and the half-width
    // of its range (0 for a plain number or a %). False when the text is no number this reads,
    // or a compact number whose range does not fit a decimal.
    internal static bool TryRead(string text, out decimal value, out decimal half)
    {
        value = 0;
        half = 0;
        string digits = text.Replace(",", string.Empty, StringComparison.Ordinal);
        int power = digits is [.., char last] ? Power(last) : 0;
        bool percent = digits is [.., '%'];
        if (power > 0 || percent)
        {
            digits = digits[..^1];
            if (digits is not [.., char end] || char.IsWhiteSpace(end))
            {
                return false;
            }
        }

        bool parsed = decimal.TryParse(
            digits,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out decimal shown);
        if (!parsed)
        {
            return false;
        }

        if (power is 0)
        {
            value = shown;
            return true;
        }

        try
        {
            value = shown * Pow10(power);
            half = HalfUnit(shown.Scale, power);
            return true;
        }
        catch (OverflowException)
        {
            value = 0;
            return false;
        }
    }

    // The power of ten of a compact suffix, 0 for any other character.
    private static int Power(char suffix)
    {
        return suffix switch
        {
            'K' => 3,
            'M' => 6,
            'B' => 9,
            _ => 0,
        };
    }

    // Half a unit of the last shown digit, scaled by the suffix: 5 × 10^(power − scale − 1).
    // The parsed scale is at most 28, so the negative exponent stays a valid decimal scale.
    private static decimal HalfUnit(int scale, int power)
    {
        int exponent = power - scale - 1;
        return exponent >= 0
            ? 5 * Pow10(exponent)
            : new decimal(5, 0, 0, isNegative: false, scale: (byte)-exponent);
    }

    // 10^power for a power from 0 to 9.
    private static decimal Pow10(int power)
    {
        decimal result = 1;
        for (int i = 0; i < power; i++)
        {
            result *= 10;
        }

        return result;
    }
}
