using System.Globalization;

namespace Uicheck.Core;

/// <summary>
/// The words of the tab command, shared by the command, the plans and the parked tests:
/// <c>tab t&lt;n&gt;</c>, <c>tab new &lt;target&gt;</c> and <c>tab close t&lt;n&gt;</c>.
/// </summary>
public static class TabWords
{
    /// <summary>
    /// The word that opens a new tab.
    /// </summary>
    public const string New = "new";

    /// <summary>
    /// The word that closes a tab.
    /// </summary>
    public const string Close = "close";

    /// <summary>
    /// The line of words the command does not take.
    /// </summary>
    public const string Refused = "tab takes t<n>, new <target> or close t<n>";

    /// <summary>
    /// Tells whether the words fit the command: a tab, <c>new</c> and a target, or
    /// <c>close</c> and a tab.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>True when they fit.</returns>
    public static bool Fit(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count switch
        {
            1 => Number(args[0]) is not null,
            2 when string.Equals(args[0], New, StringComparison.Ordinal) => args[1].Length > 0,
            2 when string.Equals(args[0], Close, StringComparison.Ordinal) => Number(args[1]) is not null,
            _ => false,
        };
    }

    /// <summary>
    /// The number of a tab as the agent names it: <c>t2</c> or <c>2</c>; null for any other
    /// word.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <returns>The number, at least 1.</returns>
    public static int? Number(string? word)
    {
        if (word is null)
        {
            return null;
        }

        string digits = word.StartsWith('t') ? word[1..] : word;
        bool plain = digits.Length is > 0 and <= 9 && digits.All(character => char.IsAsciiDigit(character));
        return plain && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1
            ? number
            : null;
    }
}
