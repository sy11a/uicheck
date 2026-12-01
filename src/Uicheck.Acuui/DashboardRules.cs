namespace Uicheck.Acuui;

/// <summary>
/// The rules of the URLs of the dashboards of one site, worked out once from the base URL of the
/// site so that the handlers of the page events can apply them: no rule here reads
/// <see cref="Uri.IdnHost"/> or runs a pattern on a URL of the page, and no rule throws for an
/// absolute URL. The host of a URL is the host of the site when it equals the host of the site
/// as the site is given, or its ASCII (IDN) form, ignoring case; any other spelling of the host
/// names another origin.
/// </summary>
internal sealed class DashboardRules
{
    // The request prefixes under the root of the site.
    private const string ManyPrefix = "ui/dashboards/";
    private const string OnePrefix = "ui/dashboard/";

    private readonly string _scheme;
    private readonly string _host;
    private readonly string _idnHost;
    private readonly int _port;
    private readonly string _root;
    private readonly string _page;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardRules"/> class.
    /// </summary>
    /// <param name="site">The base URL of the site.</param>
    public DashboardRules(Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        _scheme = site.Scheme;
        _host = site.Host;
        _idnHost = site.IdnHost;
        _port = site.Port;
        _root = ScreenAddress.RootPath(site);
        _page = ScreenAddress.DashboardPath(site);
    }

    /// <summary>
    /// Tells whether an absolute URL is the page of the dashboards of the site: <c>http</c> or
    /// <c>https</c> on the origin of the site, without userinfo, on the dashboard path (compared
    /// ignoring case), whatever its query.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>True when the URL is the page of the dashboards.</returns>
    public bool IsPage(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return SameOrigin(url)
            && url.UserInfo.Length is 0
            && string.Equals(url.AbsolutePath, _page, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tells whether a URL is the page of the dashboards without a query: the page dropped its
    /// query in place.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>True when the URL is the bare page of the dashboards.</returns>
    public bool IsBarePage(Uri url) => IsPage(url) && url.Query is "" or "?";

    /// <summary>
    /// The dashboard a URL names: the page of the dashboards with exactly one <c>id</c> (the name in
    /// any case) holding a GUID in the <c>D</c> form.
    /// </summary>
    /// <param name="url">The URL; null for none.</param>
    /// <returns>The GUID, or null.</returns>
    public Guid? Dashboard(Uri? url) => url is not null && IsPage(url) ? ScreenAddress.DashboardQuery(url.Query, out _) : null;

    /// <summary>
    /// The identity after a navigation of the main frame: see <see cref="DashboardWatch.Next"/>.
    /// </summary>
    /// <param name="current">The identity before the navigation; null for none.</param>
    /// <param name="url">The URL of the main frame; null when it is not one.</param>
    /// <param name="known">The identity the open or the site map gives the GUID of the URL.</param>
    /// <returns>The identity after the navigation; null for none.</returns>
    public DashboardIdentity? Next(DashboardIdentity? current, Uri? url, DashboardIdentity? known)
    {
        if (url is null)
        {
            return null;
        }

        if (Dashboard(url) is { } guid)
        {
            if (current is not null && current.Guid == guid)
            {
                return current;
            }

            return known is not null && known.Guid == guid ? known : new DashboardIdentity(guid, Screen: null, Title: null);
        }

        return IsBarePage(url) ? current : null;
    }

    /// <summary>
    /// Tells whether a request belongs to a dashboard: see <see cref="DashboardWatch.IsDashboardRequest"/>.
    /// </summary>
    /// <param name="url">The URL of the request.</param>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>True when the request belongs to the dashboard.</returns>
    public bool IsRequest(Uri url, Guid dashboard)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!SameOrigin(url))
        {
            return false;
        }

        string path = url.AbsolutePath;
        if (!path.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = path[_root.Length..];
        bool many = rest.StartsWith(ManyPrefix, StringComparison.OrdinalIgnoreCase);
        if (!many && !rest.StartsWith(OnePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string tail = rest[(many ? ManyPrefix.Length : OnePrefix.Length)..];
        int slash = tail.IndexOf('/', StringComparison.Ordinal);
        string segment = slash < 0 ? tail : tail[..slash];
        if (!Guid.TryParseExact(segment, "D", out Guid named) || named != dashboard)
        {
            return false;
        }

        // ui/dashboards/<GUID> may end there; ui/dashboard/<GUID> is always followed by more.
        return many || slash >= 0;
    }

    // Tells whether an absolute http or https URL is on the origin of the site: the scheme, the
    // host (as the site has it, or in its ASCII form) and the port.
    private bool SameOrigin(Uri url)
    {
        return url.IsAbsoluteUri
            && (string.Equals(url.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && string.Equals(url.Scheme, _scheme, StringComparison.OrdinalIgnoreCase)
            && url.Host.Length > 0
            && (string.Equals(url.Host, _host, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url.Host, _idnHost, StringComparison.OrdinalIgnoreCase))
            && url.Port == _port;
    }
}
