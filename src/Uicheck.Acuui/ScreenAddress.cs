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

    // The file of a screen of the site: <id>.html.
    private const string HtmlSuffix = ".html";

    // The name of the query value that names the screen of the shell.
    private const string ScreenIdKey = "ScreenId";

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
    /// Tells whether an action name of the wrappers response may reach a selector or an
    /// answer: a letter, then letters, digits, <c>_</c>, <c>-</c>, <c>.</c> and <c>@</c> (a menu
    /// item, <c>CopyPaste@SaveTemplate</c>). None of them needs an escape in a quoted
    /// attribute value.
    /// </summary>
    /// <param name="text">The action name to check.</param>
    /// <returns>True when the action name is safe.</returns>
    public static bool IsSafeActionName(string? text) => text is not null && SafeActionNamePattern.IsMatch(text);

    /// <summary>
    /// The selector of the visible toolbar button of an action: <c>[data-cmd="Save"]:visible</c>.
    /// </summary>
    /// <param name="actionName">The action name; it must be safe.</param>
    /// <returns>The selector.</returns>
    public static string CommandSelector(string actionName)
    {
        ArgumentNullException.ThrowIfNull(actionName);
        if (!IsSafeActionName(actionName))
        {
            throw new ArgumentException("not a safe action name", nameof(actionName));
        }

        // The pattern keeps the quote, the backslash and the line breaks out; the escape
        // stands for the rule of a CSS string all the same.
        string value = actionName.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
        return "[data-cmd=\"" + value + "\"]:visible";
    }

    /// <summary>
    /// The screen of a URL, in the shapes a site serves a screen: a path that ends with
    /// <c>screen/&lt;id&gt;</c> (the old stand of the tests, still read in old records), a path that ends with
    /// <c>Scripts/Screens/&lt;id&gt;.html</c> (the screen itself; a <c>(W(n))</c> segment in
    /// front of it changes nothing), and a query <c>ScreenId=&lt;id&gt;</c> (the shell of the
    /// site, <c>Main?ScreenId=&lt;id&gt;</c>). The id must be a screen id.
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
        if (parts.Length >= 2 && string.Equals(parts[^2], "screen", StringComparison.Ordinal))
        {
            return IsScreenId(parts[^1]) ? parts[^1] : null;
        }

        if (parts.Length >= 3
            && string.Equals(parts[^3], "Scripts", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[^2], "Screens", StringComparison.OrdinalIgnoreCase))
        {
            string file = parts[^1];
            if (!file.EndsWith(HtmlSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string id = file[..^HtmlSuffix.Length];
            return IsScreenId(id) ? id : null;
        }

        return ScreenFromQuery(url.Query);
    }

    /// <summary>
    /// The URL of the wrappers of a screen: <c>ui/wrappers/&lt;id&gt;</c> under the root of the
    /// application of the site. The root is the path of the base URL, a directory whether it
    /// ends with a slash or not (a site in a virtual directory keeps it), without the tail
    /// of a screen when the base is one (<c>screen/&lt;id&gt;</c>, <c>Scripts/Screens/&lt;id&gt;.html</c>)
    /// or the shell (<c>Main</c>).
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="screen">The screen id.</param>
    /// <returns>The URL of the wrappers.</returns>
    public static Uri WrapperUrl(Uri site, string screen)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(screen);

        if (!IsScreenId(screen))
        {
            throw new ArgumentException("not a screen id", nameof(screen));
        }

        return new Uri(Root(site) + "ui/wrappers/" + screen);
    }

    /// <summary>
    /// The URL of a screen itself: <c>Scripts/Screens/&lt;id&gt;.html</c> under the root of the
    /// application of the site (the root of <see cref="WrapperUrl"/>), with the query given.
    /// The one form the layer opens on every site.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="query">The query without its <c>?</c>; empty for none.</param>
    /// <returns>The URL of the screen, or null when the query makes no URL.</returns>
    public static Uri? ScreenUrl(Uri site, string screen, string query)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(query);

        if (!IsScreenId(screen))
        {
            throw new ArgumentException("not a screen id", nameof(screen));
        }

        string text = Root(site) + "Scripts/Screens/" + screen + HtmlSuffix + (query.Length is 0 ? string.Empty : "?" + query);
        return Uri.TryCreate(text, UriKind.Absolute, out Uri? url) ? url : null;
    }

    /// <summary>
    /// The screen of an open target typed as a screen id, with an optional query:
    /// <c>SO301000</c> or <c>SO301000?OrderType=SO&amp;OrderNbr=SO003105</c>.
    /// </summary>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>The screen id and the query without its <c>?</c>, or null when the text is not one.</returns>
    public static (string Screen, string Query)? ScreenTarget(string? text)
    {
        if (text is null)
        {
            return null;
        }

        int mark = text.IndexOf('?', StringComparison.Ordinal);
        string screen = mark < 0 ? text : text[..mark];
        return IsScreenId(screen) ? (screen, mark < 0 ? string.Empty : text[(mark + 1)..]) : null;
    }

    /// <summary>
    /// The screen of a URL of the shell of the site: a path that ends with <c>Main</c> (any
    /// case, a <c>(W(n))</c> segment in front of it or not) and a query <c>ScreenId=&lt;id&gt;</c>
    /// (the name in any case). The shell shows the screen in a child frame; the screen URL
    /// serves it alone.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>The screen id and the other keys of the query (without ScreenId, in their
    /// order, joined by <c>&amp;</c>), or null when the URL is not the shell of a screen.</returns>
    public static (string Screen, string Query)? ShellTarget(Uri? url)
    {
        if (url is not { IsAbsoluteUri: true })
        {
            return null;
        }

        string[] parts = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0
            || !string.Equals(parts[^1], "Main", StringComparison.OrdinalIgnoreCase)
            || ScreenFromQuery(url.Query) is not { } screen)
        {
            return null;
        }

        IEnumerable<string> rest = url.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair => !string.Equals(Key(pair), ScreenIdKey, StringComparison.OrdinalIgnoreCase));
        return (screen, string.Join('&', rest));
    }

    // The root of the application of the site, with the authority: the path of the base URL,
    // a directory whether it ends with a slash or not, without the tail of a screen or the
    // shell. It ends with a slash.
    private static string Root(Uri site)
    {
        List<string> parts = [.. site.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        int tail = parts.Count switch
        {
            >= 2 when string.Equals(parts[^2], "screen", StringComparison.Ordinal) && IsScreenId(parts[^1]) => 2,
            >= 3 when ScreenFromUrl(site) is not null
                && string.Equals(parts[^3], "Scripts", StringComparison.OrdinalIgnoreCase) => 3,
            >= 1 when string.Equals(parts[^1], "Main", StringComparison.OrdinalIgnoreCase) => 1,
            _ => 0,
        };
        parts.RemoveRange(parts.Count - tail, tail);
        string root = parts.Count is 0 ? "/" : "/" + string.Join('/', parts) + "/";
        return site.GetLeftPart(UriPartial.Authority) + root;
    }

    // The name of a pair of a query: the text before its '=', or the whole pair.
    private static string Key(string pair)
    {
        int split = pair.IndexOf('=', StringComparison.Ordinal);
        return split < 0 ? pair : pair[..split];
    }

    // The screen of a query: the value of ScreenId, the name in any case. A query that
    // names two different screens names none.
    private static string? ScreenFromQuery(string query)
    {
        string? screen = null;
        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int split = pair.IndexOf('=', StringComparison.Ordinal);
            if (split < 0 || !string.Equals(pair[..split], ScreenIdKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = pair[(split + 1)..];
            if (!IsScreenId(value) || (screen is not null && !string.Equals(screen, value, StringComparison.Ordinal)))
            {
                return null;
            }

            screen = value;
        }

        return screen;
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

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.@-]{0,127}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SafeActionNamePattern { get; }

    [GeneratedRegex(
        @"^(?<view>[A-Za-z][A-Za-z0-9_]{0,127})(?:\[(?<row>[0-9]{1,9})\])?(?:\.(?<field>[A-Za-z][A-Za-z0-9_]{0,127}))?\z",
        RegexOptions.CultureInvariant,
        TimeoutMilliseconds)]
    private static partial Regex AddressPattern { get; }
}
