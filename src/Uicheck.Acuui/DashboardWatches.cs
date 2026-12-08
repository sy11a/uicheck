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
    private readonly Candidates _candidates;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardWatches"/> class that reads the
    /// base table alone: the tests of the rules of a dashboard take it, so that no file of a
    /// user and no build of a page reaches them.
    /// </summary>
    /// <param name="targets">The open targets of the layer: the site map they read last names
    /// the dashboard of a GUID, without reading anything.</param>
    public DashboardWatches(OpenTargets targets)
        : this(targets, new Candidates(environment: null))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardWatches"/> class.
    /// </summary>
    /// <param name="targets">The open targets of the layer: the site map they read last names
    /// the dashboard of a GUID, without reading anything.</param>
    /// <param name="candidates">The candidates of the layer: the reads of a page of the
    /// dashboards take the table of a read of them.</param>
    public DashboardWatches(OpenTargets targets, Candidates candidates)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(candidates);
        _listed = dashboard => targets.Listed(dashboard);
        _candidates = candidates;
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
    /// <returns>Null when the dashboard is ready, or the page is not on the page of the
    /// dashboards; <see cref="NotIdentified"/> (exit 3) as soon as it is and the layer cannot
    /// tell which dashboard it shows; the not-checked answer (<see cref="DashboardPage.NotChecked"/>)
    /// when its document must be checked and cannot be; the not-ready answer otherwise.</returns>
    /// <remarks>
    /// One bound runs for the whole command: the reads that name the dashboard and the wait share
    /// it. A watch that loses the dashboard during the wait while the page stays on the page of
    /// the dashboards (the browser shows the new URL before the watch takes it) is looked at again
    /// at once: the page is named from its URL, its navigation entry or the identity the watch put
    /// aside, and answers not identified when none names it.
    /// </remarks>
    public async Task<Answer?> ReadyAsync(IPage page, Uri site, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await NamedAsync(page, site, start, cancellationToken).ConfigureAwait(false) is not { } watch)
            {
                return await UnnamedAsync(page, site).ConfigureAwait(false);
            }

            // The table of a round: the overlay of the site read fresh, and the rows for the
            // build of the page. The page of the dashboards tells no build, so the rows pinned
            // to builds wait out, and the answers say so.
            CandidatesTable table = _candidates.Load(page);
            (Answer? answer, bool unnamed) = await DashboardPage
                .WaitAsync(page, watch, site, table, start, cancellationToken)
                .ConfigureAwait(false);
            if (!unnamed)
            {
                return answer;
            }

            if (Left(start) is null)
            {
                return DashboardPage.NotIdentified();
            }
        }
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
        cancellationToken.ThrowIfCancellationRequested();
        DashboardWatch? watch = await FindAsync(page, site, TimeProvider.System.GetTimestamp(), cancellationToken)
            .ConfigureAwait(false);
        return watch;
    }

    /// <summary>
    /// Finds the watch of the page as <see cref="FindAsync(IPage, Uri, CancellationToken)"/>
    /// does, reading the navigation entry only within the bound of the layer from
    /// <paramref name="start"/>.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="start">The timestamp of the system clock the bound runs from.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The watch, whose identity is set; null when the page is not on the page of the
    /// dashboards, or the layer cannot tell which dashboard it shows.</returns>
    public async Task<DashboardWatch?> FindAsync(IPage page, Uri site, long start, CancellationToken cancellationToken)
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
            ?? ScreenAddress.DashboardFromUrl(await EntryAsync(page, start, cancellationToken).ConfigureAwait(false), site);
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
            .ResolveAsync(_candidates, page, command, text, site, this, cancellationToken)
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
    // identity the recovery gave that the page no longer bears out is cleared.
    private DashboardWatch? Recover(IPage page, Uri site, Guid dashboard)
    {
        DashboardWatch watch = Watch(page, site);
        watch.Start();
        DashboardIdentity identity = _listed(dashboard) ?? new DashboardIdentity(dashboard, Screen: null, Title: null);
        if (watch.Recover(identity) is { } given && !StillOn(page, site, dashboard))
        {
            watch.Forget(given);
        }

        return watch.Identity is null ? null : watch;
    }

    // The watch of the page with its dashboard named, within the bound from start. A closed page
    // on the page of the dashboards fails the command as a closed screen does, and a page that
    // moved while it was looked at is looked at once more.
    private async Task<DashboardWatch?> NamedAsync(IPage page, Uri site, long start, CancellationToken cancellationToken)
    {
        if (page.IsClosed && OnPage(page, site))
        {
            await DashboardPage.ClosedAsync(page).ConfigureAwait(false);
        }

        string looked = page.Url;
        DashboardWatch? watch = await FindAsync(page, site, start, cancellationToken).ConfigureAwait(false);
        if (watch is null && !page.IsClosed && OnPage(page, site) && !string.Equals(page.Url, looked, StringComparison.Ordinal))
        {
            watch = await FindAsync(page, site, start, cancellationToken).ConfigureAwait(false);
        }

        return watch;
    }

    // The answer of a page the layer could not name: none off the page of the dashboards; a page
    // that closed while it was looked at fails the command; a dashboard the layer cannot tell is
    // never ready, since what it shows is not known.
    private static async Task<Answer?> UnnamedAsync(IPage page, Uri site)
    {
        if (!OnPage(page, site))
        {
            return null;
        }

        if (page.IsClosed)
        {
            await DashboardPage.ClosedAsync(page).ConfigureAwait(false);
        }

        return DashboardPage.NotIdentified();
    }

    // The URL the document of the page was loaded with, read within the bound from start; null
    // when the bound passed or the page did not answer.
    private static async Task<Uri?> EntryAsync(IPage page, long start, CancellationToken cancellationToken)
    {
        if (Left(start) is not { } left)
        {
            return null;
        }

        Uri? entry = await DashboardPage.NavigationUrlAsync(page, left, cancellationToken).ConfigureAwait(false);
        return entry;
    }

    // The time left of the bound of the layer from start; null when it passed.
    private static TimeSpan? Left(long start)
    {
        TimeSpan left = AcuuiLayer.ReadyTimeout - TimeProvider.System.GetElapsedTime(start);
        return left.TotalMilliseconds < 1 ? null : left;
    }

    // Tells whether the page is on the page of the dashboards of the site.
    private static bool OnPage(IPage page, Uri site) =>
        Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) && ScreenAddress.IsDashboardPage(url, site);

    // The watch of a page, made when the page has none. Two callers may make one each at once;
    // only the one the table keeps is started.
    private DashboardWatch Watch(IPage page, Uri site) =>
        _watches.GetValue(page, key => new DashboardWatch(key, site, _listed));
}
