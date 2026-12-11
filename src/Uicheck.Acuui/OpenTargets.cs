using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

/// <summary>
/// The open targets of the layer, resolved with the context of the page: a screen id (typed
/// bare or in a URL of the shell) opens the screen itself when the site serves it, else the
/// dashboard the site map lists for it; a URL of the page of the dashboards opens that
/// dashboard. Every request goes through the context of the page (the login cookies apply)
/// to a URL the layer builds on the origin of the site, and follows no redirect. Nothing of the
/// site map but a parsed GUID reaches a URL the layer opens; a refused target opens nothing.
/// </summary>
internal sealed class OpenTargets
{
    /// <summary>
    /// The note of an open of a dashboard whose target held a query: the page of a dashboard
    /// takes its id alone.
    /// </summary>
    internal const string QueryDroppedNote = "query dropped: a dashboard takes only its id";

    /// <summary>
    /// The answer of a URL of the page of the dashboards that does not name one dashboard.
    /// </summary>
    internal const string DashboardUrlNeedsId = "a dashboard URL needs one id=<GUID>";

    /// <summary>
    /// The answer of an id whose dashboard cannot be told because the site map is not readable.
    /// </summary>
    internal const string SiteMapNotReadable = "site map not readable";

    // The site map and the probed screens of the layer, for the life of the host.
    private readonly SiteMapCache _siteMap;

    /// <summary>
    /// Initializes a new instance of the <see cref="OpenTargets"/> class.
    /// </summary>
    /// <param name="time">The clock of the age of the site map.</param>
    public OpenTargets(TimeProvider time) => _siteMap = new SiteMapCache(time);

    /// <summary>
    /// The open of a target of the layer.
    /// </summary>
    /// <param name="page">The page of the session: its context fetches.</param>
    /// <param name="site">The base URL of the site of the layer.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <param name="shell">True when the shell of the site is asked for: a target typed as a
    /// URL of the shell opens the shell itself, and the commands read the screen in its frame.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The open or the refusal of the target, or null when the text is not a target of the layer.</returns>
    public async Task<LayerOpen?> OpenAsync(IPage page, Uri site, string text, bool shell, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);

        if ((ScreenAddress.ScreenTarget(text) ?? AcuuiLayer.Shell(site, text)) is (string screen, string query))
        {
            ScreenTarget target = new(site, screen, query, Shell: ScreenAddress.ScreenTarget(text) is null);
            return await ScreenOpenAsync(page.Context, target, shell, cancellationToken).ConfigureAwait(false);
        }

        if (ScreenAddress.DashboardTarget(site, text) is not (var dashboard, bool otherKeys))
        {
            return null;
        }

        if (dashboard is not { } guid)
        {
            // The page of the dashboards without one dashboard: nothing to open.
            return LayerOpen.Refuse(new Answer(DashboardUrlNeedsId, ExitCode.Usage));
        }

