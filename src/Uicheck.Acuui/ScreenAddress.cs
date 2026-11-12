using System.Globalization;
using System.Text.RegularExpressions;

namespace Uicheck.Acuui;

/// <summary>
/// The rules of the screens of the stand: the screen ids, the screen of a URL and the
/// addresses of the layer (decision 0002 B5). Pure: no input or output.
/// </summary>
internal static partial class ScreenAddress
{
    // The time a pattern may take: the text comes from the agent and the page.
    private const int TimeoutMilliseconds = 1000;

    /// <summary>
    /// Tells whether the text is a screen id, for example <c>SO301000</c>.
    /// </summary>
    /// <param name="text">The text to check.</param>
    /// <returns>True when the text is a screen id.</returns>
    public static bool IsScreenId(string? text) => text is not null && ScreenIdPattern.IsMatch(text);

    /// <summary>
    /// Tells whether an id of the wrappers response may reach a selector or an answer.
    /// </summary>
    /// <param name="text">The id to check.</param>
    /// <returns>True when the id is safe.</returns>
    public static bool IsSafeId(string? text) => text is not null && SafeIdPattern.IsMatch(text);

    /// <summary>
    /// The screen of a URL: the id of a path <c>/screen/&lt;id&gt;</c>.
    /// </summary>
    /// <param name="url">The URL of the page.</param>
    /// <returns>The screen id, or null when the URL names no screen.</returns>
    public static string? ScreenFromUrl(Uri? url)
    {
        if (url is not { IsAbsoluteUri: true })
        {
            return null;
        }

        string[] parts = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not 2 || !string.Equals(parts[0], "screen", StringComparison.Ordinal))
        {
            return null;
        }

        return IsScreenId(parts[1]) ? parts[1] : null;
    }

    /// <summary>
    /// Parses an address of the layer: <c>View.Field</c>, <c>View[row].Field</c> or a bare
    /// word.
    /// </summary>
    /// <param name="text">The address as the agent typed it.</param>
    /// <returns>The address, or null when the text is not one of the layer.</returns>
    public static LayerAddress? Parse(string? text)
    {
        if (text is null)
        {
            return null;
        }

        Match match = AddressPattern.Match(text);
        if (!match.Success)
        {
            return null;
        }

        string view = match.Groups["view"].Value;
        Group rowGroup = match.Groups["row"];
        Group fieldGroup = match.Groups["field"];
        string? field = fieldGroup.Success ? fieldGroup.Value : null;
        if (!rowGroup.Success)
        {
            return new(View: view, Row: null, Field: field);
        }

        if (field is null
            || !int.TryParse(
                rowGroup.Value,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int row)
            || row < 1)
        {
            return null;
        }

        return new(view, row, field);
    }

    // The patterns end with \z: a $ would let a trailing line feed through.
    [GeneratedRegex(@"^[A-Z0-9]{6,10}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex ScreenIdPattern { get; }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_-]{0,127}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SafeIdPattern { get; }

    [GeneratedRegex(
        @"^(?<view>[A-Za-z][A-Za-z0-9_]{0,127})(?:\[(?<row>[0-9]{1,9})\])?(?:\.(?<field>[A-Za-z][A-Za-z0-9_]{0,127}))?\z",
        RegexOptions.CultureInvariant,
        TimeoutMilliseconds)]
    private static partial Regex AddressPattern { get; }
}
