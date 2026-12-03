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
/// document too, the time an element of an address may take. The answer is
/// <c>frame &lt;name&gt; &lt;url&gt;</c>; <c>no frame &lt;name&gt;</c> (exit 1) when no frame
/// matches in the documents the tool may read; <c>frame &lt;name&gt; cross-origin</c> (exit 3) for
/// a frame whose document is on another origin than the page, and the current frame stays then;
/// <c>timeout: frame</c> (exit 4) when a frame of the page did not answer the last look in time. A new document of the page
/// leaves the current frame: a frame that went with the old document answers frame gone until a
/// frame command makes another one current.
/// </summary>
public sealed class FrameCommand : BrowserCommand
{
    // The pause between two looks for a frame that has not come yet.
    private static readonly TimeSpan _poll = TimeSpan.FromMilliseconds(100);

    // The least time a call of the browser in a lookup gets, past the wait of an address too.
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
            cancellationToken).ConfigureAwait(false);
        if (answer.Code is ExitCode.Ok)
        {
            // The references of the last find or tree name elements of the frame they came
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
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> SwitchAsync(
        TabList tabs,
        Tab tab,
        string name,
        ISiteLayer? layer,
        SiteProfile? profile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(name);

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
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            IFrame? found = await WaitForAsync(page, selector, start, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return Missing(name);
            }

            bool loaded = await LoadedAsync(found, start).ConfigureAwait(false);
            if (Take(tabs, tab, name, found, loaded, profile, start) is { } answer)
            {
                return answer;
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // Makes a frame found in the page the current frame of the tab; null when the frame went
    // meanwhile and time is left to look again. A frame that went while it was made current
    // gives the tab its frame from before back: a frame that went is never made current.
    private static Answer? Take(TabList tabs, Tab tab, string name, IFrame found, bool loaded, SiteProfile? profile, long start)
    {
        if (found.IsDetached)
        {
            return Again(name, start);
        }

        if (!FrameScope.SameOrigin(found))
        {
            return new Answer("frame " + name + " cross-origin", ExitCode.Unavailable);
        }

        IFrame? before = tabs.FrameOf(tab);
        Answer answer = Set(tabs, tab, name, found, found, loaded, profile);
        if (answer.Code is not ExitCode.Ok || !found.IsDetached)
        {
            return answer;
        }

        _ = tabs.SetFrame(tab, before);
        return Again(name, start);
    }

    // The answer of a frame that went before it was made current: null while time is left to
    // look again, no frame otherwise.
    private static Answer? Again(string name, long start) => Left(start) > TimeSpan.Zero ? null : Missing(name);

    // Lets go of a handle of an element: one whose page or frame went is gone already. A let-go
    // that does not end in the time left goes on alone.
    internal static async Task LetGoAsync(IElementHandle element, long start)
    {
        Task release = element.DisposeAsync().AsTask();
        try
        {
            await release.WaitAsync(Left(start), TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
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

    // A call of the browser in a lookup, bounded by the time left of the wait of an address since
    // the start, and never less than a moment (the last look of a wait still gets its answer):
    // past it the call goes on alone, and the command answers its timeout.
    internal static async Task<T> BoundAsync<T>(Task<T> call, long start, CancellationToken cancellationToken)
    {
        TimeSpan bound = Left(start) > _lastLook ? Left(start) : _lastLook;
        try
        {
            return await call.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            HandOver.Observe(call);
            throw;
        }
    }

    // The time left of the wait of an address since the start; never below zero.
    internal static TimeSpan Left(long start)
    {
        TimeSpan left = AddressResolver.ElementWait - TimeProvider.System.GetElapsedTime(start);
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
    // not decide, the command answers its timeout.
    private static async Task<IFrame?> WaitForAsync(IPage page, string selector, long start, CancellationToken cancellationToken)
    {
        while (true)
        {
            Pass pass = await LastAsync(page, selector, start, cancellationToken).ConfigureAwait(false);
            if (!pass.Inconclusive && pass.Found is { } frame)
            {
                return frame;
            }

            if (TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                return pass.Inconclusive ? throw new TimeoutException() : null;
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // One pass over the frames of the page: the frame attached last of the frame elements that
    // match the selector in any frame of the page that may be read. A frame on another origin
    // than the page is never looked in, nor is a frame that goes while it is looked at: the tool
    // never reads there, and the pass decides without them. A frame whose query does not end in
    // its time, or one the pass has no time left for, makes the pass undecided, and the pass
    // stops there. The pass has the time left of the wait, and never less than a moment (the
    // last look of a wait still gets its answer); each query the smaller of that and the time of
    // one frame. A selector the browser refuses fails the command. The frames are a copy: the
    // events of the browser change the list of the page meanwhile.
    private static async Task<Pass> LastAsync(IPage page, string selector, long start, CancellationToken cancellationToken)
    {
        IFrame[] frames = FrameScope.Copy(() => page.Frames);
        long begun = TimeProvider.System.GetTimestamp();
        TimeSpan budget = Left(start) > _lastLook ? Left(start) : _lastLook;
        int last = -1;
        foreach (IFrame parent in frames)
        {
            TimeSpan rest = budget - TimeProvider.System.GetElapsedTime(begun);
            if (rest <= TimeSpan.Zero)
            {
                return new Pass(Found: null, Inconclusive: true);
            }

            (IReadOnlyList<IElementHandle>? elements, bool busy) = await MatchesAsync(
                page,
                parent,
                selector,
                rest < _frameLook ? rest : _frameLook,
                start,
                cancellationToken).ConfigureAwait(false);
            if (busy)
            {
                return new Pass(Found: null, Inconclusive: true);
            }

            if (await LastOfAsync(parent, elements ?? [], frames, start, cancellationToken).ConfigureAwait(false) is not { } index)
            {
                return new Pass(Found: null, Inconclusive: true);
            }

            last = Math.Max(last, index);
        }

        return new Pass(last < 0 ? null : frames[last], Inconclusive: false);
    }

    // The place of the frame attached last of the frame elements of one parent frame, in the
    // frames of the page; -1 when none of them has a frame there; null when the place of one could
    // not be read while the parent is still there, so that the pass decides nothing. Every element
    // is let go, also those not looked at when the look stops or fails.
    private static async Task<int?> LastOfAsync(
        IFrame parent,
        IReadOnlyList<IElementHandle> elements,
        IFrame[] frames,
        long start,
        CancellationToken cancellationToken)
    {
        int last = -1;
        int next = 0;
        try
        {
            while (next < elements.Count)
            {
                IElementHandle element = elements[next++];
                if (await IndexAsync(element, parent, frames, start, cancellationToken).ConfigureAwait(false) is not { } index)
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
                await LetGoAsync(elements[next], start).ConfigureAwait(false);
            }
        }
    }

    // The frame elements that match the selector in one frame of the page, in its bound. No
    // elements when the frame is not looked in: it went, or it is on another origin than the
    // page, before or after its query; their elements are let go. Busy when its query did not end
    // in the bound, or when it failed while the frame is still there: a query left alone goes on,
    // and the elements it still gives are let go when it ends.
    private static async Task<(IReadOnlyList<IElementHandle>? Elements, bool Busy)> MatchesAsync(
        IPage page,
        IFrame parent,
        string selector,
        TimeSpan bound,
        long start,
        CancellationToken cancellationToken)
    {
        if (parent.IsDetached || !FrameScope.SameOrigin(parent))
        {
            return (null, false);
        }

        Task<IReadOnlyList<IElementHandle>> query = parent.Locator(selector).ElementHandlesAsync();
        IReadOnlyList<IElementHandle> elements;
        try
        {
            elements = await query.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The frame is busy: the pass does not decide.
            Abandon(query);
            return (null, true);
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
            return (null, !parent.IsDetached);
        }

        if (!parent.IsDetached && FrameScope.SameOrigin(parent))
        {
            return (elements, false);
        }

        // The frame went, or moved to another origin, while it was looked at: no match of it counts.
        foreach (IElementHandle element in elements)
        {
            await LetGoAsync(element, start).ConfigureAwait(false);
        }

        return (null, false);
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
    // attached; -1 for an element that is no frame element, or whose frame came later, or whose
    // parent frame went; null when the browser failed while the parent frame is still there (its
    // document is being replaced): the place is not known. The element is let go.
    private static async Task<int?> IndexAsync(
        IElementHandle element,
        IFrame parent,
        IFrame[] frames,
        long start,
        CancellationToken cancellationToken)
    {
        try
        {
            IFrame? content = await BoundAsync(element.ContentFrameAsync(), start, cancellationToken).ConfigureAwait(false);
            return content is null ? -1 : IndexOf(frames, content);
        }
        catch (PlaywrightException)
        {
            // The parent frame went, with the element: it is not looked in.
            return parent.IsDetached ? -1 : null;
        }
        finally
        {
            await LetGoAsync(element, start).ConfigureAwait(false);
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
    private static async Task<bool> LoadedAsync(IFrame frame, long start)
    {
        TimeSpan left = AddressResolver.ElementWait - TimeProvider.System.GetElapsedTime(start);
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

    // What one pass of a lookup found: the frame attached last of the matches, and whether a
    // frame did not answer in time, so that the pass decides nothing.
    private readonly record struct Pass(IFrame? Found, bool Inconclusive);
}
