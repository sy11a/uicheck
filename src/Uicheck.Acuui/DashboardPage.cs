using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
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
    /// The containers, the widgets, the loaders and the tables are rows of the candidates table;
    /// a row the table carries for no build reads as a page that shows none of its markers.
    /// </summary>
    private const string ReadyScriptTemplate = """
        () => {
          const vis = e => typeof e.checkVisibility === 'function' ? e.checkVisibility() : e.getClientRects().length > 0;
          MARKERS
          if (DASH ? !document.querySelector(DASH) : true) {
            return false;
          }
          const box = document.getElementById('dashboard-container');
          if (!box || (WIDGET ? !box.querySelector(WIDGET) : true)) {
            return false;
          }
          for (const loader of (LOADER ? box.querySelectorAll(LOADER) : [])) {
            if (vis(loader)) {
              return false;
            }
          }
          for (const g of (GRID ? box.querySelectorAll(GRID) : [])) {
            if (!vis(g)) {
              continue;
            }
            const own = e => e.closest(BOX) === g;
            const modern = CONTENT ? [...g.querySelectorAll(CONTENT)].some(own) : false;
            if (!modern) {
              continue;
            }
            const rows = CONTENT && ROW ? [...g.querySelectorAll(CONTENT + ' > tbody > ' + ROW)].some(own) : false;
            const empty = EMPTY ? [...g.querySelectorAll(EMPTY)].some(m => own(m) && vis(m)) : false;
            if (!rows && !empty) {
              return false;
            }
          }
          return true;
        }
        """;

    // The script of the readiness of a dashboard, out of the candidates of the read.
    private static string ReadyScript(CandidatesTable table)
    {
        return ReadyScriptTemplate
            .Replace("MARKERS", Markers(table), StringComparison.Ordinal);
    }

    // The markers of the reads of a dashboard, as literals of a script: the container of the page
    // of the dashboards, the elements of the widgets, the loader of a grid, the grid and its own
    // tables (a grid of a grid is told apart by the container of a screen), the data rows, the
    // empty message. A marker the table carries for no build is nothing: the query it serves
    // matches nothing, as it matches nothing on a page that shows no such element.
    private static string Markers(CandidatesTable table)
    {
        string? grid = table.Selector(Candidates.Grids, Candidates.GridElement);
        string? screenContainer = table.Selector(Candidates.ScreenReady, Candidates.ScreenContainer);
        return "const DASH = " + CandidatesTable.Literal(table.Selector(Candidates.DashboardReady, Candidates.DashboardContainer))
            + ";\n  const WIDGET = " + CandidatesTable.Literal(WidgetMarker(table))
            + ";\n  const LOADER = " + CandidatesTable.Literal(table.Selector(Candidates.Loading, Candidates.GridLoader))
            + ";\n  const GRID = " + CandidatesTable.Literal(grid)
            + ";\n  const BOX = " + CandidatesTable.Literal(CandidatesTable.AnyOf(grid, screenContainer))
            + ";\n  const CONTENT = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.ContentTable))
            + ";\n  const ROW = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.DataRow))
            + ";\n  const EMPTY = " + CandidatesTable.Literal(table.Selector(Candidates.Empty, Candidates.GridEmptyMessage))
            + ";";
    }

    // The selector of the elements of the widgets of a dashboard, out of the prefix the table
    // carries: an id that starts with it. Null when the table carries no prefix.
    private static string? WidgetMarker(CandidatesTable table)
    {
        string? prefix = table.Prefix(Candidates.Widgets, Candidates.WidgetElement);
        return prefix is null ? null : "[id^=\"" + prefix + "\"]";
    }

    // The fingerprint of the dashboard: a 32-bit hash of the text of the container, the number
    // of its widgets and the number of its rows (table rows and ARIA rows). Text alone is
    // hashed, so an animation or a chart that draws changes nothing. The widgets are the rows
    // of the candidates table; a read without their row counts none.
    private const string FingerprintScriptTemplate = """
        () => {
          MARKERS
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
          const widgets = WIDGET ? box.querySelectorAll(WIDGET).length : 0;
          const rows = box.querySelectorAll('tr, [role="row"]').length;
          return h.toString(16) + ':' + widgets + ':' + rows;
        }
        """;

    // The widgets of the dashboard: every element of the container whose id is
    // DashboardWidget-<GUID>, in the order of the page; one whose id holds no GUID is counted and
    // skipped. For each one: the GUID as found, the title of its caption element
    // (DashboardWidgetCaption-<GUID>, in the widget first, else anywhere in the page), whether it is
    // shown (the widget element and its content element both), the class dashboard-widget--<token> of its content element (.dashboard-widget, else
    // the widget element), whether that element holds a table-like structure, and its visible
    // text without the caption element. The text is the rendered text of each part that is shown;
    // an SVG part gives the text of its text nodes. Every text is cut in the page as well. The
    // elements, the content and the token of a widget are rows of the candidates table; a row the
    // table carries for no build reads as a page that shows none of its markers.
    private const string WidgetsScriptTemplate = """
        (arg) => {
          const vis = e => typeof e.checkVisibility === 'function' ? e.checkVisibility() : e.getClientRects().length > 0;
          MARKERS
          const box = document.getElementById('dashboard-container');
          const out = [];
          let skipped = 0;
          if (!box) {
            return JSON.stringify({ w: out, k: skipped });
          }
          const guid = /^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$/;
          const read = (root, cap) => {
            const parts = [];
            let size = 0;
            const walk = node => {
              if (node === cap || size > arg.text) {
                return;
              }
              if (node.nodeType === Node.TEXT_NODE) {
                parts.push(node.data);
                size += node.data.length;
                return;
              }
              if (node.nodeType !== Node.ELEMENT_NODE) {
                return;
              }
              const contents = getComputedStyle(node).display === 'contents';
              if (!contents && !vis(node)) {
                return;
              }
              if (!contents && node instanceof HTMLElement && !(cap && node.contains(cap)) && !node.querySelector('svg')) {
                const shown = node.innerText || '';
                parts.push(shown);
                size += shown.length;
                return;
              }
              for (const child of node.childNodes) {
                walk(child);
              }
            };
            walk(root);
            return parts.join(' ').replace(/\s+/g, ' ').trim().slice(0, arg.text);
          };
          for (const el of (WSEL ? box.querySelectorAll(WSEL) : [])) {
            const g = el.id.slice(WPREFIX.length);
            if (!guid.test(g)) {
              skipped++;
              continue;
            }
            if (out.length >= arg.max) {
              continue;
            }
            const capId = 'DashboardWidgetCaption-' + g;
            const cap = el.querySelector('[id="' + capId + '"]') || document.getElementById(capId);
            const content = WCONTENT && el.matches(WCONTENT) ? el : ((WCONTENT && el.querySelector(WCONTENT)) || el);
            const token = WTOKEN ? [...content.classList].find(c => c.startsWith(WTOKEN)) : undefined;
            out.push({
              g,
              c: cap ? (cap.getAttribute('title') || '').slice(0, arg.caption + 1) : '',
              s: vis(el) && vis(content),
              k: token ? token.slice(WTOKEN.length, WTOKEN.length + 65) : '',
              t: !!content.querySelector(arg.tables),
              x: read(content, cap && content.contains(cap) ? cap : null),
            });
          }
          return JSON.stringify({ w: out, k: skipped });
        }
        """;

    // The markers of the read of the widgets: the elements of the widgets by the prefix of the
    // table, the content element and the prefix of the type token of a widget. The prefix is
    // there whenever the selector is: both are the one row of the table.
    private static string WidgetMarkers(CandidatesTable table)
    {
        string? prefix = table.Prefix(Candidates.Widgets, Candidates.WidgetElement);
        return "const WPREFIX = " + CandidatesTable.Literal(prefix)
            + ";\n  const WSEL = " + CandidatesTable.Literal(prefix is null ? null : WidgetMarker(table))
            + ";\n  const WCONTENT = " + CandidatesTable.Literal(table.Selector(Candidates.WidgetContent, Candidates.ContentElement))
            + ";\n  const WTOKEN = " + CandidatesTable.Literal(table.Prefix(Candidates.WidgetContent, Candidates.TypeToken))
            + ";";
    }

    /// <summary>
    /// The elements in a widget that make it hold rows: a stock grid, an HTML table, or an
    /// element with the ARIA role of a grid or a table. The stock grid is a row of the candidates
    /// table; the rest is the HTML and the ARIA of every page.
    /// </summary>
    public static string TableSelector =>
        TableSelectorOf(Candidates.Base.Selector(Candidates.Grids, Candidates.GridElement));

    // The tables of a widget out of the stock grid of a row of the table: the grid when it is
    // there, else the HTML and the ARIA tables alone, as a page with no stock grid shows them.
    private static string TableSelectorOf(string? grid) =>
        grid is null ? GridTableTail : grid + ", " + GridTableTail;

    // The parts of the tables of a widget that are no row of the table: the HTML tables and the
    // elements of the ARIA roles of a grid and a table.
    private const string GridTableTail = "table, [role=\"grid\"], [role=\"table\"]";

    /// <summary>
    /// The most widgets the layer reads from a dashboard.
    /// </summary>
    public const int MaxWidgets = 200;

    // The longest caption and text of a widget the layer takes, and the longest answer of the
    // widgets script.
    private const int MaxCaption = 256;
    private const int MaxWidgetText = 2048;
    private const int MaxWidgetsJson = 4 * 1024 * 1024;

    // The largest count of skipped widget elements the layer takes from the page.
    private const int MaxSkipped = 1_000_000;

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

    // The head of the answer of a screen that is not ready, and the tail of one whose document
    // was not checked.
    private const string NotReadyHead = "screen not ready: ";
    private const string NotCheckedTail = " document not checked: open it again";

    /// <summary>
    /// Waits until the dashboard of the page is ready, within the bound of the layer: the page
    /// shows it built (<see cref="ReadyScript"/>), none of its requests is on its way, and its
    /// text holds still over three reads 150 ms apart with none of its requests on its way after.
    /// When a rule fails the wait starts over at the first. A page that leaves the page of the
    /// dashboards has nothing to wait for; a page on it whose dashboard the watch no longer knows
    /// is never ready (<see cref="NotIdentified"/>); a page whose document must be checked before
    /// its count is used, and cannot be, is never ready (<see cref="NotChecked"/>); a closed page
    /// fails the command as it does on a screen.
    /// </summary>
    /// <param name="page">The page of the dashboard.</param>
    /// <param name="watch">The watch of the page.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the dashboard is ready, or the page left the page of the dashboards;
    /// the not-identified answer; the not-checked answer; or the not-ready answer when the bound
    /// passed first.</returns>
    public static async Task<Answer?> ReadyAsync(IPage page, DashboardWatch watch, Uri site, CancellationToken cancellationToken)
    {
        // The reads of the wait take the base table the layer ships: the callers that hold the
        // candidates of a layer hand the table of the read over to the wait.
        (Answer? answer, bool unnamed) = await WaitAsync(
            page, watch, site, Candidates.Base, TimeProvider.System.GetTimestamp(), cancellationToken)
            .ConfigureAwait(false);
        return unnamed ? NotIdentified() : answer;
    }

    /// <summary>
    /// Waits as <see cref="ReadyAsync"/> does, within the bound of the layer from
    /// <paramref name="start"/>, and tells apart a page on the page of the dashboards whose watch
    /// no longer knows the dashboard: the caller may name it again from the page.
    /// </summary>
    /// <param name="page">The page of the dashboard.</param>
    /// <param name="watch">The watch of the page.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="table">The table of the read: the rows the scripts of the wait take.</param>
    /// <param name="start">The timestamp of the system clock the bound runs from.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of <see cref="ReadyAsync"/>, with no answer and Unnamed true when the
    /// watch lost the dashboard while the page stayed on the page of the dashboards.</returns>
    public static async Task<(Answer? Answer, bool Unnamed)> WaitAsync(
        IPage page,
        DashboardWatch watch,
        Uri site,
        CandidatesTable table,
        long start,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(site);
        DashboardIdentity? shown = watch.Identity;
        Missed missed = new();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A closed page is never ready and never not ready: the command fails as on a screen.
            if (watch.Stopped || page.IsClosed)
            {
                await ClosedAsync(page).ConfigureAwait(false);
            }

            shown = watch.Identity ?? shown;
            switch (StandingOf(page, watch, site))
            {
                case Standing.Left:
                    return (null, false);
                case Standing.Unnamed:
                    return (null, true);
                case Standing.Closing:
                    continue;
                case Standing.Named:
                    break;
            }

            Round round = await RoundAsync(table, page, watch, start, missed, cancellationToken).ConfigureAwait(false);
            if (round is Round.Ready)
            {
                return (null, false);
            }

            if (Ended(round, page, watch, shown, missed) is { } answer)
            {
                return (WithStaleNotes(table, answer), false);
            }
        }
    }

    // The answer of a wait that did not end ready, with the note of every row of its reads the
    // table had not for the build of the page: the wait then answers as it answers a page that
    // shows none of the markers of the row.
    private static Answer WithStaleNotes(CandidatesTable table, Answer answer)
    {
        return new Answer(
            answer.Line + table.Notes(
                (Candidates.DashboardReady, Candidates.DashboardContainer),
                (Candidates.Widgets, Candidates.WidgetElement),
                (Candidates.Grids, Candidates.GridElement),
                (Candidates.ScreenReady, Candidates.ScreenContainer),
                (Candidates.Grids, Candidates.ContentTable),
                (Candidates.Grids, Candidates.DataRow),
                (Candidates.Loading, Candidates.GridLoader),
                (Candidates.Empty, Candidates.GridEmptyMessage)),
            answer.Code);
    }

    // The answer a round that did not end ready gives the wait; null when the wait goes on. A
    // closed page goes on to the close. A bound that passed while the check of the document that
    // this wait tried and did not get a URL for is still due answers that the document was not
    // checked; a check the wait never came to (a dashboard that never built) leaves the answer
    // not ready.
    private static Answer? Ended(Round round, IPage page, DashboardWatch watch, DashboardIdentity? shown, Missed missed)
    {
        if (round is Round.Again || watch.Stopped || page.IsClosed)
        {
            return null;
        }

        bool tried = watch.NeedsCheck(out long navigations) && missed.Navigations == navigations;
        return round is Round.Unchecked || tried ? NotChecked(shown) : NotReady(shown);
    }

    // The check of the document a wait tried and did not get a usable URL for: the navigations
    // the watch had seen when it was due; null while the wait missed none.
    private sealed class Missed
    {
        public long? Navigations { get; set; }
    }

    // How a round of the rules, or one of its steps, ends.
    private enum Round
    {
        // The dashboard is ready, or the step passed.
        Ready,

        // A rule failed: the wait starts over at the first.
        Again,

        // The bound passed.
        Bound,

        // A check of the document is due and cannot pass: the document has no navigation entry,
        // or one the layer does not take.
        Unchecked,
    }

    // Where the page stands before a round of the rules.
    private enum Standing
    {
        // On the page of the dashboards, with a dashboard the watch knows.
        Named,

        // Closed, or closing: its close clears the identity.
        Closing,

        // Off the page of the dashboards: nothing to wait for.
        Left,

        // On the page of the dashboards with no dashboard the watch knows.
        Unnamed,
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
    /// The answer of a command that waits on the page of the dashboards when the layer cannot tell
    /// which dashboard the page shows (<see cref="DashboardWatches.NotIdentified"/>, exit 3).
    /// </summary>
    /// <returns>The answer.</returns>
    public static Answer NotIdentified() => new(DashboardWatches.NotIdentified, ExitCode.Unavailable);

    /// <summary>
    /// The answer of a dashboard that did not get ready within the bound: it is named by its
    /// screen id when one is known (<c>screen not ready: DB000031 after 20s</c>), else by its
    /// GUID (<c>screen not ready: dashboard &lt;GUID&gt; after 20s</c>).
    /// </summary>
    /// <param name="dashboard">The dashboard; null when the page showed none the layer knew.</param>
    /// <returns>The answer, exit code 4.</returns>
    public static Answer NotReady(DashboardIdentity? dashboard) => AcuuiLayer.NotReady(NameOf(dashboard));

    /// <summary>
    /// The answer of a dashboard whose document the layer must check before it trusts its count,
    /// when that check cannot pass: after a change of the address in place, the document has no
    /// navigation entry, or one the layer does not take (longer than 4,096 characters, or no
    /// absolute URL), or the bound passed while a check the wait tried and did not get a URL for
    /// was still due. The dashboard is named as in
    /// <see cref="NotReady"/> (<c>screen not ready: DB000031 document not checked: open it again</c>);
    /// an open loads a new document, which the layer sees begin.
    /// </summary>
    /// <param name="dashboard">The dashboard; null when the page showed none the layer knew.</param>
    /// <returns>The answer, exit code 4.</returns>
    public static Answer NotChecked(DashboardIdentity? dashboard) =>
        new(NotReadyHead + NameOf(dashboard) + NotCheckedTail, ExitCode.Timeout);

    // The name of a dashboard in an answer: its screen id when one is known, else its GUID.
    private static string NameOf(DashboardIdentity? dashboard)
    {
        return dashboard switch
        {
            { Screen: { } screen } when ScreenAddress.IsScreenId(screen) => screen,
            { } known => "dashboard " + known.Guid.ToString("D", CultureInfo.InvariantCulture),
            null => "dashboard",
        };
    }

    // Where the page stands. A page that closed since the caller looked clears its identity.
    private static Standing StandingOf(IPage page, DashboardWatch watch, Uri site)
    {
        bool onPage = OnPage(page, site);
        if (onPage && watch.Identity is not null)
        {
            return Standing.Named;
        }

        if (watch.Stopped || page.IsClosed)
        {
            return Standing.Closing;
        }

        return onPage ? Standing.Unnamed : Standing.Left;
    }

    // Tells whether the count of the watch may be used: ready when it may; again when the wait
    // starts over; unchecked when a check of the document is due that cannot pass; bound when the
    // bound passed. A change in place that landed on the page of the dashboards may be a document
    // the browser restored with no request: the URL the document was loaded with must name the
    // document the watch saw begin first, and a check that did not settle is asked again while
    // the bound lasts. A count that may miss requests begun before
    // the watch listened never makes the dashboard ready: the wait goes on until the watch sees a
    // new document, or the bound.
    private static async Task<Round> CountUsableAsync(
        IPage page,
        DashboardWatch watch,
        long start,
        Missed missed,
        CancellationToken cancellationToken)
    {
        if (await DocumentCheckedAsync(page, watch, start, missed, cancellationToken).ConfigureAwait(false) is not Round.Ready and var document)
        {
            return document;
        }

        if (watch.IsTrusted())
        {
            return Round.Ready;
        }

        if (Left(start) is not { } untrusted)
        {
            return Round.Again;
        }

        await Task.Delay(untrusted < _drainSlice ? untrusted : _drainSlice, TimeProvider.System, cancellationToken)
            .ConfigureAwait(false);
        return Round.Again;
    }

    // Checks the document the page shows when a check is due (see CountUsableAsync): ready when
    // none is due or it passed; again when the entry was not read, or the check found another
    // document, or the watch saw a navigation meanwhile; unchecked when the document has no entry
    // the layer takes, so the check can never pass; bound when the bound passed. A read that gave
    // no URL the check takes, read or not, is noted in missed.
    private static async Task<Round> DocumentCheckedAsync(
        IPage page,
        DashboardWatch watch,
        long start,
        Missed missed,
        CancellationToken cancellationToken)
    {
        if (!watch.NeedsCheck(out long seen))
        {
            return Round.Ready;
        }

        if (Left(start) is not { } left)
        {
            return Round.Bound;
        }

        (Uri? loaded, bool read) = await EntryAsync(page, left, cancellationToken).ConfigureAwait(false);
        if (watch.Check(loaded, seen))
        {
            return Round.Ready;
        }

        if (loaded is null)
        {
            missed.Navigations = seen;
        }

        // The browser answered, and its answer is no URL the check takes: the same document gives
        // the same answer on every read. A navigation since the read makes the answer stale.
        if (loaded is null && read && watch.NeedsCheck(out long now) && now == seen)
        {
            return Round.Unchecked;
        }

        await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        return Round.Again;
    }

    // One round of the rules: ready when the dashboard is ready, again when a rule failed and the
    // wait starts over, bound when the bound passed, unchecked when a check of the document is due
    // that cannot pass (see DocumentCheckedAsync). The round ends ready only when the watch
    // changed nothing since it began (no navigation of the main frame, recovery, check or
    // forgetting) and still holds a checked, trusted dashboard with no request on its way: a
    // change in the middle of the round (a document restored in place under the quiet reads)
    // starts it over.
    private static async Task<Round> RoundAsync(
        CandidatesTable table,
        IPage page,
        DashboardWatch watch,
        long start,
        Missed missed,
        CancellationToken cancellationToken)
    {
        long generation = watch.Generation;

        // The DOM rule.
        if (Left(start) is not { } left)
        {
            return Round.Bound;
        }

        try
        {
            // The wait of the driver ends at the bound; a page whose main thread is stuck keeps
            // it from saying so, and the bound ends the wait then.
            IJSHandle handle = await PageCall
                .BoundOwnedAsync(
                    page.WaitForFunctionAsync(
                        ReadyScript(table),
                        arg: null,
                        new PageWaitForFunctionOptions { Timeout = (float)left.TotalMilliseconds, PollingInterval = AcuuiLayer.ReadyPollMilliseconds }),
                    left,
                    cancellationToken)
                .ConfigureAwait(false);
            await handle.DisposeAsync().ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return Round.Bound;
        }
        catch (PlaywrightException) when (!page.IsClosed)
        {
            // The page went to another document in the wait, or its script failed: asked again
            // while the bound lasts.
            await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            return Round.Again;
        }

        // The count.
        if (await CountUsableAsync(page, watch, start, missed, cancellationToken).ConfigureAwait(false) is not Round.Ready and var usable)
        {
            return usable;
        }

        // The requests of the dashboard.
        (int pending, Task drained, TimeSpan? expiry) = watch.Pending();
        if (pending > 0)
        {
            await DrainedAsync(drained, expiry, start, cancellationToken).ConfigureAwait(false);
            return Round.Again;
        }

        // The quiet rule, then the state of the watch as one snapshot.
        return await QuietAsync(table, page, watch, start, cancellationToken).ConfigureAwait(false) switch
        {
            true => watch.Settled(generation) ? Round.Ready : Round.Again,
            false => Round.Again,
            null => Round.Bound,
        };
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
    // the dashboard is not quiet yet; null when the bound passed. The round asks the watch once
    // more after it (DashboardWatch.Settled).
    private static async Task<bool?> QuietAsync(
        CandidatesTable table,
        IPage page,
        DashboardWatch watch,
        long start,
        CancellationToken cancellationToken)
    {
        string? first = await FingerprintAsync(page, table, Left(start) ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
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
            string? next = await FingerprintAsync(page, table, Left(start) ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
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
    /// <param name="table">The table of the read: the row the script takes for the widgets.</param>
    /// <param name="wait">The time the page may take to answer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The fingerprint; null when the page did not answer in time, or answered beyond the bound.</returns>
    public static async Task<string?> FingerprintAsync(
        IPage page,
        CandidatesTable table,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(table);
        if (wait <= TimeSpan.Zero)
        {
            return null;
        }

        string? fingerprint;
        try
        {
            fingerprint = await PageCall
                .BoundAsync(
                    page.EvaluateAsync<string?>(
                        FingerprintScriptTemplate.Replace(
                            "MARKERS",
                            "const WIDGET = " + CandidatesTable.Literal(WidgetMarker(table)) + ";",
                            StringComparison.Ordinal)),
                    wait,
                    cancellationToken)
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
    /// query a page dropped in place afterwards. It is read in a world of its own
    /// (<see cref="NavigationEntry"/>), where no script of the page redefines what the read calls.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="wait">The time the page may take to answer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The URL; null when the page did not answer in time, has no entry, or answered beyond the bound.</returns>
    public static async Task<Uri?> NavigationUrlAsync(IPage page, TimeSpan wait, CancellationToken cancellationToken)
    {
        (Uri? url, _) = await EntryAsync(page, wait, cancellationToken).ConfigureAwait(false);
        return url;
    }

    // The URL of the navigation entry as NavigationUrlAsync reads it, and whether the browser
    // answered: an answer that is no URL the layer takes (no entry, one beyond the bound, or no
    // absolute URL) is read; a read that failed or ran out of time is not. One character beyond
    // the bound is read, so a longer URL is told apart.
    private static async Task<(Uri? Url, bool Read)> EntryAsync(IPage page, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (wait <= TimeSpan.Zero)
        {
            return (null, false);
        }

        string? url;
        try
        {
            url = await NavigationEntry.ReadAsync(page, MaxUrl + 1, wait, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return (null, false);
        }

        Uri? parsed = url is { Length: > 0 and <= MaxUrl } && Uri.TryCreate(url, UriKind.Absolute, out Uri? absolute) ? absolute : null;
        return (parsed, true);
    }

    /// <summary>
    /// The widgets of the dashboard of the page as it shows them now, in one read.
    /// </summary>
    /// <param name="page">The page of the dashboard.</param>
    /// <param name="table">The table of the read: the rows the script takes for the widgets.</param>
    /// <param name="wait">The time the page may take to answer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The widgets; null when the page did not answer in time, or answered beyond the bound.</returns>
    public static async Task<DashboardWidgetList?> WidgetsAsync(
        IPage page,
        CandidatesTable table,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(table);
        if (wait <= TimeSpan.Zero)
        {
            return null;
        }

        string? json;
        try
        {
            // The tables a widget may hold are the stock grid of the candidates and the HTML and
            // ARIA tables of every page.
            string tables = TableSelectorOf(table.Selector(Candidates.Grids, Candidates.GridElement));
            json = await PageCall
                .BoundAsync(
                    page.EvaluateAsync<string?>(
                        WidgetsScriptTemplate.Replace("MARKERS", WidgetMarkers(table), StringComparison.Ordinal),
                        new { max = MaxWidgets, caption = MaxCaption, text = MaxWidgetText, tables }),
                    wait,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }

        return json is { Length: > 0 and <= MaxWidgetsJson } ? ReadWidgets(json) : null;
    }

    /// <summary>
    /// The widgets of an answer of the widgets script. The page is untrusted: every bound is
    /// checked again, an item that breaks a rule is skipped and counted, and a token that breaks
    /// the rule of the tokens is <c>-</c>.
    /// </summary>
    /// <param name="json">The answer of the script.</param>
    /// <returns>The widgets; null when the answer is not the shape of the script.</returns>
    public static DashboardWidgetList? ReadWidgets(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root
                || !root.TryGetProperty("w", out JsonElement items)
                || items.ValueKind is not JsonValueKind.Array)
            {
                return null;
            }

            int skipped = root.TryGetProperty("k", out JsonElement count) && count.ValueKind is JsonValueKind.Number && count.TryGetInt32(out int value) && value > 0
                ? Math.Min(value, MaxSkipped)
                : 0;
            List<DashboardWidget> widgets = [];
            foreach (JsonElement item in items.EnumerateArray().Take(MaxWidgets))
            {
                if (ReadWidget(item) is { } widget)
                {
                    widgets.Add(widget);
                }
                else
                {
                    skipped++;
                }
            }

            return new(widgets, skipped);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // One widget of the answer; null when the item breaks a rule.
    private static DashboardWidget? ReadWidget(JsonElement item)
    {
        if (item.ValueKind is not JsonValueKind.Object
            || StringOf(item, "g") is not { } id
            || !WidgetAddress.IsGuidText(id))
        {
            return null;
        }

        string caption = WidgetAddress.Visible(Cut(StringOf(item, "c") ?? string.Empty, MaxCaption));
        string text = WidgetAddress.Visible(Cut(StringOf(item, "x") ?? string.Empty, MaxWidgetText));
        bool shown = item.TryGetProperty("s", out JsonElement flag) && flag.ValueKind is JsonValueKind.True;
        bool rows = item.TryGetProperty("t", out JsonElement table) && table.ValueKind is JsonValueKind.True;
        string token = StringOf(item, "k") is { } found && IsToken(found) ? found : "-";
        WidgetContent content = WidgetContent.Empty;
        if (rows)
        {
            content = WidgetContent.Rows;
        }
        else if (caption.Length > 0 || text.Length > 0)
        {
            content = WidgetContent.Text;
        }

        return new(id, Guid.ParseExact(id, "D"), caption.Length > 0 ? caption : null, shown, token, content, text);
    }

    // Tells whether a type token passes its rule: a lowercase ASCII letter, then at most 63
    // lowercase ASCII letters, digits and dashes.
    private static bool IsToken(string token)
    {
        if (token.Length is 0 or > 64 || !char.IsAsciiLetterLower(token[0]))
        {
            return false;
        }

        foreach (char character in token)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character is not '-')
            {
                return false;
            }
        }

        return true;
    }

    // The text of a string property; null otherwise.
    private static string? StringOf(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // A text cut to a bound; the cut never splits a pair of surrogates.
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        return char.IsHighSurrogate(text[max - 1]) ? text[..(max - 1)] : text[..max];
    }
}
