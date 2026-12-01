using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// What the layer reads from the page of a Modern UI dashboard to tell when it is ready, and
/// which dashboard a page reached without an open shows. The page of a dashboard builds a
/// <c>qp-dashboard-container</c> whose <c>#dashboard-container</c> holds one element
/// <c>DashboardWidget-&lt;GUID&gt;</c> per widget. The rules know no widget type: a widget is
/// ready when it shows no loader and holds no stock grid that still waits for its rows. The
/// scripts only read the page, and the page is untrusted: every answer is checked against its
/// bound before it is used.
/// </summary>
internal static class DashboardPage
{
    /// <summary>
    /// Tells whether the dashboard of the page is built: the container is there, it holds at
    /// least one widget, no loader in it is shown, and no shown stock grid in it waits for its
    /// rows (a content table, no data row and no empty message shown: the state <c>pending</c>
    /// of the grid reads of a screen). A grid or a loader that is not shown never holds the wait.
    /// </summary>
    public const string ReadyScript = """
        () => {
          const vis = e => typeof e.checkVisibility === 'function' ? e.checkVisibility() : e.getClientRects().length > 0;
          if (!document.querySelector('qp-dashboard-container')) {
            return false;
          }
          const box = document.getElementById('dashboard-container');
          if (!box || !box.querySelector('[id^="DashboardWidget-"]')) {
            return false;
          }
          for (const loader of box.querySelectorAll('qp-loader-indicator')) {
            if (vis(loader)) {
              return false;
            }
          }
          const grids = 'qp-grid, [wg-container]';
          for (const g of box.querySelectorAll('qp-grid')) {
            if (!vis(g)) {
              continue;
            }
            const own = e => e.closest(grids) === g;
            const modern = [...g.querySelectorAll('table.grid-content-table')].some(own);
            if (!modern) {
              continue;
            }
            const rows = [...g.querySelectorAll('table.grid-content-table > tbody > tr[data-index]')].some(own);
            const empty = [...g.querySelectorAll('qp-empty-message')].some(m => own(m) && vis(m));
            if (!rows && !empty) {
              return false;
            }
          }
          return true;
        }
        """;

    // The fingerprint of the dashboard: a 32-bit hash of the text of the container, the number
    // of its widgets and the number of its rows (table rows and ARIA rows). Text alone is
    // hashed, so an animation or a chart that draws changes nothing.
    private const string FingerprintScript = """
        () => {
          const box = document.getElementById('dashboard-container');
          if (!box) {
            return '-';
          }
          const text = box.textContent || '';
          let h = 0x811c9dc5;
          for (let i = 0; i < text.length; i++) {
            h ^= text.charCodeAt(i);
            h = Math.imul(h, 0x01000193) >>> 0;
          }
          const widgets = box.querySelectorAll('[id^="DashboardWidget-"]').length;
          const rows = box.querySelectorAll('tr, [role="row"]').length;
          return h.toString(16) + ':' + widgets + ':' + rows;
        }
        """;

    // The URL the document of the page was loaded with: a change of the history in place does
    // not change it. One character beyond the bound is kept, so a longer URL is told apart.
    private const string NavigationScript = """
        () => {
          const entry = performance.getEntriesByType('navigation')[0];
          return entry && typeof entry.name === 'string' ? entry.name.slice(0, MAX_URL) : null;
        }
        """;

    // The longest fingerprint the layer takes: three numbers.
    private const int MaxFingerprint = 64;

    // The number of the reads of the fingerprint that must agree for the dashboard to be
    // quiet, and the pause between them.
    private const int QuietReads = 3;
    private static readonly TimeSpan _quietPause = TimeSpan.FromMilliseconds(150);

    // The longest wait for the requests of a dashboard before the page is asked again: a page
    // that closes meanwhile fails at that ask.
    private static readonly TimeSpan _drainSlice = TimeSpan.FromMilliseconds(250);

    // The longest URL of the navigation entry the layer reads.
    private const int MaxUrl = 4096;

