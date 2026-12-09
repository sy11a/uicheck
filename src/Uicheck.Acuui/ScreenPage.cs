using System.Text.Json;
using Microsoft.Playwright;
using Uicheck.Core.Browser;

namespace Uicheck.Acuui;

/// <summary>
/// What the layer reads from the page of a Modern UI screen about its tabs and grids.
/// A tab is a <c>qp-tab</c> element; its header is the element whose
/// <c>tabid</c> (the tab bar of the screen) or <c>aria-controls</c> names the id of the tab.
/// A grid row of the Modern UI grid is a row of its content table with a
/// <c>data-index</c>; the other rows there (the buffers of the virtual repeat) are not data.
/// The scripts only read the page, and the page is untrusted: every answer is JSON the
/// layer parses with caps, every id is checked before it reaches a selector, and every
/// text is quoted as page text.
/// </summary>
internal static class ScreenPage
{
    // The largest JSON a script of the layer may give back.
    private const int MaxJson = 1024 * 1024;

    // The number of hidden elements a find names at most.
    private const int MaxHidden = 50;

    // The number of tabs a word may match before the layer stops looking.
    private const int MaxTabs = 20;

    // The length of a text of the page the scripts keep.
    private const int MaxText = 200;

    // The helpers of the scripts: what is shown, a text without its runs of white space,
    // the header of a tab, its caption, and the outermost closed tab that holds an element.
    private const string Helpers = """
        const vis = e => typeof e.checkVisibility === 'function' ? e.checkVisibility() : e.getClientRects().length > 0;
        const clean = s => (s || '').replace(/\s+/g, ' ').trim().slice(0, MAX_TEXT);
        const header = id => {
          for (const h of document.querySelectorAll('[tabid], [aria-controls]')) {
            if (h.getAttribute('tabid') === id || h.getAttribute('aria-controls') === id) {
              return h;
            }
          }
          return null;
        };
        const caption = t => {
          const h = header(t.id);
          return clean(h ? h.textContent : (t.getAttribute('caption-original-value') || t.getAttribute('caption')));
        };
        const where = e => {
          let tab = null;
          for (let p = e.parentElement; p; p = p.parentElement) {
            if (p.tagName === 'QP-TAB' && p.id && !vis(p)) {
              tab = p;
            }
          }
          if (!tab) {
            return { t: null, c: null, s: false };
          }
          const h = header(tab.id);
          return { t: tab.id, c: caption(tab), s: !!h && vis(h) };
        };
        """;

    // The hidden elements whose text holds the text of a find, with the closed tab of each.
    private const string HiddenScript = """
        ({ text, max }) => {
          HELPERS
          const want = text.toLowerCase();
          const out = [];
          const seen = new Set();
          for (const e of document.querySelectorAll('label, button, th, legend, h1, h2, h3, h4, h5, h6')) {
            const name = clean(e.textContent);
            if (!name || !name.toLowerCase().includes(want) || vis(e)) {
              continue;
            }
            const w = where(e);
            const key = name + '\u0000' + (w.t || '');
            if (seen.has(key)) {
              continue;
            }
            seen.add(key);
            out.push({ n: name, t: w.t, c: w.c, s: w.s });
            if (out.length >= max) {
              break;
            }
          }
          return JSON.stringify(out);
        }
        """;

    // The ids of the tabs a word names: the id itself, the id with a tab prefix, or the
    // caption, in any case. The elements of the tabs are a row of the candidates table; a read
    // without their row reads as a page with no tab.
    private const string TabsScriptTemplate = """
        ({ word, max }) => {
          HELPERS
          MARKERS
          const w = word.toLowerCase();
          const out = [];
          for (const t of (TAB ? document.querySelectorAll(TAB) : [])) {
            const l = t.id.toLowerCase();
            if (l === w || l === 'tab-' + w || l === 'tab_' + w || l === 'tab' + w || caption(t).toLowerCase() === w) {
              out.push(t.id);
            }
            if (out.length >= max) {
              break;
            }
          }
          return JSON.stringify(out);
        }
        """;

    // The script of the tabs, out of the candidates of the read.
    private static string TabsScript(CandidatesTable table)
    {
        return TabsScriptTemplate
            .Replace("HELPERS", Helpers, StringComparison.Ordinal)
            .Replace("MARKERS", "const TAB = " + CandidatesTable.Literal(table.Selector(Candidates.Tabs, Candidates.TabElement)) + ";", StringComparison.Ordinal);
    }

    // The ids of the grids that are in a tab.
    private const string GridsInTabScript = """
        ({ tab, ids }) => {
          const t = document.getElementById(tab);
          if (!t) {
            return '[]';
          }
          return JSON.stringify(ids.filter(id => {
            const g = document.getElementById(id);
            return !!g && g !== t && t.contains(g);
          }));
        }
        """;

