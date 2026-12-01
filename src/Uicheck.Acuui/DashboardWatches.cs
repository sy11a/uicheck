using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The watches of the pages of a layer, one per page: made when an open resolves a dashboard
/// for the page, before the core navigates, or when a page reached without an open is
/// identified from its navigation entry. The table holds its pages weakly and is safe for
/// concurrent use.
/// </summary>
internal sealed class DashboardWatches
{
    /// <summary>
    /// The answer of an address that needs the dashboard of the page when the layer cannot tell
    /// which dashboard the page shows.
    /// </summary>
    public const string NotIdentified = "dashboard not identified: open it again";

    private readonly ConditionalWeakTable<IPage, DashboardWatch> _watches = [];
    private readonly Func<Guid, DashboardIdentity?> _listed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardWatches"/> class.
    /// </summary>
    /// <param name="targets">The open targets of the layer: the site map they read last names
    /// the dashboard of a GUID, without reading anything.</param>
    public DashboardWatches(OpenTargets targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        _listed = dashboard => targets.Listed(dashboard);
    }

    /// <summary>
    /// Follows a page of the session from its start, before it navigates: every navigation and
    /// request of the page is seen from then on. A layer without a site yet follows nothing.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="site">The base URL of the site; null when the layer has none yet.</param>
    public void Listen(IPage page, Uri? site)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (site is null)
        {
            return;
        }

        Watch(page, site).Start();
    }

    /// <summary>
    /// Follows a page an open is about to navigate, when the open goes to a dashboard: from
    /// then on the watch of the page sees the navigation land.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="url">The URL the open goes to.</param>
    /// <param name="text">The target as the agent typed it: a screen id names the dashboard when
    /// the site map does not.</param>
    public void Follow(IPage page, Uri site, Uri url, string text)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(url);
        if (ScreenAddress.DashboardFromUrl(url, site) is not { } dashboard)
        {
            return;
        }

        string? typed = (ScreenAddress.ScreenTarget(text) ?? AcuuiLayer.Shell(site, text))?.Screen;
        DashboardWatch watch = Watch(page, site);
        watch.Expect(_listed(dashboard) ?? new DashboardIdentity(dashboard, typed, Title: null));
        watch.Start();
    }

    /// <summary>
    /// Waits until the dashboard the page shows is ready (<see cref="DashboardPage.ReadyAsync"/>).
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the dashboard is ready, or the page shows none the layer knows; the
    /// not-ready answer otherwise.</returns>
    public async Task<Answer?> ReadyAsync(IPage page, Uri site, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);

        // A closed page on the page of the dashboards fails the command as a closed screen does.
        if (page.IsClosed && OnPage(page, site))
        {
            await DashboardPage.ClosedAsync(page).ConfigureAwait(false);
        }

        if (await FindAsync(page, site, cancellationToken).ConfigureAwait(false) is { } watch)
        {
            return await DashboardPage.ReadyAsync(page, watch, site, cancellationToken).ConfigureAwait(false);
        }

        // A dashboard the layer cannot tell is ready as it is: what it shows is not known. A page
        // that closed while it was looked at is no such dashboard.
        if (!page.IsClosed || !OnPage(page, site))
        {
            return null;
        }

        await DashboardPage.ClosedAsync(page).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// The watch of the page when it shows a dashboard the layer knows: the dashboard of its
    /// open, or, for a page on the page of the dashboards reached without an open (a link, a
    /// reopen after a restart of the browser), the dashboard its document was loaded with, read
    /// from its navigation entry.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The watch, whose identity is set; null when the page is not on the page of the
    /// dashboards, or the layer cannot tell which dashboard it shows.</returns>
    public async Task<DashboardWatch?> FindAsync(IPage page, Uri site, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);

        // The navigations the watch saw are read before the URL: a navigation the handler takes
        // after that makes the URL read here older than the identity.
        DashboardWatch? kept = _watches.TryGetValue(page, out DashboardWatch? found) ? found : null;
        long navigations = kept?.Navigations ?? 0;
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) || !ScreenAddress.IsDashboardPage(url, site))
        {
            return null;
        }

        // A watch of a closed page goes to the wait, which fails the command.
        if (kept is { Stopped: true })
        {
            return kept;
        }

        if (kept?.Identity is { } identity)
        {
            // A URL that names another dashboard than the watch keeps is taken as a navigation.
            if (ScreenAddress.DashboardFromUrl(url, site) is { } named && named != identity.Guid)
            {
                kept.Navigated(url.AbsoluteUri, navigations);
            }

            return kept.Identity is null ? null : kept;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Guid? loaded = ScreenAddress.DashboardFromUrl(url, site)
            ?? ScreenAddress.DashboardFromUrl(await DashboardPage.NavigationUrlAsync(page, AcuuiLayer.ReadyTimeout, cancellationToken).ConfigureAwait(false), site);
        cancellationToken.ThrowIfCancellationRequested();
        return loaded is { } dashboard && StillOn(page, site, dashboard) ? Recover(page, site, dashboard) : null;
    }

    /// <summary>
    /// Tells whether a text is a widget address the grammar takes.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True when the text is a widget address and is not refused.</returns>
    public static bool IsWidgetAddress(string? text) => DashboardAddress.Parse(text) is { Address: not null };

    /// <summary>
    /// Resolves a widget address (<see cref="WidgetReads.ResolveAsync"/>) against the dashboard
    /// the page shows.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="site">The base URL of the site; null when the layer has none yet.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the text is not a widget address; otherwise its resolution.</returns>
    public async Task<AddressResolution?> WidgetAsync(IPage page, string command, string text, Uri? site, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AddressResolution? resolution = await WidgetReads
            .ResolveAsync(page, command, text, site, this, cancellationToken)
            .ConfigureAwait(false);
        return resolution;
    }

    // Tells whether the page is still on the page of the dashboards, with no other dashboard in
    // its URL: the entry read names its document only then.
    private static bool StillOn(IPage page, Uri site, Guid dashboard)
    {
        if (page.IsClosed
            || !Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? now)
            || !ScreenAddress.IsDashboardPage(now, site))
        {
            return false;
        }

        return ScreenAddress.DashboardFromUrl(now, site) is not { } other || other == dashboard;
    }

    // The watch of a page identified from the page itself. The page may navigate before the
    // watch listens: it is asked again once the watch listens and holds the identity, and an
    // identity it no longer bears out is cleared.
    private DashboardWatch? Recover(IPage page, Uri site, Guid dashboard)
    {
        DashboardWatch watch = Watch(page, site);
        watch.Start();
        DashboardIdentity identity = _listed(dashboard) ?? new DashboardIdentity(dashboard, Screen: null, Title: null);
        if (watch.Recover(identity) is null)
        {
            return null;
        }

        if (!StillOn(page, site, dashboard))
        {
            watch.Forget(identity);
        }

        return watch.Identity is null ? null : watch;
    }

    // Tells whether the page is on the page of the dashboards of the site.
    private static bool OnPage(IPage page, Uri site) =>
        Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) && ScreenAddress.IsDashboardPage(url, site);

    // The watch of a page, made when the page has none. Two callers may make one each at once;
    // only the one the table keeps is started.
    private DashboardWatch Watch(IPage page, Uri site) =>
        _watches.GetValue(page, key => new DashboardWatch(key, site, _listed));
}
