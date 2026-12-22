using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The tabs of one browser context: every page the context opens is a tab, numbered in the
/// order it came, with its own net table and its own errors; one of them is the current tab the
/// commands work on. At most <see cref="Cap"/> tabs are open: a page past the cap closes the
/// oldest tab that is not the current one.
/// </summary>
/// <remarks>
/// The events of the pages and of the context come on the thread of the events of the browser,
/// beside the commands. The list, the current tab, the notes and the state of each tab sit
/// behind one gate that is held for a few field reads and writes only: nothing under it waits,
/// calls a hook or a method of the browser, or takes another lock. A handler never throws: an
/// exception out of a handler of an event closes the connection to the browser. A page that the
/// core makes is claimed by its maker (<see cref="TabMaking"/>) and never counts as a page of
/// the site.
/// </remarks>
[CLSCompliant(false)]
public sealed partial class TabList
{
    /// <summary>
    /// The most tabs open at once.
    /// </summary>
    public const int Cap = 8;

    // The most notes kept between two answers; the rest are counted.
    private const int MaxNotes = 16;

    // The most error texts kept for a held page before it becomes a tab.
    private const int MaxHeldErrors = 64;

    // The value of a claimed page in the table of the claims.
    private static readonly object _claim = new();

    // The time a held page without an opener is held at most while a making of the core's own is
    // abandoned: the time of one making.
    private static readonly TimeSpan _orphanHold = BrowserCommand.ReopenTimeout;

    private readonly Lock _gate = new();
    private readonly TabHooks _hooks;
    private readonly List<TabNote> _notes = [];
    private readonly List<IPage> _held = [];

    // The errors of the held pages, until they become tabs. Under the gate.
    private readonly Dictionary<IPage, TabErrors> _heldErrors = [with(ReferenceEqualityComparer.Instance)];

    // The pages the core made: weakly, so a page that is gone takes its claim with it.
    private readonly ConditionalWeakTable<IPage, object> _claimed = [];

    // The pages of the core's own whose popups are the core's too (the page of the probe of the
    // login, and every page it and they opened): a page one of them opened is never a tab.
    // Weakly, so a page that is gone takes its note with it.
    private readonly ConditionalWeakTable<IPage, object> _followed = [];

    // The held pages that came without an opener that is open: while a making of the core's own
    // is abandoned (see Abandon), one of them may be its page, so they stay held, each until
    // _orphanHold after it came (see Expire). Under the gate.
    private readonly HashSet<IPage> _orphans = [with(ReferenceEqualityComparer.Instance)];

    // The open tabs in the order they came: an array that is replaced, never changed in place.
    private Tab[] _open = [];

    private Tab? _current;


    // Completed by the next page that comes: the waits for a page take it.
    private TaskCompletionSource? _appearance;

    private int _next = 1;
    private int _making;

    // The makings of a page nobody waits for any more that have not ended yet: each is counted
    // until its page comes or the making fails, however late. Under the gate.
    private int _abandoned;
    private int _dropped;
    private int _refused;

    // The last tabs that went unsaid (see Gone).
    private int _unsaid;
    private long _sequence;
    private bool _adopted;
    private bool _detached;


    /// <summary>
    /// Starts the tabs of a context, on the clock of the system.
    /// </summary>
    /// <param name="hooks">What the list calls when its pages do something.</param>
    public TabList(TabHooks hooks)
        : this(hooks, TimeProvider.System)
    {
    }

    /// <summary>
    /// Starts the tabs of a context.
    /// </summary>
    /// <param name="hooks">What the list calls when its pages do something.</param>
    /// <param name="time">
    /// The clock of the makings of a page and of the holds of the pages that come meanwhile.
    /// </param>
    public TabList(TabHooks hooks, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(hooks);
        ArgumentNullException.ThrowIfNull(time);
        _hooks = hooks;
        Time = time;
    }

    // The clock of the makings of a page and of the holds of the pages that come meanwhile.
    internal TimeProvider Time { get; }

    /// <summary>
    /// The current tab; null when there is none (it went, and no tab was made current since).
    /// </summary>
    public Tab? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// The page of the current tab; null when there is no current tab.
    /// </summary>
    public IPage? CurrentPage => Current?.Page;

