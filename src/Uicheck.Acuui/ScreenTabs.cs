using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The tabs and the grids of a screen as addresses of the layer: the
/// closed tab that holds a hidden element and the word that opens it, the header of a tab
/// for act, the grid of a tab for get, and the data rows of a grid. The page is read only,
/// never changed: a closed tab is named, not opened.
/// </summary>
internal static class ScreenTabs
{
    /// <summary>
    /// The hidden matches of a find, with the word that opens the tab of each one.
    /// </summary>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="hidden">The hidden elements the text of the find matched, in the order of the document.</param>
    /// <param name="wrapper">The wrapper of the screen; null when there is none.</param>
    /// <param name="candidates">The candidates of the layer: the words of the tabs take the table of one read of them.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The hidden matches, in the order of the document.</returns>
    /// <exception cref="CandidatesException">The overlay of the site does not load.</exception>
    public static async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(
        IFrame frame,
        IReadOnlyList<HiddenElement> hidden,
        ScreenWrapper? wrapper,
        Candidates candidates,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string?> words = [with(StringComparer.Ordinal)];
        List<HiddenMatch> matches = [];
        CandidatesTable? table = null;
        foreach (HiddenElement element in hidden)
        {
            if (element.Tab is not { } tab)
            {
                matches.Add(new(element.Name, Tab: null, Act: null));
                continue;
            }

            string? act = null;
            if (tab is { Id: { } id, HeaderShown: true } && !words.TryGetValue(id, out act))
            {
                // One read of the table for the whole find: the words of the tabs come from the
                // same file the rows of the read came from.
                table ??= candidates.Load(frame.Page);
                act = await TabWordAsync(frame, id, wrapper, table, cancellationToken).ConfigureAwait(false);
                words[id] = act;
            }

            // The act falls through to null when no word names the tab, and when the read of
            // the tabs finds none: a stale tabs row reads as a page with no tab, and a stale
            // tabs note has no line to ride on here.
            matches.Add(new(element.Name, tab.Caption, act));
        }

        return matches;
    }

