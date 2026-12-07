using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// What the answers say of the tabs: the notes at the end of an answer (the tabs, then the
/// native dialogs of the session, whose messages are quoted page text), the answer of a command
/// whose current tab went, and the URL of a tab as an answer shows it. The URL of a tab is text
/// of the page: it shows as a reopen shows it (the origin, quoted unless it is the origin of the
/// site, and the path without its query, its fragment and its matrix parameters, quoted when it
/// holds a mark that may not reach an answer), so it holds no space, no <c>;</c> and no
/// <c>=</c> outside a quote and never passes for another field of the line.
/// </summary>
internal static class TabAnswers
{
    /// <summary>
    /// The most notes an answer shows; the rest are counted.
    /// </summary>
    internal const int ShownNotes = 8;

    /// <summary>
    /// The most notes of native dialogs an answer shows; the rest are counted.
    /// </summary>
    internal const int ShownDialogs = 3;

    // The page of the browser that loads nothing: the one URL of no site shown as it is.
    private const string Blank = "about:blank";

    /// <summary>
    /// The time a gesture (an act, a press) waits for a page it may open before it answers.
    /// </summary>
    internal static TimeSpan Settle { get; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The time an answer waits for the documents of the new tabs it names, all together, and
    /// the time the switch to a tab that has not come yet waits for it.
    /// </summary>
    internal static TimeSpan Wait { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The answer with the notes of the tabs since the last answer at its end, as
    /// <see cref="WithNotesAsync(HostSession, Answer, bool, string, CancellationToken)"/> gives it
    /// for a command without a name (a spill is named <c>out</c>).
    /// </summary>
    /// <param name="session">The session of the command.</param>
    /// <param name="answer">The answer of the command.</param>
    /// <param name="gesture">True when the command is a gesture that may open a page.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer with its notes.</returns>
    internal static async Task<Answer> WithNotesAsync(
        HostSession session,
        Answer answer,
        bool gesture,
        CancellationToken cancellationToken)
    {
        string? notes = await NotesAsync(session, answer, gesture, cancellationToken).ConfigureAwait(false);
        return Ended(session, answer, notes, string.Empty);
    }

    /// <summary>
    /// The answer with the notes of the tabs since the last answer at its end. A gesture that
    /// answered 0 first waits a moment for a page it may open. A new tab is named once its
    /// document has loaded, waited for <see cref="Wait"/> at most for all of them together; a
    /// document that did not load in time says <c>loading</c>. The notes stay in the visible part
    /// of an answer that spills: they take their room in the cap before the answer is cut.
    /// </summary>
    /// <param name="session">The session of the command.</param>
    /// <param name="answer">The answer of the command.</param>
    /// <param name="gesture">True when the command is a gesture that may open a page.</param>
    /// <param name="command">The name of the command: it names the spill file.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer with its notes.</returns>
    internal static async Task<Answer> WithNotesAsync(
        HostSession session,
        Answer answer,
        bool gesture,
        string command,
        CancellationToken cancellationToken)
    {
        string? notes = await NotesAsync(session, answer, gesture, cancellationToken).ConfigureAwait(false);
        return Ended(session, answer, notes, command);
    }

    // The notes of the tabs since the last answer, then the notes of the native dialogs, each
    // after "; ", taken once; null when there are none (see WithNotesAsync).
    private static async Task<string?> NotesAsync(
        HostSession session,
        Answer answer,
        bool gesture,
        CancellationToken cancellationToken)
    {
        string? tabs = await TabNotesAsync(session, answer, gesture, cancellationToken).ConfigureAwait(false);
        string? dialogs = DialogNotes(session);
        return tabs is null && dialogs is null ? null : tabs + dialogs;
    }

    // The notes of the native dialogs since the last answer, each after "; ", taken once: at most
    // ShownDialogs, then the count of the rest. Null when none came.
    private static string? DialogNotes(HostSession session)
    {
        (IReadOnlyList<DialogNote> notes, int dropped) = session.Dialogs.TakeNotes();
        if (notes.Count is 0 && dropped is 0)
        {
            return null;
        }

        StringBuilder text = new();
        int shown = Math.Min(notes.Count, ShownDialogs);
        for (int index = 0; index < shown; index++)
        {
            DialogNote note = notes[index];
            _ = text.Append("; dialog ").Append(note.Type).Append(' ').Append(note.Tab).Append(' ').Append(note.Message)
                .Append(note.Accepted ? " accepted" : " dismissed").Append(note.Armed ? " armed" : string.Empty);
        }

        int more = dropped + notes.Count - shown;
        if (more > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $"; dialogs +{more} more");
        }

        return text.ToString();
    }

    // The notes of the tabs since the last answer (see NotesAsync); null when there are none.
    private static async Task<string?> TabNotesAsync(
        HostSession session,
        Answer answer,
        bool gesture,
        CancellationToken cancellationToken)
    {
        if (session.Browser is not SessionBrowser { Tabs: { } tabs })
        {
            return null;
        }

        TimeProvider time = session.Context.Time;
        if (gesture && answer.Code is ExitCode.Ok)
        {
            await tabs.SettleAsync(Settle, time, cancellationToken).ConfigureAwait(false);
        }

        // The documents of the new tabs are waited for first, with the notes left in place: a
        // wait the token stops loses no note. The notes are taken after it, and written at once.
        HashSet<Tab> loaded = await LoadedAsync(tabs.Opening(), time, cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        if (notes.Count is 0 && dropped is 0 && refused is 0)
        {
            return null;
        }

        return Text(notes, dropped, refused, loaded, session.Context.Options.Profile);
    }

    // The answer with the notes at its end, written by the writer of the session so the notes
    // keep their room in the cap; the answer as it is without notes.
    private static Answer Ended(HostSession session, Answer answer, string? notes, string command) =>
        notes is null ? answer : session.Writer.LineKeepingEnd(answer.Line, notes, answer.Code, command);

    /// <summary>
    /// The tab a command that needs the current tab starts on, from one read of the tabs: null
    /// when it may run (with the tab), or the answer in its place. A current tab that went while
    /// other tabs are open answers that the tab closed; no current tab, or a dead browser, with no
    /// other tab open answers that the browser closed (the page is marked dead, and the next
    /// command restarts it). No command ever reads no tab.
    /// </summary>
    /// <param name="browser">The browser the command runs in.</param>
    /// <param name="start">The tab the command starts on; null with an answer, or for a browser
    /// without tabs.</param>
    /// <returns>Null when the command may run; the answer in its place otherwise.</returns>
    internal static Answer? Start(ISessionBrowser browser, out Tab? start)
    {
        start = null;
        if (browser is not SessionBrowser { Tabs: { } tabs })
        {
            return null;
        }

        (Tab? current, Tab? lost, Tab[] open) = tabs.State();
        if (current is { Page.IsClosed: false } && !browser.IsDead)
        {
            start = current;
            return null;
        }

        Tab[] others = [.. open.Where(tab => !ReferenceEquals(tab, current) && !tab.Page.IsClosed)];
        if (others.Length > 0)
        {
            return new Answer(
                "tab " + ((current ?? lost)?.Id ?? "current") + " closed: open tabs " + Ids(others) + ", switch with tab <n>",
                ExitCode.Unavailable);
        }

        browser.MarkDead();
        return new Answer("browser closed: run the command again", ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a command that read the tab it started on, once it ran: when that tab went
    /// meanwhile, the answer of a closed tab (another tab is open) or of a dead page (none is),
    /// never a result read from no tab or from another tab. Null when the tab is there, when the
    /// command started on no tab, or when the session holds another browser now (a clear of the
    /// cache replaced it).
    /// </summary>
    /// <param name="session">The session of the command.</param>
    /// <param name="browser">The browser the command ran in.</param>
    /// <param name="start">The tab the command started on; null for none.</param>
    /// <returns>The answer in place of the command's; null to keep it.</returns>
    internal static Answer? AfterRead(HostSession session, ISessionBrowser browser, Tab? start)
    {
        if (start is null || !ReferenceEquals(session.Browser, browser) || browser is not SessionBrowser { Tabs: { } tabs }
            || !tabs.IsGone(start))
        {
            return null;
        }

        if (Closed(tabs, start) is { } closed)
        {
            return closed;
        }

        browser.MarkDead();
        return new Answer("browser closed: run the command again", ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a command whose current tab went while other tabs are open: it never reads
    /// another tab than the agent believes is current. Null when the current tab is there, or
    /// when no open tab is left (the session restarts its page then, as before tabs).
    /// </summary>
    /// <param name="session">The session of the command.</param>
    /// <returns>The answer; null when the command may run.</returns>
    internal static Answer? Closed(HostSession session) =>
        session.Browser is SessionBrowser { Tabs: { } tabs } ? Closed(tabs) : null;

    /// <summary>
    /// The answer of a current tab that went while other tabs are open (see
    /// <see cref="Closed(HostSession)"/>).
    /// </summary>
    /// <param name="tabs">The tabs.</param>
    /// <returns>The answer; null when the current tab is there or no open tab is left.</returns>
    internal static Answer? Closed(TabList tabs)
    {
        Tab? current = tabs.Current;
        return current is { Page.IsClosed: false } ? null : Closed(tabs, current ?? tabs.Lost);
    }

    // The answer of a tab that went while other tabs are open: the site closed it, so it is the
    // exit and the reason class of a closed browser (exit 3), never a mistake of the caller. Null
    // when no other open tab is left.
    private static Answer? Closed(TabList tabs, Tab? gone)
    {
        Tab[] others = [.. tabs.Open.Where(tab => !ReferenceEquals(tab, gone) && !tab.Page.IsClosed)];
        if (others.Length is 0)
        {
            return null;
        }

        return new Answer(
            "tab " + (gone?.Id ?? "current") + " closed: open tabs " + Ids(others) + ", switch with tab <n>",
            ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a tab that is not open: it came and went, or it never came.
    /// </summary>
    /// <param name="tabs">The tabs of the session.</param>
    /// <param name="number">The number of the tab.</param>
    /// <returns>The answer: exit 3 for a tab that went (the site, or the agent, closed it), exit 2
    /// for a tab that never came.</returns>
    internal static Answer Missing(TabList tabs, int number)
    {
        string id = Tab.IdOf(number);
        string open = "open tabs " + Ids(tabs.Open);
        return tabs.Came(number)
            ? new Answer("tab " + id + " closed: " + open, ExitCode.Unavailable)
            : new Answer("no tab " + id + ": " + open, ExitCode.Usage);
    }

    /// <summary>
    /// The names of the tabs, separated by a space.
    /// </summary>
    /// <param name="tabs">The tabs.</param>
    /// <returns>The names, for example <c>t1 t3</c>.</returns>
    internal static string Ids(IEnumerable<Tab> tabs) => string.Join(' ', tabs.Select(tab => tab.Id));

    /// <summary>
    /// The URL of the page of a tab as an answer shows it.
    /// </summary>
    /// <param name="text">The URL of the page.</param>
    /// <param name="profile">The profile of the site; null when there is none.</param>
    /// <returns>The shown URL.</returns>
    internal static string Shown(string? text, SiteProfile? profile)
    {
        if (string.Equals(text, Blank, StringComparison.Ordinal))
        {
            return Blank;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? url))
        {
            return PageText.Quote(text, 16);
        }

        if (url.Scheme is not ("http" or "https"))
        {
            return PageText.Quote(url.Scheme + ":", 16);
        }

        return profile is not null
            ? BrowserCommand.Reopened(url, profile)
            : PageText.Quote(SiteOrigin.Of(url)) + PageText.Path(url.AbsolutePath);
    }

    // Waits for the documents of the new tabs to load, all together no longer than the wait;
    // the tabs whose document loaded (or whose page closed).
    private static async Task<HashSet<Tab>> LoadedAsync(IReadOnlyList<Tab> opening, TimeProvider time, CancellationToken cancellationToken)
    {
        HashSet<Tab> loaded = [];
        long start = time.GetTimestamp();
        foreach (Tab tab in opening.Take(ShownNotes))
        {
            TimeSpan left = Wait - time.GetElapsedTime(start);
            if (await LoadedAsync(tab.Page, left, cancellationToken).ConfigureAwait(false))
            {
                _ = loaded.Add(tab);
            }
        }

        return loaded;
    }

    // The notes as the end of an answer: each "; " and one note, the most shown first.
    private static string Text(IReadOnlyList<TabNote> notes, int dropped, int refused, HashSet<Tab> loaded, SiteProfile? profile)
    {
        StringBuilder text = new();
        int shown = Math.Min(notes.Count, ShownNotes);
        for (int index = 0; index < shown; index++)
        {
            _ = text.Append("; ").Append(Note(notes[index], loaded, profile));
        }

        if (refused > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $"; {refused} new {Tabs(refused)} closed (cap)");
        }

        int more = dropped + notes.Count - shown;
        if (more > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $"; +{more} more tab notes: tabs");
        }

        return text.ToString();
    }

    // One note: a tab that came (loading unless its document loaded in the wait), a tab that went,
    // or the tabs a replaced browser lost.
    private static string Note(TabNote note, HashSet<Tab> loaded, SiteProfile? profile)
    {
        if (note.Tab is not { } tab)
        {
            return note.Lost.ToString(CultureInfo.InvariantCulture) + " other " + Tabs(note.Lost) + " lost";
        }

        if (!note.Opened)
        {
            return "closed tab " + tab.Id + (note.Why is { } why ? " (" + why + ")" : string.Empty);
        }

        bool ready = loaded.Contains(tab) || tab.Page.IsClosed;
        return "opened tab " + tab.Id + " " + Shown(tab.Page.Url, profile) + (ready ? string.Empty : " loading");
    }

    // Waits for the document of a page to load, no longer than the time left (at least 1 ms:
    // 0 would wait for ever). A page that closed has nothing to wait for. A wait the token stops
    // goes on alone; its failure is read when it comes.
    private static async Task<bool> LoadedAsync(IPage page, TimeSpan left, CancellationToken cancellationToken)
    {
        if (page.IsClosed)
        {
            return true;
        }

        Task wait = page.WaitForLoadStateAsync(
            LoadState.DOMContentLoaded,
            new PageWaitForLoadStateOptions { Timeout = (float)Math.Max(left.TotalMilliseconds, 1) });
        try
        {
            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // Not loaded in time, or the page went meanwhile (a later note says so).
            return page.IsClosed;
        }
        catch (OperationCanceledException)
        {
            HandOver.Observe(wait);
            throw;
        }
    }

    // The noun of a count of tabs.
    private static string Tabs(int count) => count is 1 ? "tab" : "tabs";
}
