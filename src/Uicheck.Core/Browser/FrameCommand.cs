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
/// matches; <c>frame &lt;name&gt; cross-origin</c> (exit 3) for a frame whose document is on
/// another origin than the page, and the current frame stays then. A new document of the page
/// leaves the current frame: a frame that went with the old document answers frame gone until a
/// frame command makes another one current.
/// </summary>
public sealed class FrameCommand : BrowserCommand
{
    // The pause between two looks for a frame that has not come yet.
    private static readonly TimeSpan _poll = TimeSpan.FromMilliseconds(100);

    // The least time a call of the browser in a lookup gets, past the wait of an address too.
    private static readonly TimeSpan _lastLook = TimeSpan.FromSeconds(1);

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
    // address may take at most; null when none comes.
    private static async Task<IFrame?> WaitForAsync(IPage page, string selector, long start, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await LastAsync(page, selector, start, cancellationToken).ConfigureAwait(false) is { } frame)
            {
                return frame;
            }

            if (TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                return null;
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // The frame attached last of the frame elements that match the selector in any frame of the
    // page; null when none does. A frame that goes while it is looked at is left out; a selector
    // the browser refuses fails the command. The frames are a copy: the events of the browser
    // change the list of the page meanwhile.
    private static async Task<IFrame?> LastAsync(IPage page, string selector, long start, CancellationToken cancellationToken)
    {
        IFrame[] frames = FrameScope.Copy(() => page.Frames);
        int last = -1;
        foreach (IFrame parent in frames)
        {
            if (parent.IsDetached)
            {
                continue;
            }

            IReadOnlyList<IElementHandle> elements;
            try
            {
                elements = await BoundAsync(parent.Locator(selector).ElementHandlesAsync(), start, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (PlaywrightException exception) when (!SelectorError.IsInvalidSelector(exception) && !page.IsClosed)
            {
                // The frame went while it was looked at.
                continue;
            }

            foreach (IElementHandle element in elements)
            {
                int index = await IndexAsync(element, frames, start, cancellationToken).ConfigureAwait(false);
                last = Math.Max(last, index);
            }
        }

        return last < 0 ? null : frames[last];
    }

    // The place of the frame of a frame element in the frames of the page, in the order they were
    // attached; -1 for an element that is no frame element, or whose frame went or came later.
    // The element is let go.
    private static async Task<int> IndexAsync(IElementHandle element, IFrame[] frames, long start, CancellationToken cancellationToken)
    {
        try
        {
            IFrame? content = await BoundAsync(element.ContentFrameAsync(), start, cancellationToken).ConfigureAwait(false);
            return content is null ? -1 : IndexOf(frames, content);
        }
        catch (PlaywrightException)
        {
            // The element or its frame went.
            return -1;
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
}