    // The rows of a grid: the data rows of its own table (not of a grid inside it), whether
    // it still loads, whether it shows its empty message, and its record counter. The grid, its
    // tables, its data rows, its loader, its empty message and its counter are rows of the
    // candidates table; a row the table carries for no build reads as a page that shows none of
    // its markers, and the containers a grid of a grid is told apart by are the rows of the grid
    // and of the readiness of a screen together. The read of the rows composes the data row of
    // the table whatever the shape of the grid: without that row it counts no data rows, as on
    // a page that shows none.
    private const string GridScriptTemplate = """
        (id) => {
          HELPERS
          MARKERS
          const g = document.getElementById(id);
          if (!g) {
            return JSON.stringify({ state: 'missing' });
          }
          if (!vis(g)) {
            const w = where(g);
            return JSON.stringify({ state: 'hidden', t: w.t, c: w.c, s: w.s });
          }
          const own = BOX ? (e => !g.matches(BOX) || e.closest(BOX) === g) : (e => true);
          const modern = CONTENT ? [...g.querySelectorAll(CONTENT)].some(own) : false;
          const rows = !ROW
            ? []
            : modern
              ? (CONTENT ? [...g.querySelectorAll(CONTENT + ' > tbody > ' + ROW)].filter(own) : [])
              : [...g.querySelectorAll('tbody > tr')].filter(r => own(r) && r.querySelector(':scope > td'));
          const loading = LOADER ? [...g.querySelectorAll(LOADER)].some(l => own(l) && vis(l)) : false;
          const empty = EMPTY ? [...g.querySelectorAll(EMPTY)].some(m => own(m) && vis(m)) : false;
          const counter = COUNTER ? [...g.querySelectorAll(COUNTER)].find(c => own(c) && vis(c)) : undefined;
          const state = loading ? 'loading' : (modern && rows.length === 0 && !empty ? 'pending' : 'ok');
          return JSON.stringify({ state, rows: rows.length, counter: counter ? clean(counter.textContent) : null });
        }
        """;

    // The script of a grid, out of the candidates of the read.
    private static string GridScript(CandidatesTable table)
    {
        return GridScriptTemplate
            .Replace("HELPERS", Helpers, StringComparison.Ordinal)
            .Replace("MARKERS", GridMarkers(table), StringComparison.Ordinal);
    }

    // The markers of the read of a grid, as literals of a script.
    private static string GridMarkers(CandidatesTable table)
    {
        string? grid = table.Selector(Candidates.Grids, Candidates.GridElement);
        string? screenContainer = table.Selector(Candidates.ScreenReady, Candidates.ScreenContainer);
        return "const BOX = " + CandidatesTable.Literal(CandidatesTable.AnyOf(grid, screenContainer))
            + ";\n  const CONTENT = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.ContentTable))
            + ";\n  const ROW = " + CandidatesTable.Literal(table.Selector(Candidates.Grids, Candidates.DataRow))
            + ";\n  const LOADER = " + CandidatesTable.Literal(table.Selector(Candidates.Loading, Candidates.GridLoader))
            + ";\n  const EMPTY = " + CandidatesTable.Literal(table.Selector(Candidates.Empty, Candidates.GridEmptyMessage))
            + ";\n  const COUNTER = " + CandidatesTable.Literal(table.Selector(Candidates.Counter, Candidates.RecordsCounter))
            + ";";
    }

    /// <summary>
    /// The hidden elements of the document whose text holds the text, in the order of the document.
    /// </summary>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="text">The text of the find.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The hidden elements; empty when there are none or the script failed.</returns>
    /// <exception cref="TimeoutException">The page did not answer within the bound of a call into the page.</exception>
    public static async Task<IReadOnlyList<HiddenElement>> HiddenAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        List<HiddenElement> found = [];
        using JsonDocument? document = await RunAsync(frame, HiddenScript, new { text, max = MaxHidden }, cancellationToken)
            .ConfigureAwait(false);
        foreach (JsonElement item in ScriptAnswer.Items(document, MaxHidden))
        {
            if (Text(item, "n") is not { Length: > 0 } name)
            {
                continue;
            }

            found.Add(new(name, ReadTab(item)));
        }

