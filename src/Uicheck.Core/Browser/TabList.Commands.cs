using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The side of the tabs the commands use: the current tab, its tables, the switch, the close,
/// the waits for a page and the notes of the next answer. The commands of a session come one at
/// a time; the events of the pages come beside them, so every read and write here is one short
/// hold of the gate.
/// </summary>
public sealed partial class TabList
{
    /// <summary>
    /// Tells whether every tab the list had is gone: no tab is open, or the page of each open
    /// tab is closed (its close may not have been heard yet). False before the first tab came.
    /// </summary>
    public bool AllClosed
    {
        get
        {
            Tab[] open;
            lock (_gate)
            {
                if (!_adopted)
                {
                    return false;
                }

                open = _open;
            }

            return Array.TrueForAll(open, tab => tab.Page.IsClosed);
        }
    }

    // The current tab, the tab that was current when it went, and the open tabs, in one read of
    // the gate.
    internal (Tab? Current, Tab? Lost, Tab[] Open) State()
    {
        lock (_gate)
        {
            return (_current, LostTab, _open);
        }
    }

    // The tab that was current when it went; null when a tab is current or none went.
    internal Tab? Lost
    {
        get
        {
            lock (_gate)
            {
                return LostTab;
            }
        }
    }

    // The open tabs and the tabs that went since the last answer without it saying so: what a
    // browser that replaces this one loses.
    internal int Unsettled
    {
        get
        {
            lock (_gate)
            {
                return _detached ? UnsettledAtDetach : UnsettledNow();
            }
        }
    }

    /// <summary>
    /// Makes an open tab the current one.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <returns>False when the tab is gone.</returns>
    public bool MakeCurrent(Tab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        lock (_gate)
        {
            if (tab.Gone || Array.IndexOf(_open, tab) < 0)
            {
                return false;
            }

            _current = tab;
            LostTab = null;
            return true;
        }
    }

    /// <summary>
    /// Empties the tables of every open tab, as a mark does: the errors, and the net tables (the
    /// requests on their way wake up). Every table starts again at the mark given, so no tab
    /// shows anything older than the last mark of the session.
    /// </summary>
    /// <param name="mark">The number of the mark.</param>
    public void ResetAll(int mark)
    {
        Tab[] open;
        long generation;
        lock (_gate)
        {
            // Every network event that arrived until now (held for a page that is no tab yet,
            // queued behind a drain, or on its way to a table) is stamped older than this
            // generation: no table takes it after the mark (NetRecorder compares the stamp in the
            // same step as the add).
            generation = ++_generation;

            // A frameless hold waits for its page by URL only: one from before the mark never
            // shows after it, so it goes, and the later events of its requests are dropped.
            LoseFrameless();
            open = _open;
            foreach (Tab tab in open)
            {
                tab.Errors.Clear();
                tab.Mark = mark;
            }
        }

        foreach (Tab tab in open)
        {
            tab.Net.Reset(generation);
        }
    }

    /// <summary>
    /// Tells whether a tab is gone: it left the list, or its page is closed (its close may not
    /// have been heard yet).
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <returns>True when the tab is gone.</returns>
    public bool IsGone(Tab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        lock (_gate)
        {
            if (tab.Gone)
            {
                return true;
            }
        }

        return tab.Page.IsClosed;
    }