    /// <summary>
    /// The open tabs in the order they came.
    /// </summary>
    public IReadOnlyList<Tab> Open
    {
        get
        {
            lock (_gate)
            {
                return _open;
            }
        }
    }

    /// <summary>
    /// Follows the pages of the context: every page it opens from now on comes to the list.
    /// </summary>
    /// <param name="context">The context of the tabs.</param>
    public void Watch(IBrowserContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Page += (_, page) => Appeared(page);
        WatchNet(context);

        // The errors of every page come from the context: Playwright reports a page the site
        // opened once its first document committed, and gives the console messages and the
        // errors of that document on the context right after it, so none is missed by a tab
        // that is wired late (a page held while the core made one). The driver keeps them until
        // that report: an error a popup's first script made before a mark, of a popup reported
        // after the mark, comes after it and counts as an error since that mark.
        context.Console += (_, message) => Console(message);
        context.WebError += (_, error) => AddError(error.Page, new ErrorEntry("page", error.Error));
    }

    /// <summary>
    /// Opens the window in which the core makes a page (see <see cref="TabMaking"/>).
    /// </summary>
    /// <returns>The window: disposed when the making is over.</returns>
    public TabMaking BeginMaking()
    {
        lock (_gate)
        {
            _making++;
        }

        return new TabMaking(this);
    }

    /// <summary>
    /// Takes a page the core made and claimed as a tab, before it navigates: the layer of the
    /// site follows it on the thread of the caller (its exception drops the tab, closes its page
    /// and fails the caller), then the core wires the events of the page. The first page of the
    /// list is the page of the session and is said by nobody; a later one is said by the next
    /// answer unless the caller says it (<see cref="Said"/>).
    /// </summary>
    /// <param name="page">The page the core made.</param>
    /// <param name="current">True to make the tab the current one.</param>
    /// <returns>The tab of the page.</returns>
    public Tab Adopt(IPage page, bool current)
    {
        ArgumentNullException.ThrowIfNull(page);
        int mark = Mark();
        (IFrame? main, string? url) = OriginOf(page);
        Tab tab;
        Tab? victim;
        lock (_gate)
        {
            (tab, victim) = Add(page, main, TakeDocument(url), mark, note: _adopted);
            _adopted = true;
            if (current)
            {
                _current = tab;
                LostTab = null;
            }
        }

        try
        {
            _hooks.Layer?.Invoke()?.Listen(page);
        }
        catch (Exception)
        {
            Drop(tab, why: null);
            Retire(victim);
            throw;
        }

        Wire(tab);
        Drain(tab);
        Retire(victim);
        return tab;
    }

    // Claims a page the core made: a hold of it ends, and its page event, when it comes, is
    // left alone.
    internal void Claim(IPage page)
    {
        IFrame? main = MainOf(page);
        lock (_gate)
        {
            Forget(main);
            LoseDocument(page);
            _claimed.AddOrUpdate(page, _claim);
            _ = _held.Remove(page);
            _ = _orphans.Remove(page);
            _ = _heldErrors.Remove(page);
        }
    }

    // Notes a page of the core's own whose popups are the core's too: a page it opens is never
    // added as a tab (see Appeared).
    internal void Follow(IPage page) => _followed.AddOrUpdate(page, _claim);

    // A followed page closed (the page of the probe of the login, or a page it opened), however
    // late its close ended: its claim goes, as a page that closed never comes again, and its late
    // network events are dropped as those of a page that went. A page whose close never ends stays
    // claimed. The handler of the Close event of the page; never throws.
    internal void Unfollowed(IPage page)
    {
        lock (_gate)
        {
            _ = _claimed.Remove(page);
            _gonePages.AddOrUpdate(page, _claim);
        }
    }

    // A making of a page of the core's own that nobody waits for any more, and whose page has not
    // come, goes on alone: until it ends (Abandoned), however late, a page that comes without an
    // opener may be its page, so it is held, never added as a tab (and never takes a place of the
    // cap), for _orphanHold at most.
    internal void Abandon()
    {
        lock (_gate)
        {
            _abandoned++;
        }
    }