        // The title comes from the site map when it lists the GUID; a map that is not readable
        // leaves the dashboard unnamed, and the URL typed still opens.
        cancellationToken.ThrowIfCancellationRequested();
        SiteMap? map = await _siteMap
            .GetAsync(Loader(page.Context, site), cancellationToken)
            .ConfigureAwait(false);
        (string Screen, string? Title)? listed = map?.Dashboard(guid);
        return LayerOpen.To(
            ScreenAddress.DashboardUrl(site, guid),
            otherKeys ? QueryDroppedNote : null,
            DashboardTag(listed is not null, listed?.Title, guid));
    }

    /// <summary>
    /// The dashboard the site map read last lists under a GUID; it reads nothing.
    /// </summary>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>Its identity, or null when no map was read or it lists the GUID under no one screen id.</returns>
    public DashboardIdentity? Listed(Guid dashboard)
    {
        return _siteMap.Loaded?.Dashboard(dashboard) is (string screen, var title)
            ? new DashboardIdentity(dashboard, screen, title)
            : null;
    }

    /// <summary>
    /// The tag of the open answer of a dashboard: <c>dashboard=p"&lt;title&gt;" guid=&lt;GUID&gt;</c>,
    /// or <c>dashboard=unknown guid=&lt;GUID&gt;</c> for a GUID the site map does not list. The
    /// title is page text: quoted, and every <c>=</c> in it written as its escape, so the title
    /// can never pass for a field of the core or a second key of the tag.
    /// </summary>
    /// <param name="listed">True when the site map lists the dashboard.</param>
    /// <param name="title">The title the site map gives it; null when it gives none.</param>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>The tag.</returns>
    internal static string DashboardTag(bool listed, string? title, Guid dashboard)
    {
        string name = listed ? EscapeFields(PageText.Quote(title ?? string.Empty)) : "unknown";
        return "dashboard=" + name + " guid=" + dashboard.ToString("D", CultureInfo.InvariantCulture);
    }

    // The open of a screen id: the dashboard the site map knows, else the screen itself. The
    // screen is asked first, with a GET that leaves the page where it is; the site map is read
    // only when the site does not serve the screen. A screen a probe found served opens as a
    // screen, whatever the map read since lists for its id. With the shell asked for, a target
    // typed as a URL of the shell opens the shell itself.
    private async Task<LayerOpen?> ScreenOpenAsync(IBrowserContext context, ScreenTarget target, bool shell, CancellationToken cancellationToken)
    {
        string origin = SiteOrigin.Of(target.Site);
        if (_siteMap.IsScreen(origin, target.Screen))
        {
            return ScreenOpen(target, shell);
        }

        // A dashboard of the map read before opens without a probe.
        if (_siteMap.Loaded?.Find(target.Screen) is { Kind: SiteMapKind.Dashboard } known)
        {
            return DashboardOpen(target, known);
        }

        if (ScreenAddress.ScreenUrl(target.Site, target.Screen, string.Empty) is not { } probe)
        {
            return ScreenOpen(target, shell);
        }

        cancellationToken.ThrowIfCancellationRequested();
        int? status = await ProbeAsync(context, probe, target.Site).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (status is >= 200 and <= 299)
        {
            _siteMap.KeepScreen(origin, target.Screen);
            return ScreenOpen(target, shell);
        }

        // A redirect, a lost login, an error of the server or no answer: the screen opens as it
        // always did, and the open tells what the site answered. Only a 404 asks the site map.
        return status is 404
            ? await MapOpenAsync(context, target, shell, cancellationToken).ConfigureAwait(false)
            : ScreenOpen(target, shell);
    }

    // The open of a screen id the site does not serve as a screen: what the site map lists for
    // it, read again once when it lists nothing.
    private async Task<LayerOpen?> MapOpenAsync(IBrowserContext context, ScreenTarget target, bool shell, CancellationToken cancellationToken)
    {
        Func<Task<SiteMap?>> load = Loader(context, target.Site);

        SiteMap? map = await _siteMap.GetAsync(load, cancellationToken).ConfigureAwait(false);
        if (map?.Find(target.Screen).Kind is SiteMapKind.Absent)
        {
            map = await _siteMap.RefreshAsync(map, load, cancellationToken).ConfigureAwait(false);
        }

        if (map is null)
        {
            return LayerOpen.Refuse(new Answer(SiteMapNotReadable, ExitCode.Unavailable));
        }

        SiteMapLookup lookup = map.Find(target.Screen);
        return lookup.Kind switch
        {
            SiteMapKind.Dashboard => DashboardOpen(target, lookup),
            SiteMapKind.Screen => ScreenOpen(target, shell),
            SiteMapKind.Refused => Refuse("dashboard url refused: " + target.Screen),
            SiteMapKind.Duplicate => Refuse(
                "site map holds " + lookup.Count.ToString(CultureInfo.InvariantCulture) + " dashboards for " + target.Screen),
            _ => Refuse("no screen or dashboard for " + target.Screen),
        };
    }

    // A refusal of the site: the id cannot be opened as the site map stands.
    private static LayerOpen Refuse(string line) => LayerOpen.Refuse(new Answer(line, ExitCode.Unavailable));

    // The open of the screen itself, as the layer has always opened it; with the shell asked
    // for, a target typed as a URL of the shell opens the shell itself, and the commands read
    // the screen in its frame; null when the query makes no URL, and the core resolves the
    // text as before.
    private static LayerOpen? ScreenOpen(ScreenTarget target, bool shell)
    {
        if (shell && target.Shell)
        {
            return ScreenAddress.ShellUrl(target.Site, target.Screen, target.Query) is { } shellUrl
                ? LayerOpen.To(shellUrl, AcuuiLayer.ShellOpenNote, tag: null, frame: AcuuiLayer.MainFrameName)
                : null;
        }

        return ScreenAddress.ScreenUrl(target.Site, target.Screen, target.Query) is { } url
            ? LayerOpen.To(url, target.Shell ? AcuuiLayer.ShellNote : null, tag: null)
            : null;
    }

    // The open of the dashboard the site map lists for a screen id: the URL the layer builds
    // from the GUID, the notes of the shell and of a dropped query, and the tag.
    private static LayerOpen DashboardOpen(ScreenTarget target, SiteMapLookup lookup)
    {
        string? note = (target.Shell, target.Query.Length > 0) switch
        {
            (true, true) => AcuuiLayer.ShellNote + "; " + QueryDroppedNote,
            (true, false) => AcuuiLayer.ShellNote,
            (false, true) => QueryDroppedNote,
            _ => null,
        };
        return LayerOpen.To(
            ScreenAddress.DashboardUrl(target.Site, lookup.Guid),
            note,
            DashboardTag(listed: true, lookup.Title, lookup.Guid));
    }

    // The quoted text with every '=' written as its escape: the quote reads the same, and no
    // key=value of the core or of the tag (status=, build=, dashboard=, guid=) appears in it.
    private static string EscapeFields(string quoted) => quoted.Replace("=", "\\u003d", StringComparison.Ordinal);

    // The status a GET of the screen page answers, through the context of the page (the login
    // cookies apply) and not the page itself, so the page stays where it is and net does not
    // list it. The body is not read. Null when no answer came, or came from another origin.
    private static async Task<int?> ProbeAsync(IBrowserContext context, Uri url, Uri site)
    {
        try
        {
            IAPIResponse response = await context.APIRequest
                .GetAsync(url.AbsoluteUri, SiteFetch.Options(noCache: false))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return Uri.TryCreate(response.Url, UriKind.Absolute, out Uri? at) && SiteOrigin.Same(at, site)
                    ? response.Status
                    : null;
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // The load of the site map of the site through the context of the page.
    private static Func<Task<SiteMap?>> Loader(IBrowserContext context, Uri site) =>
        async () => await SiteMapAsync(context, site).ConfigureAwait(false);

    // The site map of the site through the context of the page: the login cookies apply. No
    // redirect is followed; another origin, an answer that is not a success, a body above the
    // bound and a body the map cannot read are all not readable.
    private static async Task<SiteMap?> SiteMapAsync(IBrowserContext context, Uri site)
    {
        Uri url = ScreenAddress.SiteMapUrl(site);
        try
        {
            IAPIResponse response = await context.APIRequest
                .GetAsync(url.AbsoluteUri, SiteFetch.Options(noCache: true))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                byte[]? body = await SiteFetch.BytesAsync(response, url, SiteMap.MaxBytes).ConfigureAwait(false);
                return body is null ? null : SiteMap.Parse(body, site);
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // A screen id as the agent typed it: the site, the id, the query without its '?', and
    // whether it came in a URL of the shell.
    private sealed record ScreenTarget(Uri Site, string Screen, string Query, bool Shell);
}
