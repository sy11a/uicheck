using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

/// <summary>
/// The rules of the screens of the stand: the screen ids, the screen of a URL and the
/// addresses of the layer. Pure: no input or output.
/// </summary>
internal static partial class ScreenAddress
{
    // The time a pattern may take: the text comes from the agent and the page.
    private const int TimeoutMilliseconds = 1000;

    // The file of a screen of the site: <id>.html.
    private const string HtmlSuffix = ".html";

    // The name of the query value that names the screen of the shell.
    private const string ScreenIdKey = "ScreenId";

    // The page of the dashboards under the root, and the query key that names the dashboard.
    private const string DashboardFile = "Scripts/Screens/Dashboard.html";
    private const string DashboardKey = "id";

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
    public static string CommandSelector(string actionName) => CommandElementSelector(actionName) + ":visible";

    /// <summary>
    /// The selector of every toolbar element of an action, shown or hidden: <c>[data-cmd="Save"]</c>.
    /// An item of a closed menu is one of the hidden ones.
    /// </summary>
    /// <param name="actionName">The action name; it must be safe.</param>
    /// <returns>The selector.</returns>
    public static string CommandElementSelector(string actionName)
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
        return "[data-cmd=\"" + value + "\"]";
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

    /// <summary>
    /// The URL of a screen as the shell of the site shows it: <c>Main?ScreenId=&lt;id&gt;</c>
    /// under the root of the application of the site (the root of <see cref="ScreenUrl"/>),
    /// with the other keys of the query after the screen id. The shell shows the screen in a
    /// child frame. The one form the layer opens when the shell of the site is asked for.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="query">The other keys of the query, without their leading <c>&amp;</c>; empty for none.</param>
    /// <returns>The URL of the shell, or null when the query makes no URL.</returns>
    public static Uri? ShellUrl(Uri site, string screen, string query)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(query);

        if (!IsScreenId(screen))
        {
            throw new ArgumentException("not a screen id", nameof(screen));
        }