    // An abandoned making ended: its page, when it came, is let go; then, once no making is left,
    // the pages held are released as at the end of a window.
    internal void Abandoned(IPage? page)
    {
        if (page is not null)
        {
            Discard(page);
        }

        lock (_gate)
        {
            _abandoned--;
        }

        Release();
    }

    // Ends a window of making: once no making is left, the pages held and not claimed that are
    // still open become tabs of the site, in the order they came; the layer follows them on the
    // thread of the caller. A held page that closed meanwhile is dropped unsaid.
    internal void EndMaking()
    {
        lock (_gate)
        {
            _making--;
        }

        Release();
    }

    // Releases the held pages once no making is left: each becomes a tab of the site or goes (see
    // EndMaking). While a making is abandoned, a page that came without an opener stays held until
    // its hold is up (see Expire).
    private void Release()
    {
        IPage[] held;
        lock (_gate)
        {
            if (_making > 0)
            {
                return;
            }

            // The held pages stay held (their errors still come to them) until each is decided.
            held = [.. _held.Where(page => _abandoned is 0 || !_orphans.Contains(page))];
        }

        int mark = Mark();
        List<(Tab Tab, Tab? Victim)> added = [];
        IPage[] open = Array.FindAll(held, page => !page.IsClosed);
        IFrame?[] mains = Array.ConvertAll(held, page => MainOf(page));
        lock (_gate)
        {
            for (int index = 0; index < held.Length; index++)
            {
                IPage page = held[index];
                _ = _orphans.Remove(page);
                bool stays = _held.Remove(page) && !_detached && Array.IndexOf(open, page) >= 0
                    && !IsKnown(page) && !_claimed.TryGetValue(page, out _);
                if (stays)
                {
                    // The frameless hold the page took when it was reported goes with it.
                    _ = _heldDocuments.Remove(page, out EarlyNet? document);
                    added.Add(Add(page, mains[index], document, mark, note: true));
                }
                else
                {
                    // A held page that became no tab takes its requests with it.
                    Forget(mains[index]);
                    LoseDocument(page);
                }

                // A held page that became no tab takes its errors with it.
                _ = _heldErrors.Remove(page);
            }
        }

        foreach ((Tab tab, Tab? victim) in added)
        {
            FollowSite(tab, victim);
        }

        Signal();
    }

    // A held page without an opener is held _orphanHold at most: then it is held no longer for an
    // abandoned making, and is released once no making is left (see Release).
    private void Expire(IPage page) => HandOver.Observe(ExpireAsync(page));

    // The hold of a held page without an opener (see Expire).
    private async Task ExpireAsync(IPage page)
    {
        await Task.Delay(_orphanHold, Time, CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            if (!_orphans.Remove(page))
            {
                return;
            }
        }

        Release();
    }

    // A page came in the context: the handler of the page event, on the thread of the events.
    // A page the core claimed, or one known already, is left alone, and so is a page a page of the
    // core's own opened (its opener's event decides it, see TabMaking); while the core makes a
    // page, or a page without an opener comes while a making is abandoned, it is held (closed at
    // once past the cap of the held); otherwise it is a tab of the site.
    private void Appeared(IPage page)
    {
        int mark = Mark();
        (IFrame? main, string? url) = OriginOf(page);
        Opener opener = OpenerOf(page);
        (Tab Tab, Tab? Victim)? added = null;
        bool refuse = false;
        bool orphaned = false;
        lock (_gate)
        {
            if (_detached || _claimed.TryGetValue(page, out _) || IsKnown(page))
            {
                return;
            }

            // The page takes its frameless hold now, at the URL it was reported at.
            EarlyNet? document = TakeDocument(url);
            if (opener is Opener.Followed)
            {
                // It never is a tab: its opener reports it right after this.
                _claimed.AddOrUpdate(page, _claim);
                _followed.AddOrUpdate(page, _claim);
                LetGo(main, document);
                return;
            }

            bool orphan = opener is Opener.None;
            if (_making > 0 || (orphan && _abandoned > 0))
            {
                refuse = !HoldPage(page, main, document, orphan);
                orphaned = orphan && !refuse;
            }
            else
            {
                added = Add(page, main, document, mark, note: true);
            }
        }

        if (refuse)
        {
            CloseQuietly(page);
        }

        if (orphaned)
        {
            Expire(page);
        }

        if (added is { } tab)
        {
            FollowSite(tab.Tab, tab.Victim);
        }

        Signal();
    }