        return found;
    }

    /// <summary>
    /// The ids of the tabs a word names; only the ids that may reach a selector.
    /// </summary>
    /// <param name="table">The table of the read: the rows the script takes.</param>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="word">The word the agent typed.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The ids of the tabs, in the order of the document.; empty when the script failed.</returns>
    /// <exception cref="TimeoutException">The page did not answer within the bound of a call into the page.</exception>
    public static async Task<IReadOnlyList<string>> TabsAsync(
        CandidatesTable table,
        IFrame frame,
        string word,
        CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, TabsScript(table), new { word, max = MaxTabs }, cancellationToken)
            .ConfigureAwait(false);
        return Ids(document);
    }

    /// <summary>
    /// The ids of the grids that are in a tab, of the ids the layer asks about.
    /// </summary>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="tab">The id of the tab; it must be safe.</param>
    /// <param name="ids">The ids of the grids; they must be safe.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The ids of the grids in the tab.; empty when the script failed.</returns>
    /// <exception cref="TimeoutException">The page did not answer within the bound of a call into the page.</exception>
    public static async Task<IReadOnlyList<string>> GridsInTabAsync(
        IFrame frame,
        string tab,
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, GridsInTabScript, new { tab, ids }, cancellationToken)
            .ConfigureAwait(false);
        return [.. Ids(document).Where(id => ids.Contains(id, StringComparer.Ordinal))];
    }

    /// <summary>
    /// The rows of a grid as the document shows them now.
    /// </summary>
    /// <param name="table">The table of the read: the rows the script takes.</param>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="id">The id of the grid; it must be safe.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The state of the grid; null when the script failed or its answer is not one.</returns>
    /// <exception cref="TimeoutException">The page did not answer within the bound of a call into the page.</exception>
    public static async Task<GridState?> GridAsync(
        CandidatesTable table,
        IFrame frame,
        string id,
        CancellationToken cancellationToken)
    {
        using JsonDocument? document = await RunAsync(frame, GridScript(table), id, cancellationToken).ConfigureAwait(false);
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root)
        {
            return null;
        }

        int rows = root.TryGetProperty("rows", out JsonElement count)
            && count.ValueKind is JsonValueKind.Number
            && count.TryGetInt32(out int value)
            && value >= 0
                ? value
                : 0;
        return new(Text(root, "state") ?? string.Empty, rows, Text(root, "counter"), ReadTab(root));
    }

    /// <summary>
    /// The selector of the header of a tab: the tab bar names the tab in <c>tabid</c>, an
    /// ARIA tab list in <c>aria-controls</c>.
    /// </summary>
    /// <param name="id">The id of the tab; it must be safe.</param>
    /// <returns>The selector.</returns>
    public static string HeaderSelector(string id)
    {
        if (!ScreenAddress.IsSafeId(id))
        {
            throw new ArgumentException("not a safe id", nameof(id));
        }

        return "[tabid=\"" + id + "\"], [aria-controls=\"" + id + "\"]";
    }

    // The closed tab of an answer of a script: its id when it is safe, its caption, and
    // whether its header is shown. Null when no closed tab holds the element.
    private static ClosedTab? ReadTab(JsonElement item)
    {
        if (Text(item, "t") is not { } id)
        {
            return null;
        }

        bool shown = item.TryGetProperty("s", out JsonElement flag) && flag.ValueKind is JsonValueKind.True;
        string caption = Text(item, "c") ?? string.Empty;
        return ScreenAddress.IsSafeId(id)
            ? new(Id: id, Caption: caption, HeaderShown: shown)
            : new(Id: null, Caption: caption, HeaderShown: false);
    }

    // The safe ids of an answer that is a list of ids.
    private static List<string> Ids(JsonDocument? document)
    {
        List<string> ids = [];
        foreach (JsonElement item in ScriptAnswer.Items(document, MaxTabs))
        {
            if (item.ValueKind is JsonValueKind.String && item.GetString() is { } id && ScreenAddress.IsSafeId(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    // Runs a script of the layer and parses its JSON; null when the script failed, the answer
    // is too long, or it is not JSON. A page that does not answer in time throws the timeout.
    // The markers the script takes are literals of the candidates of the read; a script without
    // the place for them takes none.
    private static async Task<JsonDocument?> RunAsync(IFrame frame, string script, object arg, CancellationToken cancellationToken)
    {
        string body = script
            .Replace("HELPERS", Helpers, StringComparison.Ordinal)
            .Replace("MAX_TEXT", MaxText.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(frame.EvaluateAsync<string?>(body, arg), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // A script that failed has no answer; a page that did not answer in time is the
            // command's timeout, never a miss.
            return null;
        }

        if (string.IsNullOrEmpty(json) || json.Length > MaxJson)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The text of a string property, cut to the length the scripts keep; null otherwise.
    private static string? Text(JsonElement element, string name)
    {
        if (element.ValueKind is not JsonValueKind.Object
            || !element.TryGetProperty(name, out JsonElement value)
            || value.ValueKind is not JsonValueKind.String
            || value.GetString() is not { } text)
        {
            return null;
        }

        return text.Length > MaxText ? text[..MaxText] : text;
    }
}