    /// <summary>
    /// Waits until the dashboard of the page is ready, within the bound of the layer: the page
    /// shows it built (<see cref="ReadyScript"/>), none of its requests is on its way, and its
    /// text holds still over three reads 150 ms apart with none of its requests on its way after.
    /// When a rule fails the wait starts over at the first. A page that leaves the page of the
    /// dashboards, or whose dashboard the watch no longer knows, has nothing to wait for; a
    /// closed page fails the command as it does on a screen.
    /// </summary>
    /// <param name="page">The page of the dashboard.</param>
    /// <param name="watch">The watch of the page.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the dashboard is ready, or the page shows none; the not-ready answer
    /// when the bound passed first.</returns>
    public static async Task<Answer?> ReadyAsync(IPage page, DashboardWatch watch, Uri site, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(site);
        long start = TimeProvider.System.GetTimestamp();
        DashboardIdentity? shown = watch.Identity;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A closed page is never ready and never not ready: the command fails as on a screen.
            if (watch.Stopped || page.IsClosed)
            {
                await ClosedAsync(page).ConfigureAwait(false);
            }

            shown = watch.Identity ?? shown;
            if (!OnPage(page, site) || watch.Identity is null)
            {
                // The page may have closed since the check above: its close clears the identity.
                if (watch.Stopped || page.IsClosed)
                {
                    continue;
                }

                return null;
            }

            switch (await RoundAsync(page, watch, start, cancellationToken).ConfigureAwait(false))
            {
                case true:
                    return null;
                case null when watch.Stopped || page.IsClosed:
                    continue;
                case null:
                    return NotReady(shown);
                default:
                    continue;
            }
        }
    }

    /// <summary>
    /// Fails the command of a closed page as the wait for a screen fails it: with the failure of a
    /// call of Playwright on the page.
    /// </summary>
    /// <param name="page">The closed page.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="PlaywrightException">Always: the page is closed.</exception>
    public static async Task ClosedAsync(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _ = await page.TitleAsync().ConfigureAwait(false);
        throw new PlaywrightException("the page closed");
    }

    /// <summary>
    /// The answer of a dashboard that did not get ready within the bound: it is named by its
    /// screen id when one is known (<c>screen not ready: DB000031 after 20s</c>), else by its
    /// GUID (<c>screen not ready: dashboard &lt;GUID&gt; after 20s</c>).
    /// </summary>
    /// <param name="dashboard">The dashboard; null when the page showed none the layer knew.</param>
    /// <returns>The answer, exit code 4.</returns>
    public static Answer NotReady(DashboardIdentity? dashboard)
    {
        string name = dashboard switch
        {
            { Screen: { } screen } when ScreenAddress.IsScreenId(screen) => screen,
            { } known => "dashboard " + known.Guid.ToString("D", CultureInfo.InvariantCulture),
            null => "dashboard",
        };
        return AcuuiLayer.NotReady(name);
    }

    // One round of the rules: true when the dashboard is ready, false when a rule failed and the
    // wait starts over, null when the bound passed.
    private static async Task<bool?> RoundAsync(IPage page, DashboardWatch watch, long start, CancellationToken cancellationToken)
    {
        // The DOM rule.
        if (Left(start) is not { } left)
        {
            return null;
        }

        try
        {
            IJSHandle handle = await page
                .WaitForFunctionAsync(
                    ReadyScript,
                    arg: null,
                    new PageWaitForFunctionOptions { Timeout = (float)left.TotalMilliseconds, PollingInterval = AcuuiLayer.ReadyPollMilliseconds })
                .ConfigureAwait(false);
            await handle.DisposeAsync().ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (PlaywrightException) when (!page.IsClosed)
        {
            // The page went to another document in the wait, or its script failed: asked again
            // while the bound lasts.
            await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            return false;
        }

        // A count that may miss requests begun before the watch listened never makes the
        // dashboard ready: the wait goes on until the watch sees a new document, or the bound.
        if (!watch.IsTrusted())
        {
            if (Left(start) is { } untrusted)
            {
                await Task.Delay(untrusted < _drainSlice ? untrusted : _drainSlice, TimeProvider.System, cancellationToken)
                    .ConfigureAwait(false);
            }

            return false;
        }

        // The requests of the dashboard.
        (int pending, Task drained, TimeSpan? expiry) = watch.Pending();
        if (pending > 0)
        {
            await DrainedAsync(drained, expiry, start, cancellationToken).ConfigureAwait(false);
            return false;
        }

        // The quiet rule.
        return await QuietAsync(page, watch, start, cancellationToken).ConfigureAwait(false);
    }

    // The time left of the bound; null when it passed.
    private static TimeSpan? Left(long start)
    {
        TimeSpan left = AcuuiLayer.ReadyTimeout - TimeProvider.System.GetElapsedTime(start);
        return left.TotalMilliseconds < 1 ? null : left;
    }

    // Tells whether the page is on the page of the dashboards of the site.
    private static bool OnPage(IPage page, Uri site) =>
        Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) && ScreenAddress.IsDashboardPage(url, site);

    // Waits for the requests of a dashboard to drain, for the next grace of a response to run out,
    // for the bound, or for a short slice, whichever comes first; the caller asks again.
    private static async Task DrainedAsync(Task drained, TimeSpan? expiry, long start, CancellationToken cancellationToken)
    {
        if (Left(start) is not { } left)
        {
            return;
        }

        TimeSpan wait = left < _drainSlice ? left : _drainSlice;
        if (expiry is { } next && next < wait)
        {
            wait = next;
        }

        try
        {
            await drained.WaitAsync(wait, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The wait ran out: the caller asks again.
        }
    }

    // Reads the fingerprint of the dashboard the times the quiet rule asks, a pause apart: true
    // when every read agrees and no request of the dashboard is on its way; false when
    // the dashboard is not quiet yet; null when the bound passed.
    private static async Task<bool?> QuietAsync(
        IPage page,
        DashboardWatch watch,
        long start,
        CancellationToken cancellationToken)
    {
        string? first = await FingerprintAsync(page, Left(start) ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
        if (first is null)
        {
            return false;
        }

        for (int read = 1; read < QuietReads; read++)
        {
            if (Left(start) is not { } left || left < _quietPause)
            {
                return null;
            }

            await Task.Delay(_quietPause, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            string? next = await FingerprintAsync(page, Left(start) ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(first, next, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return watch.Pending().Count is 0;
    }

    /// <summary>
    /// The fingerprint of the dashboard of the page as it shows now.
    /// </summary>
    /// <param name="page">The page of the dashboard.</param>
    /// <param name="wait">The time the page may take to answer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The fingerprint; null when the page did not answer in time, or answered beyond the bound.</returns>
    public static async Task<string?> FingerprintAsync(IPage page, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (wait <= TimeSpan.Zero)
        {
            return null;
        }

        string? fingerprint;
        try
        {
            fingerprint = await page
                .EvaluateAsync<string?>(FingerprintScript)
                .WaitAsync(wait, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }

        return fingerprint is { Length: > 0 and <= MaxFingerprint } ? fingerprint : null;
    }

    /// <summary>
    /// The URL the document of the page was loaded with, from its navigation entry: it keeps the
    /// query a page dropped in place afterwards.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="wait">The time the page may take to answer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The URL; null when the page did not answer in time, has no entry, or answered beyond the bound.</returns>
    public static async Task<Uri?> NavigationUrlAsync(IPage page, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        string? url;
        try
        {
            url = await page
                .EvaluateAsync<string?>(
                    NavigationScript.Replace(
                        "MAX_URL",
                        (MaxUrl + 1).ToString(CultureInfo.InvariantCulture),
                        StringComparison.Ordinal))
                .WaitAsync(wait, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }

        return url is { Length: > 0 and <= MaxUrl } && Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ? parsed : null;
    }
}