    // Holds a page that came while it may not be a tab yet, under the gate: false when the cap of
    // the held is reached, and the page is counted, forgotten and to be closed. A held page keeps
    // its frameless hold until it becomes a tab or not; one without an opener is noted as such.
    private bool HoldPage(IPage page, IFrame? main, EarlyNet? document, bool orphan)
    {
        if (_held.Count >= Cap)
        {
            _refused++;
            _gonePages.AddOrUpdate(page, _claim);
            LetGo(main, document);
            return false;
        }

        _held.Add(page);
        if (orphan)
        {
            _ = _orphans.Add(page);
        }

        if (document is null)
        {
            return true;
        }

        _heldDocuments[page] = document;
        return true;
    }

    // Lets go of the network events held for a page that is no tab and never will be. Under the
    // gate.
    private void LetGo(IFrame? main, EarlyNet? document)
    {
        Forget(main);
        if (document is null)
        {
            return;
        }

        Lose(document);
    }

    // Adds a tab of the page under the gate, with the frameless hold it took and the events held
    // with its main frame: the next number, a note when it is to be said, and
    // past the cap the oldest tab that is not current goes (it is the victim the caller closes
    // outside the gate). Memory never grows past the cap: the victim leaves the list first.
    private (Tab Tab, Tab? Victim) Add(IPage page, IFrame? main, EarlyNet? document, int mark, bool note)
    {
        Tab tab = new(_next++, page, mark, _generation);
        Inherit(tab, main, document);
        Tab? victim = null;
        if (_open.Length >= Cap)
        {
            victim = Array.Find(_open, open => !ReferenceEquals(open, _current)) ?? _open[0];
            _open = Array.FindAll(_open, open => !ReferenceEquals(open, victim));
            victim.Closing = true;
            victim.Gone = true;
            Went(victim);
            Note(new TabNote(victim, Opened: false, "cap"));
        }

        _open = [.. _open, tab];
        if (_heldErrors.Remove(page, out TabErrors? errors))
        {
            tab.Errors.Take(errors);
        }

        if (note)
        {
            Note(new TabNote(tab, Opened: true, Why: null));
        }

        return (tab, victim);
    }

    // A page of the site that became a tab: the core wires its events, then the layer of the
    // site follows it. A layer that fails on it leaves a page nobody may read: it is closed and
    // the next answer says so. Runs outside the gate; never throws.
    private void FollowSite(Tab tab, Tab? victim)
    {
        Wire(tab);
        Drain(tab);
        if (_hooks.Layer?.Invoke() is { } layer)
        {
            try
            {
                layer.Listen(tab.Page);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // The handler of an event never throws: the page is dropped instead.
                Drop(tab, "unfollowed");
            }
        }

        Retire(victim);
    }

