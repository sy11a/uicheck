using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The frame command: <c>frame &lt;name&gt;</c> makes a frame of the page of the current tab the
/// current frame, the one every address of the tab resolves in from then on. <c>top</c> is the
/// main frame of the page, <c>#&lt;id&gt;</c> the frame of the frame element with that id, and
/// any other name a frame name of the layer of the site. A name is looked for in every frame of
/// the page, whatever frame is current; of several frame elements that match, the frame attached
/// last is taken (the answer names its URL). A frame that has not come yet is waited for, and its
/// document too, the time an element of an address may take; a frame the tool may not read is
/// refused without a wait for its document. The answer is
/// <c>frame &lt;name&gt; &lt;url&gt;</c>; <c>no frame &lt;name&gt;</c> (exit 1) when no frame
/// matches in the documents the tool may read; <c>frame &lt;name&gt; cross-origin</c> (exit 3) for
/// a frame whose document is on another origin than the page, and
/// <c>frame &lt;name&gt; unreadable</c> (exit 3) for one whose document the tool cannot read,
/// and the current frame stays then; <c>timeout: frame</c> (exit 4) when a frame of the page did
/// not answer the last look in time, or a matching frame came or went at the end of the wait. A
/// new document of the page leaves the current frame: a frame that went with the old document
/// answers frame gone until a frame command makes another one current.
/// </summary>
public sealed class FrameCommand : BrowserCommand
{
    // The pause between two looks for a frame that has not come yet.
    private static readonly TimeSpan _poll = TimeSpan.FromMilliseconds(100);

    // The least time a call of the browser in a lookup gets, past the wait of an address too,
    // and the least time a pass over the frames of the page gets.
    private static readonly TimeSpan _lastLook = TimeSpan.FromSeconds(1);