    // A bare word: the rows of a grid for get (by its view, else by the tab that holds it),
    // an action for act, else the header of a tab for act; else the core answers. Only an
    // addressable action comes back from the wrapper: one candidate at least. The commands
    // that read the table of the layer load it once and pass the snapshot on.
    public static async Task<AddressResolution?> BareAsync(
        IFrame frame,
        string command,
        string text,
        string word,
        ScreenWrapper? wrapper,
        Candidates candidates,
        CancellationToken cancellationToken)
    {
        if (string.Equals(command, "get", StringComparison.Ordinal))
        {
            if (wrapper?.Grid(word)?.Id is { } gridId)
            {
                return await RowsAsync(frame, text, gridId, wrapper, candidates.Load(frame.Page), cancellationToken)
                    .ConfigureAwait(false);
            }

            return wrapper is null
                ? null
                : await TabGridAsync(frame, text, word, wrapper, candidates.Load(frame.Page), cancellationToken)
                    .ConfigureAwait(false);
        }

        if (!string.Equals(command, "act", StringComparison.Ordinal))
        {
            return null;
        }

        if (wrapper?.Action(word) is not { } action)
        {
            return await TabHeaderAsync(frame, text, word, candidates.Load(frame.Page), cancellationToken)
                .ConfigureAwait(false);
        }

        // The visible toolbar button of the action, else the element of its id; with
        // neither on the page yet, the first of them stays, and the wait of the command answers.
        List<string> selectors = [];
        List<string> elements = [];
        if (ScreenAddress.IsSafeActionName(action.ActionName))
        {
            selectors.Add(ScreenAddress.CommandSelector(action.ActionName!));
            elements.Add(ScreenAddress.CommandElementSelector(action.ActionName!));
        }

        if (ScreenAddress.IsSafeId(action.Id))
        {
            selectors.Add("#" + action.Id);
            elements.Add("#" + action.Id);
        }

        // None shown, and a hidden item or one made on opening the menu: the menu opens and it is clicked.
        if (await ToolbarMenu.ActAsync(frame, text, elements, action.ParentActionName, cancellationToken, ParentCommandName(wrapper, action)).ConfigureAwait(false) is { } through)
        {
            return through;
        }

        foreach (string candidate in selectors)
        {
            ILocator found = frame.Locator(candidate);
            int count = await PageCall.BoundAsync(found.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
            if (count > 0)
            {
                return AcuuiLayer.Ok(found, text, candidate, count);
            }
        }

        string concrete = selectors[0];
        return AcuuiLayer.Ok(frame.Locator(concrete), text, concrete, 0);
    }

    // The command name of the parent action of an action: its action name, the value of the
    // data-cmd attribute of its element; null when the action has no parent or the wrapper has
    // no action with the parent id.
    private static string? ParentCommandName(ScreenWrapper wrapper, WrapperAction action)
    {
        return action.ParentActionName is { } parentId
            ? wrapper.Actions.FirstOrDefault(a => string.Equals(a.Id, parentId, StringComparison.Ordinal))?.ActionName
            : null;
    }

    // The word that opens a tab with act: the id without its tab prefix (tab-Shipping is
    // Shipping), else the id itself; only a word that names this one tab and no action of
    // the screen. Null when there is none.
    private static async Task<string?> TabWordAsync(
        IFrame frame,
        string id,
        ScreenWrapper? wrapper,
        CandidatesTable table,
        CancellationToken cancellationToken)
    {
        string? bare = WithoutTabPrefix(id);
        foreach (string? word in new[] { bare, id })
        {
            if (word is null
                || !ScreenAddress.IsSafeActionName(word)
                || wrapper?.Action(word) is not null)
            {
                continue;
            }

            IReadOnlyList<string> tabs = await ScreenPage.TabsAsync(table, frame, word, cancellationToken)
                .ConfigureAwait(false);
            if (tabs.Count is 1 && string.Equals(tabs[0], id, StringComparison.Ordinal))
            {
                return word;
            }
        }

        return null;
    }

    // The id of a tab without its prefix: tab-Shipping, tab_Shipping and tabShipping are
    // Shipping; null when the id has no such prefix.
    private static string? WithoutTabPrefix(string id)
    {
        if (id.StartsWith("tab-", StringComparison.Ordinal) || id.StartsWith("tab_", StringComparison.Ordinal))
        {
            return id[4..];
        }

        return id.Length > 3 && id.StartsWith("tab", StringComparison.Ordinal) && char.IsAsciiLetterUpper(id[3])
            ? id[3..]
            : null;
    }

    // The header of the tab a word names, for act; null when no tab has the word.
    public static async Task<AddressResolution?> TabHeaderAsync(
        IFrame frame,
        string text,
        string word,
        CandidatesTable table,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tabs = await ScreenPage.TabsAsync(table, frame, word, cancellationToken).ConfigureAwait(false);
        if (tabs.Count is 0)
        {
            // A stale tabs row reads as a page with no tab: the word falls through to the core,
            // and a stale tabs note has no line to ride on here.
            return null;
        }

        if (tabs.Count > 1)
        {
            return AmbiguousTab(word, tabs.Count, table);
        }

        string concrete = ScreenPage.HeaderSelector(tabs[0]);
        ILocator locator = frame.Locator(concrete);
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        return AcuuiLayer.Ok(locator, text, concrete, count);
    }

    // The rows of the grid of the tab a word names (Details is the tab of the view
    // Transactions): one grid of the wrapper in the tab answers; more of them are named, so
    // that the agent picks one in one step. Null when no tab has the word or no grid of the
    // wrapper is in it.
    public static async Task<AddressResolution?> TabGridAsync(
        IFrame frame,
        string text,
        string word,
        ScreenWrapper wrapper,
        CandidatesTable table,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tabs = await ScreenPage.TabsAsync(table, frame, word, cancellationToken).ConfigureAwait(false);
        if (tabs.Count is 0)
        {
            // A stale tabs row reads as a page with no tab: the word falls through to the core,
            // and a stale tabs note has no line to ride on here.
            return null;
        }

        if (tabs.Count > 1)
        {
            return AmbiguousTab(word, tabs.Count, table);
        }

        // The grids the agent can name: a safe id and a view that is an address of the layer.
        Dictionary<string, string> views = [with(StringComparer.Ordinal)];
        foreach (WrapperContainer container in wrapper.Containers)
        {
            if (container is { IsCollection: true, Id: { } id, GraphView: { } view }
                && ScreenAddress.IsSafeId(id)
                && ScreenAddress.Parse(view) is { Row: null, Field: null }
                && wrapper.Grid(view)?.Id == id)
            {
                _ = views.TryAdd(id, view);
            }
        }

        if (views.Count is 0)
        {
            return null;
        }

        IReadOnlyList<string> grids = await ScreenPage.GridsInTabAsync(frame, tabs[0], [.. views.Keys], cancellationToken)
            .ConfigureAwait(false);
        if (grids.Count is 0)
        {
            return null;
        }

        if (grids.Count is 1)
        {
            return await RowsAsync(frame, text, grids[0], wrapper, table, cancellationToken).ConfigureAwait(false);
        }

        string names = string.Join(", ", grids.Select(id => views[id]).Distinct(StringComparer.Ordinal));
        return AcuuiLayer.Failure(
            grids.Count.ToString(CultureInfo.InvariantCulture) + " grids in tab " + text + ": " + names + " (get <view>)"
            + table.Notes((Candidates.Tabs, Candidates.TabElement)),
            ExitCode.Usage);
    }

    // The data rows of a grid, once it stopped loading: a grid the page does not show is
    // not counted, the closed tab that holds it is named. The reads of the wait, and the
    // notes of the answer, take the table of one read of the candidates.
    public static async Task<AddressResolution> RowsAsync(
        IFrame frame,
        string text,
        string gridId,
        ScreenWrapper wrapper,
        CandidatesTable table,
        CancellationToken cancellationToken)
    {
        long start = TimeProvider.System.GetTimestamp();
        GridState? state;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            state = await ScreenPage.GridAsync(table, frame, gridId, cancellationToken).ConfigureAwait(false);
            bool settling = state is { State: "loading" or "pending" };
            if (!settling || TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                break;
            }

            await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }

        if (state is null or { State: "missing" })
        {
            return AcuuiLayer.Failure("not found: " + text + StaleNotes(table), ExitCode.CheckFalse);
        }

        if (state.State is "hidden")
        {
            string where = state.Tab is { } tab
                ? " on tab " + PageText.Quote(tab.Caption) + await ActHintAsync(frame, tab, wrapper, table, cancellationToken).ConfigureAwait(false)
                : string.Empty;
            return AcuuiLayer.Failure("not shown: " + text + where + StaleNotes(table), ExitCode.CheckFalse);
        }

        string notes = StaleNotes(table);
        string line = state.Rows.ToString(CultureInfo.InvariantCulture) + " rows";
        string rows = " " + state.Rows.ToString(CultureInfo.InvariantCulture);
        if (state.Counter is { Length: > 0 } counter && !counter.EndsWith(rows, StringComparison.Ordinal))
        {
            // The grid counts more records than it shows rows: the agent gets its counter too.
            line += " (" + PageText.Quote(counter) + ")";
        }

        if (state.State is "loading")
        {
            return new()
            {
                Direct = new(
                    line + " (still loading after "
                    + AddressResolver.ElementWait.TotalSeconds.ToString(CultureInfo.InvariantCulture) + "s)" + notes,
                    ExitCode.Timeout),
            };
        }

        return new() { Direct = new(line + notes, ExitCode.Ok) };
    }