    // Wires the events of the page of a tab: the net table, the URL of the main frame, its native
    // dialogs and its end (its errors come from the context, see Watch). A page the core made is
    // wired before it navigates, a page of the site on the thread of the events as it is
    // reported, so a dialog of the page always meets the handler. A page whose URL came before the wiring (a page the site opened is
    // reported once its first document committed) keeps that URL; a page that closed before
    // the wiring is gone at once.
    private void Wire(Tab tab)
    {
        IPage page = tab.Page;
        page.Request += (_, request) => Requested(tab, request);
        page.FrameNavigated += (_, frame) => Navigated(tab, frame);
        page.Close += (_, _) => Gone(tab, crashed: false);
        page.Crash += (_, _) => Gone(tab, crashed: true);
        if (_hooks.Dialog is { } dialogged)
        {
            page.Dialog += (_, dialog) => Dialogged(dialogged, tab, dialog);
        }
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) && IsPageUrl(url))
        {
            lock (_gate)
            {
                tab.Url ??= url;
            }
        }

        if (!page.IsClosed)
        {
            return;
        }

        Gone(tab, crashed: false);
    }

    // A page of a tab raised a native dialog: the hook answers it. A handler of an event never
    // throws: a hook that failed leaves the dialog dismissed, never open.
    private static void Dialogged(Action<Tab, IDialog> hook, Tab tab, IDialog dialog)
    {
        try
        {
            hook(tab, dialog);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            try
            {
                HandOver.Observe(dialog.DismissAsync());
            }
            catch (PlaywrightException)
            {
                // The dialog is closed already.
            }
        }
    }

    // The main frame of a page and its URL without the fragment, read outside the gate; a null
    // frame when the page cannot tell it.
    private static (IFrame? Main, string? Url) OriginOf(IPage page)
    {
        try
        {
            return (page.MainFrame, Bare(page.Url));
        }
        catch (PlaywrightException)
        {
            return (null, null);
        }
    }

    // The main frame of a page, read outside the gate; null when the page cannot tell it.
    private static IFrame? MainOf(IPage page) => OriginOf(page).Main;

    // What the opener of a page is, read outside the gate: Playwright knows the opener of a page
    // already and answers at once, with no opener for a page whose opener closed. Only a page that
    // answers so has none: a page that cannot tell (it fails, or does not answer at once) is taken
    // as one with an opener of the site, and a handler of an event never throws.
    private Opener OpenerOf(IPage page)
    {
        IPage? found = null;
        bool told = false;
        try
        {
            _ = page.OpenerAsync().ContinueWith(
                done =>
                {
                    found = done.Result;
                    told = true;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Opener.Other;
        }

        if (!told)
        {
            return Opener.Other;
        }

        if (found is null)
        {
            return Opener.None;
        }

        return _followed.TryGetValue(found, out _) ? Opener.Followed : Opener.Other;
    }

    // What the opener of a page is when the context reports it.
    private enum Opener
    {
        // No opener that is open: a page the core made, or one whose opener closed.
        None,

        // A page of the core's own whose popups are the core's too.
        Followed,

        // Any other page, or an opener the page could not tell.
        Other,
    }

    // The page of a tab is gone: closed (by the site, by the core, with its context) or crashed.
    // The tab leaves the list and its net table goes; a current tab that went leaves no current
    // tab. Said by the next answer unless the core closed it or it is the last tab. A crashed
    // page is closed. Once the last tab went, the owner hears it. Idempotent; never throws.
    private void Gone(Tab tab, bool crashed)
    {
        bool emptied;
        lock (_gate)
        {
            if (tab.Gone || _detached)
            {
                return;
            }

            tab.Gone = true;

            Went(tab);
            _open = Array.FindAll(_open, open => !ReferenceEquals(open, tab));
            if (ReferenceEquals(_current, tab))
            {
                _current = null;
                LostTab = tab;
            }

            // The last tab that goes is the page of the session that is gone: the restart of the
            // page says so, as with one page; it still counts as lost for a browser that
            // replaces this one.
            emptied = _open.Length is 0;
            if (emptied && !tab.Closing)
            {
                _unsaid++;
            }
            else if (!tab.Closing)
            {
                Note(new TabNote(tab, Opened: false, crashed ? "crashed" : null));
            }
        }

        tab.Net.Reset();
        if (crashed)
        {
            CloseQuietly(tab.Page);
        }

        if (!emptied)
        {
            return;
        }

        _hooks.Emptied?.Invoke();
    }

    // Drops a tab whose page may not be read: it leaves the list, its page is closed, and the
    // next answer says why (a null why says nothing more: the caller fails).
    private void Drop(Tab tab, string? why)
    {
        lock (_gate)
        {
            if (!tab.Gone)
            {
                tab.Gone = true;
                Went(tab);
                tab.Closing = true;
                _open = Array.FindAll(_open, open => !ReferenceEquals(open, tab));
                if (ReferenceEquals(_current, tab))
                {
                    _current = null;
                    LostTab = tab;
                }

                if (why is not null)
                {
                    Note(new TabNote(tab, Opened: false, why));
                }
                else
                {
                    // The caller fails and says it: the tab never was, and no note names it.
                    _ = _notes.RemoveAll(note => ReferenceEquals(note.Tab, tab));
                }
            }
        }

        tab.Net.Reset();
        CloseQuietly(tab.Page);
    }

    // The victim of the cap: its net table goes and its page is closed.
    private static void Retire(Tab? victim)
    {
        if (victim is null)
        {
            return;
        }

        victim.Net.Reset();
        CloseQuietly(victim.Page);
    }

    // Notes an error of the console of a page of the context: only the errors are kept.
    private void Console(IConsoleMessage message)
    {
        if (!string.Equals(message.Type, "error", StringComparison.Ordinal))
        {
            return;
        }

        AddError(message.Page, new ErrorEntry("console", message.Text));
    }

    // Notes an error of a page of the context in the list of its tab. A page held while the core
    // makes one keeps its errors until it becomes a tab (the texts of the first MaxHeldErrors
    // each, every one counted); the errors of any other page (no page, a page the core claimed, a
    // page gone) are dropped.
    private void AddError(IPage? page, ErrorEntry entry)
    {
        if (page is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_detached)
            {
                return;
            }

            if (Array.Find(_open, open => ReferenceEquals(open.Page, page)) is { Gone: false } tab)
            {
                tab.Errors.Add(entry);
                return;
            }

            if (!_held.Contains(page))
            {
                return;
            }

            if (!_heldErrors.TryGetValue(page, out TabErrors? errors))
            {
                errors = new TabErrors(MaxHeldErrors, newest: false);
                _heldErrors[page] = errors;
            }

            errors.Add(entry);
        }
    }

    // Notes the URL of the new document the main frame of the tab asks for: a navigation within
    // the document asks for none. Each hop of a redirect asks again, so the last request holds
    // the URL the document comes with.
    private static void Requested(Tab tab, IRequest request)
    {
        if (!request.IsNavigationRequest || !Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        try
        {
            if (request.Frame != tab.Page.MainFrame)
            {
                return;
            }
        }
        catch (PlaywrightException)
        {
            // The request belongs to no frame of this page.
            return;
        }

        tab.Ask(WithoutFragment(url));
    }

    // Notes the URL of the main frame of the tab, by the rule of the session: a new document
    // always replaces it; a navigation within the document that drops the query of the last URL
    // keeps that query with the fragment the page has now. An error page of the browser is no
    // URL of the site. The owner hears the URL with a number taken under the gate, so a later
    // note always has a greater number.
    private void Navigated(Tab tab, IFrame frame)
    {
        if (frame != tab.Page.MainFrame
            || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri? url)
            || !IsPageUrl(url))
        {
            return;
        }

        bool newDocument = tab.Arrived(WithoutFragment(url));
        Uri noted;
        long sequence;
        lock (_gate)
        {
            if (_detached || tab.Gone)
            {
                return;
            }

            tab.Url = !newDocument && tab.Url is { } last ? SiteAddress.QueryKept(last, url) : url;

            noted = tab.Url;
            sequence = ++_sequence;
        }

        _hooks.Navigated?.Invoke(tab, noted, sequence, newDocument);
    }

    // Tells whether a URL of the main frame is a URL of a page: an error page of the browser is not.
    private static bool IsPageUrl(Uri url) => !url.Scheme.StartsWith("chrome-error", StringComparison.Ordinal);

    // The URL without its fragment: a request never carries the fragment its frame shows.
    private static string WithoutFragment(Uri url) => url.GetLeftPart(UriPartial.Query);

    // Tells whether the page is a tab or held already. Under the gate.
    private bool IsKnown(IPage page) =>
        Array.Exists(_open, open => ReferenceEquals(open.Page, page)) || _held.Contains(page);

    // Keeps a note for the next answer, under the gate: past the most kept, it is counted.
    private void Note(TabNote note)
    {
        if (_notes.Count >= MaxNotes)
        {
            _dropped++;
            return;
        }

        _notes.Add(note);
    }

    // Wakes the waits for a page: a page came, or the held ones were released.
    private void Signal()
    {
        TaskCompletionSource? appearance;
        lock (_gate)
        {
            appearance = _appearance;
            _appearance = null;
        }

        _ = appearance?.TrySetResult();
    }

    // The number of the mark of the session now; 0 without one.
    private int Mark() => _hooks.Mark?.Invoke() ?? 0;

    // Closes a page and goes on without a waiter: its failure is read when it comes.
    private static void CloseQuietly(IPage page)
    {
        try
        {
            HandOver.Observe(page.CloseAsync());
        }
        catch (PlaywrightException)
        {
            // The page is gone already.
        }
    }
}