    /// <summary>
    /// Waits for the open tab of a number: a tab that has not come yet is waited for until the
    /// wait is over; a tab that came and went is not.
    /// </summary>
    /// <param name="number">The number of the tab.</param>
    /// <param name="wait">The longest wait.</param>
    /// <param name="time">The clock of the wait.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The tab; null when it is not open.</returns>
    public async Task<Tab?> FindAsync(int number, TimeSpan wait, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        long start = time.GetTimestamp();
        while (true)
        {
            Task appearance;
            lock (_gate)
            {
                if (Array.Find(_open, open => open.Number == number) is { } tab)
                {
                    return tab;
                }

                if (number < _next || _detached)
                {
                    return null;
                }

                appearance = Appearance().Task;
            }

            TimeSpan left = wait - time.GetElapsedTime(start);
            if (left <= TimeSpan.Zero || !await WaitAsync(appearance, left, time, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Tells whether a tab of the number came once (it may have gone since).
    /// </summary>
    /// <param name="number">The number of the tab.</param>
    /// <returns>True when the number was given.</returns>
    public bool Came(int number)
    {
        lock (_gate)
        {
            return number >= 1 && number < _next;
        }
    }

    /// <summary>
    /// Takes an open tab out of the list before its page is closed: its net table goes, and no
    /// note says it (the closer does). The last open tab stays.
    /// </summary>
    /// <param name="number">The number of the tab.</param>
    /// <returns>The tab and whether it was current; a null tab when it is not open; the tab
    /// with <c>Last</c> true when it is the last open one (it stays).</returns>
    public (Tab? Tab, bool WasCurrent, bool Last) Take(int number)
    {
        Tab? tab;
        bool wasCurrent;
        lock (_gate)
        {
            tab = Array.Find(_open, open => open.Number == number);
            if (tab is null || _open.Length is 1)
            {
                return (tab, false, tab is not null);
            }

            tab.Gone = true;

            Went(tab);
            tab.Closing = true;
            _open = Array.FindAll(_open, open => !ReferenceEquals(open, tab));
            wasCurrent = ReferenceEquals(_current, tab);
            if (wasCurrent)
            {
                _current = null;
                LostTab = tab;
            }
        }

        tab.Net.Reset();
        return (tab, wasCurrent, false);
    }

    /// <summary>
    /// Lets go of a page the core made and nobody waits for any more: it is claimed, a tab of it
    /// leaves the list unsaid, and it is closed.
    /// </summary>
    /// <param name="page">The page.</param>
    public void Discard(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        IFrame? main = MainOf(page);
        Tab? tab;
        lock (_gate)
        {
            Forget(main);
            LoseDocument(page);
            _claimed.AddOrUpdate(page, _claim);
            _ = _held.Remove(page);
            _ = _orphans.Remove(page);
            _ = _heldErrors.Remove(page);
            tab = Array.Find(_open, open => ReferenceEquals(open.Page, page));
            if (tab is not null)
            {
                tab.Gone = true;
                Went(tab);
                tab.Closing = true;
                _open = Array.FindAll(_open, open => !ReferenceEquals(open, tab));
                _ = _notes.RemoveAll(note => ReferenceEquals(note.Tab, tab));
                if (ReferenceEquals(_current, tab))
                {
                    _current = null;
                    LostTab = tab;
                }
            }
        }

        tab?.Net.Reset();
        CloseQuietly(page);
    }

    /// <summary>
    /// The caller said that the tab came: no note says it again.
    /// </summary>
    /// <param name="tab">The tab.</param>
    public void Said(Tab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        lock (_gate)
        {
            _ = _notes.RemoveAll(note => note.Opened && ReferenceEquals(note.Tab, tab));
        }
    }

    // The URL of a tab with a fresh number of note: the owner takes the later of this note and
    // a note of the events of the page.
    internal (Uri? Url, long Sequence) UrlOf(Tab tab)
    {
        lock (_gate)
        {
            return (tab.Url, ++_sequence);
        }
    }

    // The errors of the current tab and the mark they start at; null when there is no current tab.
    internal (IReadOnlyList<ErrorEntry> Errors, int Mark)? CurrentErrors()
    {
        lock (_gate)
        {
            return _current is { } tab ? (tab.Errors.ToArray(), tab.Mark) : null;
        }
    }

    // The errors of a tab and the mark they start at, read under the gate.
    internal (IReadOnlyList<ErrorEntry> Errors, int Mark) ErrorsOf(Tab tab)
    {
        lock (_gate)
        {
            return (tab.Errors.ToArray(), tab.Mark);
        }
    }

    // The errors of a tab, read in one hold of the gate: the texts kept, the mark they start at,
    // the counts of each kind (the errors whose texts went too) and the errors whose texts went.
    internal ErrorsRead ReadErrors(Tab tab)
    {
        lock (_gate)
        {
            TabErrors errors = tab.Errors;
            return new ErrorsRead(errors.ToArray(), tab.Mark, errors.Console, errors.Page, errors.Dropped);
        }
    }

    // The errors of a tab as one read gives them (see ReadErrors).
    internal sealed record ErrorsRead(IReadOnlyList<ErrorEntry> Errors, int Mark, int Console, int Page, int Dropped);

    // The tabs a note says came, in the order of the notes, without taking the notes.
    internal IReadOnlyList<Tab> Opening()
    {
        lock (_gate)
        {
            return [.. _notes.Where(note => note.Opened && note.Tab is not null).Select(note => note.Tab!)];
        }
    }

    // Notes that a browser this list replaces lost tabs: the next answer says so.
    internal void NoteLost(int lost)
    {
        if (lost <= 0)
        {
            return;
        }

        lock (_gate)
        {
            Note(new TabNote(Tab: null, Opened: false, Why: null, lost));
        }
    }

    // The notes for the next answer, taken once: the notes, the count of the notes past the most
    // kept, and the count of the pages closed at once while the core made one.
    internal (IReadOnlyList<TabNote> Notes, int Dropped, int Refused) TakeNotes()
    {
        lock (_gate)
        {
            TabNote[] notes = [.. _notes];
            int dropped = _dropped;
            int refused = _refused;
            _notes.Clear();
            _dropped = 0;
            _refused = 0;
            return (notes, dropped, refused);
        }
    }

    // Waits a moment for a page that a gesture opens: until a page comes, the wait is over, or
    // a page came already and waits for the next answer.
    internal async Task SettleAsync(TimeSpan wait, TimeProvider time, CancellationToken cancellationToken)
    {
        Task appearance;
        lock (_gate)
        {
            if (_detached || _held.Count > 0 || _notes.Exists(note => note.Opened))
            {
                return;
            }

            appearance = Appearance().Task;
        }

        _ = await WaitAsync(appearance, wait, time, cancellationToken).ConfigureAwait(false);
    }

    // Takes the list out of its browser: the events of its pages do nothing from now on, and the
    // net tables go (their waiters wake up). What a browser that replaces it loses is kept.
    internal void Detach()
    {
        Tab[] open;
        lock (_gate)
        {
            if (_detached)
            {
                return;
            }

            UnsettledAtDetach = UnsettledNow();
            _detached = true;
            open = _open;
            _open = [];
            _current = null;
            _held.Clear();
            _orphans.Clear();
            _heldErrors.Clear();
            _early.Clear();
            _earlyOrder.Clear();
            _frameless.Clear();
            _heldDocuments.Clear();
        }

        foreach (Tab tab in open)
        {
            tab.Net.Reset();
        }

        Signal();
    }

    // The open tabs, the tabs that went with a note no answer said yet, and the last tabs that
    // went unsaid. Under the gate.
    private int UnsettledNow() =>
        _open.Length + _unsaid + _notes.Count(note => note is { Opened: false, Tab: not null });

    // The completion of the next page. Under the gate.
    private TaskCompletionSource Appearance() =>
        _appearance ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    // The tab that was current when it went, until another tab is made current. Under the gate.
    private Tab? LostTab { get; set; }

    // The open tabs and the tabs gone without an answer saying it, when the list was detached.
    // Under the gate.
    private int UnsettledAtDetach { get; set; }

    // Waits for a task until the wait is over: false when it is.
    private static async Task<bool> WaitAsync(Task task, TimeSpan wait, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(wait, time, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