    // The notes of the read of the rows of a grid: the capabilities a row of which the read
    // needed and the table had not for the build of the page.
    private static string StaleNotes(CandidatesTable table)
    {
        return table.Notes(
            (Candidates.Grids, Candidates.GridElement),
            (Candidates.ScreenReady, Candidates.ScreenContainer),
            (Candidates.Grids, Candidates.ContentTable),
            (Candidates.Grids, Candidates.DataRow),
            (Candidates.Loading, Candidates.GridLoader),
            (Candidates.Empty, Candidates.GridEmptyMessage),
            (Candidates.Counter, Candidates.RecordsCounter));
    }

    // The act hint of a closed tab, as a grid that is not shown gives it.
    private static async Task<string> ActHintAsync(
        IFrame frame,
        ClosedTab tab,
        ScreenWrapper wrapper,
        CandidatesTable table,
        CancellationToken cancellationToken)
    {
        string? word = tab is { Id: { } id, HeaderShown: true }
            ? await TabWordAsync(frame, id, wrapper, table, cancellationToken).ConfigureAwait(false)
            : null;
        return word is null ? " (tab header not shown)" : " (act " + word + ")";
    }

    // The answer of the caller: a word names more than one tab.
    private static AddressResolution AmbiguousTab(string word, int count, CandidatesTable table)
    {
        return AcuuiLayer.Failure(
            count.ToString(CultureInfo.InvariantCulture) + " tabs named " + word + " (ambiguous)"
            + table.Notes((Candidates.Tabs, Candidates.TabElement)),
            ExitCode.Usage);
    }
}