    // The most time the query of one frame of the page in a lookup gets: a frame whose query
    // does not end in it leaves the pass undecided, and the lookup looks again while time is left.
    private static readonly TimeSpan _frameLook = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Starts the frame command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public FrameCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "frame";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) => Usage(args.ToArray());

    /// <summary>
    /// The refusal of the words of a frame command before the browser comes up.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>Null when the words may run; the answer of the caller otherwise.</returns>
    public static Answer? Usage(IReadOnlyList<string> args) =>
        FrameWords.Fit(args) ? null : new Answer(FrameWords.Refused, ExitCode.Usage);

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (Usage(args) is { } usage)
        {
            return usage;
        }

        if (session.Browser is not SessionBrowser { Tabs: { Current: { } tab } tabs })
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        Answer answer = await SwitchAsync(
            tabs,
            tab,
            args[0],
            session.Context.Options.SiteLayer,
            session.Context.Options.Profile,
            session.Context.Time,
            cancellationToken).ConfigureAwait(false);
        if (answer.Code is ExitCode.Ok)
        {
            // The references of the finds and trees of the page name elements of the frame they came
            // from: none of them is read in another one.
            session.ResetRefs();
        }

        return answer;
    }

    /// <summary>
    /// Makes a frame of the page of a tab its current frame, as the command does.
    /// </summary>
    /// <param name="tabs">The tabs of the session.</param>
    /// <param name="tab">The tab.</param>
    /// <param name="name">The name of the frame; it fits the command already.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="profile">The profile of the site; null when there is none.</param>
    /// <param name="time">The clock of the lookup: the wait, the time of each pass and of each call, and the pauses between looks run on it.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> SwitchAsync(
        TabList tabs,
        Tab tab,
        string name,
        ISiteLayer? layer,
        SiteProfile? profile,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(time);

        IPage page = tab.Page;
        if (string.Equals(name, FrameWords.Top, StringComparison.Ordinal))
        {
            return Set(tabs, tab, name, frame: null, page.MainFrame, loaded: true, profile);
        }

        string? selector = FrameWords.Id(name) is { } id ? IdSelector(id) : layer?.FrameSelector(name);
        if (selector is null)
        {
            return Missing(name);
        }

        // Only a frame that is still in the page is made current: a frame that went since it was
        // found (its frame element was removed or put back, or the page loaded a new document) is
        // looked for again, in the time that is left.
        long start = time.GetTimestamp();
        while (true)
        {
            IFrame? found = await WaitForAsync(page, selector, start, time, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return Missing(name);
            }

            // A frame that went before its load is waited for is looked for again at once: its
            // load would never come.
            Answer? answer = found.IsDetached
                ? Again(start, time)
                : await TakeAsync(tabs, tab, name, found, profile, start, time, cancellationToken).ConfigureAwait(false);
            if (answer is not null)
            {
                return answer;
            }

            await Task.Delay(_poll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    // Makes a frame found in the page the current frame of the tab; null when the frame went
    // meanwhile and time is left to look again. A frame that went while it was made current
    // gives the tab its frame from before back: a frame that went is never made current. A frame
    // the tool may not read, by its URLs or by the check of the browser, is refused, and the
    // current frame stays. The access is judged before the load of the document is waited for,
    // so a frame the tool may not read is refused at once and never waited for; a frame it may
    // read is waited for, and judged again once the wait for its load ended, as its document is
    // then. Each check has the time left of the wait, at least a moment: past it the command
    // answers its timeout.
    private static async Task<Answer?> TakeAsync(
        TabList tabs,
        Tab tab,
        string name,
        IFrame found,
        SiteProfile? profile,
        long start,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        Judged before = await JudgeAsync(found, name, start, time, cancellationToken).ConfigureAwait(false);
        if (!before.Readable)
        {
            return before.Answer;
        }

        bool loaded = await LoadedAsync(found, start, time).ConfigureAwait(false);
        Judged after = await JudgeAsync(found, name, start, time, cancellationToken).ConfigureAwait(false);
        if (!after.Readable)
        {
            return after.Answer;
        }

        IFrame? current = tabs.FrameOf(tab);
        Answer answer = Set(tabs, tab, name, found, found, loaded, profile);
        if (answer.Code is not ExitCode.Ok || !found.IsDetached)
        {
            return answer;
        }

        _ = tabs.SetFrame(tab, current);
        return Again(start, time);
    }

    // Judges whether the tool may read a frame found in the page: readable, or the answer of the
    // lookup otherwise (null when the frame went and time is left to look again). A frame the
    // tool may not read, by its URLs or by the check of the browser, answers its refusal. A check
    // the browser failed while the frame is still there (its document, or one that holds it, is
    // being replaced) decided nothing: the frame is looked for again while time is left, as one
    // that went.
    private static async Task<Judged> JudgeAsync(
        IFrame found,
        string name,
        long start,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (found.IsDetached)
        {
            return new Judged(Readable: false, Again(start, time));
        }

        FrameAccess access;
        try
        {
            access = await FrameScope.AccessAsync(found, Bound(start, time), time, cancellationToken).ConfigureAwait(false);
        }
        catch (PlaywrightException) when (!found.Page.IsClosed)
        {
            return new Judged(Readable: false, Again(start, time));
        }

        if (found.IsDetached)
        {
            return new Judged(Readable: false, Again(start, time));
        }

        return access switch
        {
            FrameAccess.Readable => new Judged(Readable: true, Answer: null),
            FrameAccess.Unreadable => new Judged(Readable: false, new Answer("frame " + name + " unreadable", ExitCode.Unavailable)),
            _ => new Judged(Readable: false, new Answer("frame " + name + " cross-origin", ExitCode.Unavailable)),
        };
    }

    // The answer of a frame that went before it was made current: null while time is left to
    // look again. Once the wait is over the lookup decided nothing (a frame matched, and went):
    // the command answers its timeout, never that no frame is there.
    private static Answer? Again(long start, TimeProvider time) =>
        Left(start, time) > TimeSpan.Zero ? null : throw new TimeoutException();

    // Lets go of a handle of an element: one whose page or frame went is gone already. A let-go
    // that does not end in the time left of the wait since the start, on the clock given, goes on
    // alone.
    internal static async Task LetGoAsync(IElementHandle element, long start, TimeProvider time)
    {
        Task release = element.DisposeAsync().AsTask();
        try
        {
            await release.WaitAsync(Left(start, time), time, CancellationToken.None).ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // The element is gone already.
        }
        catch (TimeoutException)
        {
            // The frame is busy: the handle goes with its document.
            HandOver.Observe(release);
        }
    }

    // The bound of one call of the browser in a lookup: the time left of the wait of an address
    // since the start, and never less than a moment (the last look of a wait still gets its
    // answer). Past it the call goes on alone, and the command answers its timeout. A pass over
    // the frames of the page has its own least time, by the number of its frames.
    internal static TimeSpan Bound(long start) => Bound(start, TimeProvider.System);

    // The bound of one call of the browser in a lookup, on the clock of the lookup, as above.
    private static TimeSpan Bound(long start, TimeProvider time)
    {
        TimeSpan left = Left(start, time);
        return left > _lastLook ? left : _lastLook;
    }

    // The time left of the wait of an address since the start, on the clock of the lookup; never
    // below zero.
    private static TimeSpan Left(long start, TimeProvider time) => LeftAt(start, time.GetTimestamp(), time);

    // The time left of the wait of an address since the start, at a moment of the clock of the
    // lookup; never below zero.
    private static TimeSpan LeftAt(long start, long now, TimeProvider time)
    {
        TimeSpan left = AddressResolver.ElementWait - time.GetElapsedTime(start, now);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    // The current frame of the tab is set: the answer names the frame and its URL, and says
    // loading when its document did not load in the wait. A tab that went answers so.
    private static Answer Set(TabList tabs, Tab tab, string name, IFrame? frame, IFrame shown, bool loaded, SiteProfile? profile) =>
        tabs.SetFrame(tab, frame) ? Shown(name, shown, loaded, profile) : Closed(tabs);

    // The answer of a frame made current: its name, its URL, and loading when its document did
    // not load in the wait.
    private static Answer Shown(string name, IFrame shown, bool loaded, SiteProfile? profile) =>
        new("frame " + name + " " + TabAnswers.Shown(shown.Url, profile) + (loaded ? string.Empty : " loading"), ExitCode.Ok);

    // The answer of a tab that went while its frame was looked for.
    private static Answer Closed(TabList tabs) =>
        TabAnswers.Closed(tabs) ?? new Answer("browser closed: run the command again", ExitCode.Unavailable);

    // The answer of a name no frame of the page matches.
    private static Answer Missing(string name) => new("no frame " + name, ExitCode.CheckFalse);

    // The selector of the frame elements of an id: the id holds no quote and no backslash.
    private static string IdSelector(string id) => "[id=\"" + id + "\"]";

    // Waits for a frame whose frame element matches the selector, the time an element of an
    // address may take at most; null when none comes. Only a pass that looked in every frame it
    // may read decides: a match of a pass in which a frame did not answer in time is not taken,
    // and such a pass never says that none is there. When the wait is over and the last pass did
    // not decide, the command answers its timeout. A pass that ran out of its own time ends the
    // wait so: the time of a pass ends no sooner than the wait, so no pass follows it.
    private static async Task<IFrame?> WaitForAsync(IPage page, string selector, long start, TimeProvider time, CancellationToken cancellationToken)
    {
        while (true)
        {
            Pass pass = await LastAsync(page, selector, start, time, cancellationToken).ConfigureAwait(false);
            if (!pass.Inconclusive && pass.Found is { } frame)
            {
                return frame;
            }

            if (pass.Spent)
            {
                throw new TimeoutException();
            }

            if (time.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                return pass.Inconclusive ? throw new TimeoutException() : null;
            }

            await Task.Delay(_poll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    // One pass over the frames of the page: the frame attached last of the frame elements that
    // match the selector in any frame of the page that may be read. A frame on another origin
    // than the page is never looked in, nor is a frame that goes while it is looked at: the tool
    // never reads there, and the pass decides without them. A frame whose query does not end in
    // its time, or one the pass has no time left for, makes the pass undecided, and the pass
    // stops there. The pass has the time left of the wait, and never less than a moment (the
    // last look of a wait still gets its answer); each query the smaller of that and the time of
    // one frame, and each look at the frame of a frame element the time left of the pass. The
    // time of the pass and the time left of the wait are read at one moment, so the time of the
    // pass ends no sooner than the wait; a pass that ran out of it says so. The least time of a
    // pass is the time of one frame for each frame of the pass, at least a moment and at most the
    // bound of a call of the page: the last look of a wait reaches every frame that answers in
    // the time of one frame, so only a frame that does not answer in it ends the wait in a
    // timeout. A selector the browser refuses fails the command. The frames are a copy: the
    // events of the browser change the list of the page meanwhile.
    private static async Task<Pass> LastAsync(IPage page, string selector, long start, TimeProvider time, CancellationToken cancellationToken)
    {
        IFrame[] frames = FrameScope.Copy(() => page.Frames);
        long begun = time.GetTimestamp();
        TimeSpan left = LeftAt(start, begun, time);
        TimeSpan least = Least(frames.Length);
        PassClock clock = new(begun, left > least ? left : least, time);
        int last = -1;
        foreach (IFrame parent in frames)
        {
            TimeSpan rest = clock.Rest;
            if (rest <= TimeSpan.Zero)
            {
                clock.Spend();
                return Undecided(clock);
            }

            TimeSpan bound = rest < _frameLook ? rest : _frameLook;
            (IReadOnlyList<IElementHandle>? elements, bool busy, bool late) = await MatchesAsync(
                page,
                parent,
                selector,
                bound,
                start,
                time,
                cancellationToken).ConfigureAwait(false);
            if (busy)
            {
                if (late && bound == rest)
                {
                    // The query had the rest of the pass, and did not end in it.
                    clock.Spend();
                }

                return Undecided(clock);
            }

            if (await LastOfAsync(parent, elements ?? [], frames, clock, start, time, cancellationToken).ConfigureAwait(false) is not { } index)
            {
                return Undecided(clock);
            }

            last = Math.Max(last, index);
        }

        return new Pass(last < 0 ? null : frames[last], Inconclusive: false, Spent: false);
    }

    // The least time of a pass over a number of frames: the time of one frame for each, never
    // less than a moment and never more than the bound of a call of the page.
    private static TimeSpan Least(int count)
    {
        TimeSpan all = _frameLook * count;
        if (all < _lastLook)
        {
            return _lastLook;
        }

        return all < PageCall.Bound ? all : PageCall.Bound;
    }

    // A pass that decides nothing, and whether it ran out of its time.
    private static Pass Undecided(PassClock clock) => new(Found: null, Inconclusive: true, clock.Spent);

    // The place of the frame attached last of the frame elements of one parent frame, in the
    // frames of the page; -1 when none of them has a frame there; null when the place of one could
    // not be read while the parent is still there, or the pass has no time left for the next one,
    // so that the pass decides nothing. Every element is let go, also those not looked at when the
    // look stops or fails.
    private static async Task<int?> LastOfAsync(
        IFrame parent,
        IReadOnlyList<IElementHandle> elements,
        IFrame[] frames,
        PassClock clock,
        long start,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        int last = -1;
        int next = 0;
        try
        {
            while (next < elements.Count)
            {
                TimeSpan rest = clock.Rest;
                if (rest <= TimeSpan.Zero)
                {
                    clock.Spend();
                    return null;
                }

                IElementHandle element = elements[next++];
                if (await IndexAsync(element, parent, frames, clock, rest, start, time, cancellationToken).ConfigureAwait(false) is not { } index)
                {
                    return null;
                }

                last = Math.Max(last, index);
            }

            return last;
        }
        finally
        {
            for (; next < elements.Count; next++)
            {
                await LetGoAsync(elements[next], start, time).ConfigureAwait(false);
            }
        }
    }

    // The frame elements that match the selector in one frame of the page, in its bound. No
    // elements when the frame is not looked in: it went, or the tool may not read it (by its URLs
    // or by the check of the browser), before or after its query; their elements are let go.
    // Busy when its query or a check did not end in what was left of the bound (late too), or
    // when one failed while the frame is still there: a query left alone goes on, and the
    // elements it still gives are let go when it ends.
    private static async Task<(IReadOnlyList<IElementHandle>? Elements, bool Busy, bool Late)> MatchesAsync(
        IPage page,
        IFrame parent,
        string selector,
        TimeSpan bound,
        long start,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        long begun = time.GetTimestamp();

        // The checks around the query are sealed: its elements count only from the document both
        // checked.
        FrameSeal seal = new();
        (bool readable, bool busy, bool late) = await LookableAsync(page, parent, seal, bound, time, cancellationToken).ConfigureAwait(false);
        if (!readable)
        {
            return (null, busy, late);
        }

        Task<IReadOnlyList<IElementHandle>> query = parent.Locator(selector).ElementHandlesAsync();
        IReadOnlyList<IElementHandle> elements;
        try
        {
            elements = await query.WaitAsync(Rest(bound, begun, time), time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The frame is busy: the pass does not decide.
            Abandon(query);
            return (null, true, true);
        }
        catch (OperationCanceledException)
        {
            Abandon(query);
            throw;
        }
        catch (PlaywrightException exception) when (!SelectorError.IsInvalidSelector(exception) && !page.IsClosed)
        {
            // A frame that went while it was looked at is not looked in; a failure of a frame that
            // is still there (its document is being replaced) leaves the pass undecided.
            return (null, !parent.IsDetached, false);
        }

        (readable, busy, late) = await LookableAsync(page, parent, seal, Rest(bound, begun, time), time, cancellationToken).ConfigureAwait(false);
        if (readable)
        {
            return (elements, false, false);
        }

        // The frame went, or may no longer be read, while it was looked at, or the check after the
        // look did not decide: no match of it counts.
        foreach (IElementHandle element in elements)
        {
            await LetGoAsync(element, start, time).ConfigureAwait(false);
        }

        return (null, busy, late);
    }

    // Tells whether a pass may look in a frame of the page, in the bound: not when the frame
    // went, or when the tool may not read it. The main frame needs no call. Busy when the check
    // did not end in the bound (late too), or failed while the frame is still there (its
    // document, or one that holds it, is being replaced). A later check with the seal of an
    // earlier one is not lookable when the frame loaded another document since.
    private static async Task<(bool Readable, bool Busy, bool Late)> LookableAsync(
        IPage page,
        IFrame parent,
        FrameSeal seal,
        TimeSpan bound,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (parent.IsDetached)
        {
            return (false, false, false);
        }

        try
        {
            FrameAccess access = await FrameScope.AccessAsync(parent, seal, bound, time, cancellationToken).ConfigureAwait(false);
            return (access is FrameAccess.Readable && !parent.IsDetached, false, false);
        }
        catch (TimeoutException)
        {
            return (false, true, true);
        }
        catch (PlaywrightException) when (!page.IsClosed)
        {
            return (false, !parent.IsDetached, false);
        }
    }

    // What is left of a bound since a moment; never below zero.
    private static TimeSpan Rest(TimeSpan bound, long since, TimeProvider time)
    {
        TimeSpan left = bound - time.GetElapsedTime(since);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    // A query left to go on alone: its failure is observed, and the elements it gives when it
    // ends are let go, each let-go observed.
    private static void Abandon(Task<IReadOnlyList<IElementHandle>> query)
    {
        HandOver.Observe(query);
        Task release = query.ContinueWith(
            static done =>
            {
                foreach (IElementHandle element in done.Result)
                {
                    HandOver.Observe(element.DisposeAsync().AsTask());
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        HandOver.Observe(release);
    }

    // The place of the frame of a frame element in the frames of the page, in the order they were
    // attached; -1 for an element that is no frame element, whose frame went, or whose parent
    // frame went. Null when the place is not known: the frame is there but came after the copy of
    // the frames of the pass, the browser did not answer in the time left of the pass, or it
    // failed while the parent frame is still there (its document is being replaced). The look has
    // the rest of the pass: one that does not end in it spends the pass. The element is let go.
    private static async Task<int?> IndexAsync(
        IElementHandle element,
        IFrame parent,
        IFrame[] frames,
        PassClock clock,
        TimeSpan bound,
        long start,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        try
        {
            IFrame? content = await PageCall.ClockedAsync(element.ContentFrameAsync(), bound, time, cancellationToken).ConfigureAwait(false);
            if (content is null)
            {
                return -1;
            }

            int index = IndexOf(frames, content);
            return index >= 0 || content.IsDetached ? index : null;
        }
        catch (TimeoutException)
        {
            // The frame is busy, and the pass has no time left: it does not decide. The call goes
            // on alone, watched.
            clock.Spend();
            return null;
        }
        catch (PlaywrightException)
        {
            // The parent frame went, with the element: it is not looked in.
            return parent.IsDetached ? -1 : null;
        }
        finally
        {
            await LetGoAsync(element, start, time).ConfigureAwait(false);
        }
    }

    // The place of a frame in a list, by reference; -1 when it is not there.
    private static int IndexOf(IFrame[] frames, IFrame frame)
    {
        for (int index = 0; index < frames.Length; index++)
        {
            if (ReferenceEquals(frames[index], frame))
            {
                return index;
            }
        }

        return -1;
    }

    // Waits for the document of a frame to load, until the time an element of an address may
    // take is over since the start (at least 1 ms: 0 would wait for ever); false when it did not
    // load in time, or the frame went.
    private static async Task<bool> LoadedAsync(IFrame frame, long start, TimeProvider time)
    {
        TimeSpan left = AddressResolver.ElementWait - time.GetElapsedTime(start);
        try
        {
            await frame.WaitForLoadStateAsync(
                LoadState.Load,
                new FrameWaitForLoadStateOptions { Timeout = (float)Math.Max(left.TotalMilliseconds, 1) })
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return false;
        }
    }

    // What the check of the access of a found frame decided: whether the tool may read it, and
    // when it may not, the answer of the lookup (null: the frame went, and is looked for again).
    private readonly record struct Judged(bool Readable, Answer? Answer);

    // What one pass of a lookup found: the frame attached last of the matches, whether a frame
    // did not answer in time, so that the pass decides nothing, and whether the pass ran out of
    // its own time (it ends no sooner than the wait, so the wait is over).
    private readonly record struct Pass(IFrame? Found, bool Inconclusive, bool Spent);

    // The clock of one pass of a lookup: when it began, the time it has, and whether the pass ran
    // out of it. One pass runs at a time on it.
    private sealed class PassClock(long begun, TimeSpan budget, TimeProvider time)
    {
        // The time left of the pass; zero or below when it has none.
        public TimeSpan Rest => budget - time.GetElapsedTime(begun);

        // Whether the pass ran out of its time: a look that had the rest of it did not end in
        // it, or no time was left for the next look.
        public bool Spent { get; private set; }

        // Notes that the pass ran out of its time.
        public void Spend() => Spent = true;
    }
}