        string text = Root(site) + "Main?ScreenId=" + screen + (query.Length is 0 ? string.Empty : "&" + query);
        return Uri.TryCreate(text, UriKind.Absolute, out Uri? url) ? url : null;
    }

    /// <summary>
    /// The URL of the site map of the site: <c>frameset/sitemap</c> under the root of the
    /// application of the site (the root of <see cref="WrapperUrl"/>).
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>The URL of the site map.</returns>
    public static Uri SiteMapUrl(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return new Uri(Root(site) + "frameset/sitemap");
    }

    /// <summary>
    /// The path of the page of the dashboards: <c>Scripts/Screens/Dashboard.html</c> under the
    /// root of the application of the site (the root of <see cref="WrapperUrl"/>), without the
    /// authority, for example <c>/AcuDemo/Scripts/Screens/Dashboard.html</c>.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>The path, starting with a slash.</returns>
    public static string DashboardPath(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return RootPath(site) + DashboardFile;
    }

    /// <summary>
    /// The URL of a dashboard: <see cref="DashboardPath"/> on the origin of the site, with the
    /// one query key <c>id</c> that holds the GUID in its lower-case <c>D</c> form. The layer
    /// builds it from a GUID it parsed; no URL of the site map or of the agent is opened as it is.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>The URL of the dashboard.</returns>
    public static Uri DashboardUrl(Uri site, Guid dashboard)
    {
        ArgumentNullException.ThrowIfNull(site);
        return new Uri(
            site.GetLeftPart(UriPartial.Authority) + DashboardPath(site) + "?" + DashboardKey + "="
            + dashboard.ToString("D", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The dashboard of a URL: an absolute URL on the origin of the site whose path is
    /// <see cref="DashboardPath"/> (compared ignoring case) and whose query holds exactly one key
    /// <c>id</c> (the name in any case) with a GUID in the <c>D</c> form. Other keys of the query
    /// change nothing.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>The GUID of the dashboard, or null when the URL is not one of a dashboard of the site.</returns>
    public static Guid? DashboardFromUrl(Uri? url, Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return url is not null && IsDashboardPage(url, site) ? DashboardQuery(url.Query, out _) : null;
    }

    /// <summary>
    /// The dashboard of an open target typed as the URL of the page of the dashboards:
    /// <c>Scripts/Screens/Dashboard.html?id=&lt;GUID&gt;</c>, relative to the root of the
    /// application of the site, path-absolute, or absolute on the origin of the site. The path
    /// is compared ignoring case; the fragment is dropped.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>Null when the text is not the page of the dashboards of the site; otherwise the
    /// GUID (null when the query does not hold exactly one <c>id</c> with a GUID) and whether
    /// the query held other keys.</returns>
    public static (Guid? Dashboard, bool OtherKeys)? DashboardTarget(Uri site, string? text)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (string.IsNullOrEmpty(text)
            || text.StartsWith("//", StringComparison.Ordinal)
            || text.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        Uri? url;
        if (text.Contains("://", StringComparison.Ordinal))
        {
            _ = Uri.TryCreate(text, UriKind.Absolute, out url);
        }
        else
        {
            // A relative target belongs to the root of the application, whatever page the
            // base URL names.
            _ = Uri.TryCreate(new Uri(Root(site)), text, out url);
        }

        if (url is null || !IsDashboardPage(url, site))
        {
            return null;
        }

        Guid? dashboard = DashboardQuery(url.Query, out bool otherKeys);
        return (dashboard, otherKeys);
    }

    /// <summary>
    /// Tells whether an absolute URL is the page of the dashboards of the site: an <c>http</c> or
    /// <c>https</c> URL on the origin of the site, without userinfo, whose path is
    /// <see cref="DashboardPath"/> (compared ignoring case), whatever its query.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>True when the URL is the page of the dashboards.</returns>
    public static bool IsDashboardPage(Uri url, Uri site)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(site);
        return url.IsAbsoluteUri
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            && url.UserInfo.Length is 0
            && SiteOrigin.Same(url, site)
            && string.Equals(url.AbsolutePath, DashboardPath(site), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The GUID of the query of a dashboard: exactly one key <c>id</c> (the name in any case) whose
    /// value is a GUID in the <c>D</c> form; null for no id, a repeated id or another value. It
    /// runs no pattern and throws for no query.
    /// </summary>
    /// <param name="query">The query, with or without its <c>?</c>.</param>
    /// <param name="otherKeys">True when the query held other keys.</param>
    /// <returns>The GUID, or null.</returns>
    public static Guid? DashboardQuery(string query, out bool otherKeys)
    {
        ArgumentNullException.ThrowIfNull(query);
        otherKeys = false;
        string text = query.StartsWith('?') ? query[1..] : query;
        string? value = null;
        int ids = 0;
        foreach (string pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!string.Equals(Key(pair), DashboardKey, StringComparison.OrdinalIgnoreCase))
            {
                otherKeys = true;
                continue;
            }

            ids++;
            int split = pair.IndexOf('=', StringComparison.Ordinal);
            value = split < 0 ? null : pair[(split + 1)..];
        }

        return ids is 1 && Guid.TryParseExact(value, "D", out Guid dashboard) ? dashboard : null;
    }

    // The root of the application of the site, with the authority: the path of the base URL,
    // a directory whether it ends with a slash or not, without the tail of a screen or the
    // shell. It ends with a slash.
    private static string Root(Uri site) => site.GetLeftPart(UriPartial.Authority) + RootPath(site);

    /// <summary>
    /// The path of the root of the application of the site: the root of <see cref="WrapperUrl"/>
    /// without the authority, for example <c>/AcuDemo/</c>. It starts and ends with a slash.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>The path.</returns>
    public static string RootPath(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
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
        return parts.Count is 0 ? "/" : "/" + string.Join('/', parts) + "/";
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
    /// word, each with the read of the message of the field after it when the address asks
    /// for one (<c>View.Field@message</c>, <c>View[row].Field@message</c>). The read rides
    /// a field only: a bare word never takes it.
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
        bool message = fieldGroup.Success && match.Groups["read"].Success;
        if (!rowGroup.Success)
        {
            return new(View: view, Row: null, Field: field, Message: message);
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

        return new(view, row, field, message);
    }

    // The patterns end with \z: a $ would let a trailing line feed through.
    [GeneratedRegex(@"^[A-Z0-9]{6,10}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex ScreenIdPattern { get; }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_-]{0,127}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SafeIdPattern { get; }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.@-]{0,127}\z", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SafeActionNamePattern { get; }

    [GeneratedRegex(
        @"^(?<view>[A-Za-z][A-Za-z0-9_]{0,127})(?:\[(?<row>[0-9]{1,9})\])?(?:\.(?<field>[A-Za-z][A-Za-z0-9_]{0,127})(?<read>@message)?)?\z",
        RegexOptions.CultureInvariant,
        TimeoutMilliseconds)]
    private static partial Regex AddressPattern { get; }
}
