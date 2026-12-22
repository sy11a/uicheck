using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The open command: it opens a page of the site and tells what the site answered.
/// </summary>
public sealed class OpenCommand : BrowserCommand
{
    // The time the page may take to come.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    // The time the page may take to load again after an aborted open: a third of the open's.
    private static readonly TimeSpan _stayTimeout = _timeout / 3;

    // The time a go-to of the open waits for the driver: the timeout of the navigation and the
    // time the driver may take to answer past it. A stop of the command ends the wait at once.
    private static readonly TimeSpan _goBound = _timeout + LoginCall.Margin;

    // The word of the open that asks for the shell of the site: the page the site shows its
    // screens in is left as it is, and the commands read the screen in its frame. The profile
    // of the site says the same by default (openShell); the word forces it on. Public: the
    // command line of the open forwards the word to the host.
    public const string ShellOption = "--shell";

    /// <summary>
    /// Starts the open command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public OpenCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <summary>
    /// The tab an open frames after its page came: the tabs of the browser, the tab the open
    /// runs on, and the clock of the wait for the frame. When the layer of the site names a
    /// frame for the open it gave (a page the site shows its screens in), the open makes that
    /// frame the current frame of the tab, the one every address of the tab resolves in from
    /// then on, as the frame command does. Null when the caller has no tabs: the open frames
    /// nothing, and the reads of the page stay on its main frame.
    /// </summary>
    /// <param name="Tabs">The tabs of the browser of the session.</param>
    /// <param name="Tab">The tab the open runs on; its page is the page of the open.</param>
    /// <param name="Time">The clock of the wait for the frame and of its document.</param>
    [CLSCompliant(false)]
    public sealed record Framing(TabList Tabs, Tab Tab, TimeProvider Time);

    /// <inheritdoc/>
    public override string Name => "open";

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // Every open drops the missed reopen: the answer of the open itself tells where the
        // page went, so an older URL is stale whatever the open answers.
        session.NotReopened = null;

        SiteProfile? profile = session.Context.Options.Profile;
        if (profile is null)
        {
            return new Answer("open needs a URL", ExitCode.Usage);
        }

        Action top = TopOf(session);
        Framing? framing = session.Browser is SessionBrowser browser && browser.Tabs.Current is { } tab
            ? new Framing(browser.Tabs, tab, session.Context.Time)
            : null;
        OpenTarget target = await TargetOfAsync(session.Page, profile, session.Context.Options.SiteLayer, args, cancellationToken)
            .ConfigureAwait(false);
        Answer answer = target.Answer
            ?? await GoAsync(
                target,
                profile,
                session.Context.Options.SiteLayer,
                new Going(top, framing, session.Dialogs),
                TimeProvider.System,
                cancellationToken)
                .ConfigureAwait(false);

        // The frame the open took for the tab (a shell the layer framed) is not the frame the
        // references of the finds and trees of the page came from: none of them is read in it.
        if (framing?.Tabs.FrameOf(framing.Tab) is not null)
        {
            session.ResetRefs();
        }

        return answer;
    }

    // An open starts the current tab at the main frame of its page, before the page goes: no
    // event of the page sets the frame, so after the open the tab is at its top whatever the
    // order of the events. The references of the finds and trees of the page in the frame it left name
    // nothing in the top document: they go.
    private static Action TopOf(HostSession session) => () => Top(session);

    // Sets the current tab of the session at the main frame of its page (see TopOf); the top
    // command does the same for every open tab at the start of a plan run and of a second route
    // of a check.
    internal static void Top(HostSession session)
    {
        if (session.Browser is not SessionBrowser { Tabs: { Current: { } tab } tabs }
            || tabs.FrameOf(tab) is null
            || !tabs.SetFrame(tab, frame: null))
        {
            return;
        }

        session.ResetRefs();
    }

    /// <summary>
    /// Runs the open command on a page without a session: the URL of the target, the goto
    /// and the answer line. The caller owes the probe of the login
    /// and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in; null when the browser is gone.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the target first.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <param name="navigating">Called right before the page goes to the target, never for a
    /// target that is refused or names no page; null for nothing.</param>
    /// <param name="framing">The tab the open frames when the layer names a frame for the open
    /// it gave; null when the caller has no tabs.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken,
        Action? navigating = null,
        Framing? framing = null)
    {
        OpenTarget target = await TargetOfAsync(page, profile, layer, args, cancellationToken).ConfigureAwait(false);
        return target.Answer
            ?? await GoAsync(target, profile, layer, new Going(navigating, framing, Dialogs: null), TimeProvider.System, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the open command on a page without a session, as <see cref="RunOnPageAsync"/> does,
    /// with the bounds of its go-tos (the open's, and the load again after an aborted open) on
    /// the clock given. Internal for the tests: they move the clock past a bound.
    /// </summary>
    /// <param name="page">The page the step runs in; null when the browser is gone.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the target first.</param>
    /// <param name="time">The clock of the bounds of the go-tos.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <param name="framing">The tab the open frames when the layer names a frame for the open
    /// it gave; null when the caller has no tabs.</param>
    /// <returns>The answer of the command.</returns>
    internal static async Task<Answer> RunOnPageClockedAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        TimeProvider time,
        CancellationToken cancellationToken,
        Framing? framing = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        OpenTarget target = await TargetOfAsync(page, profile, layer, args, cancellationToken).ConfigureAwait(false);
        return target.Answer
            ?? await GoAsync(target, profile, layer, new Going(Navigating: null, framing, Dialogs: null), time, cancellationToken)
                .ConfigureAwait(false);
    }

    // The target of an open: the answer when the open ends before its go-to (no target, no
    // page, a target the layer refuses, a text that names no URL), else the page, the address
    // and the open of the layer.
    private static async Task<OpenTarget> TargetOfAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(args);

        (string? text, bool asked) = ArgsOf(args);
        if (text is null)
        {
            return new OpenTarget(new Answer("open needs a URL", ExitCode.Usage));
        }

        // The shell of the site is asked for by the word of the open, or by the profile of the
        // site when the word is away.
        bool shell = asked || profile.OpenShell;

        if (page is null)
        {
            return new OpenTarget(Closed(profile, layer, text));
        }

        // The layer of the site is asked first: it owns the targets of its own site, and
        // a null answer means that the text is not one of them. A target the layer refuses
        // answers at once, and the page goes nowhere.
        (LayerOpen? open, Uri? url) = await TargetAsync(page, profile, layer, text, shell, cancellationToken)
            .ConfigureAwait(false);
        if (open?.Refusal is { } refusal)
        {
            return new OpenTarget(refusal);
        }

        if (url is null)
        {
            return new OpenTarget(new Answer("open needs an http or https URL", ExitCode.Usage));
        }

        string shown = open is not null ? ShownTarget(profile, text, url) : SiteAddress.Shown(url);
        return new OpenTarget(Answer: null, page, url, shown, open);
    }

    // The arguments of the open: whether the shell of the site is asked for (the shell word,
    // wherever it stands) and the target, the first word that is no shell word.
    private static (string? Target, bool Shell) ArgsOf(IReadOnlyList<string> args)
    {
        string? target = null;
        bool shell = false;
        for (int index = 0; index < args.Count; index++)
        {
            string word = args[index];
            if (string.Equals(word, ShellOption, StringComparison.Ordinal))
            {
                shell = true;
                continue;
            }

            target ??= word;
        }

        return (target, shell);
    }

    // What the go-to of an open does around its navigation: the call right before the page
    // goes, the tab it frames, and the native dialogs of the session, whose beforeunload of the
    // tab the navigation accepts (null without a session: the dialogs of the page are not
    // answered here).
    private readonly record struct Going(Action? Navigating, Framing? Framing, SessionDialogs? Dialogs);

    // The go-to of an open whose target is known, and its answer; the bounds of the go-tos run
    // on the clock given. A beforeunload the navigation raises on the tab is accepted, unless the
    // user armed an answer: a dismissal keeps the page, and the open says it was cancelled. The
    // leave of the tab lasts the navigation only, so no later dialog is answered by it.
    private static async Task<Answer> GoAsync(
        OpenTarget target,
        SiteProfile profile,
        ISiteLayer? layer,
        Going going,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        IPage page = target.Page!;
        Uri url = target.Url!;
        Framing? framing = going.Framing;
        going.Navigating?.Invoke();

        string before = page.Url;
        IResponse? response;
        DialogLeave? leave = framing is { Tab: { } tab } && going.Dialogs is { } dialogs ? dialogs.Leave(tab.Id) : null;
        try
        {
            // A site that has just started refuses its first connections for some seconds: a
            // navigation that failed so goes once more after a pause, and the failure of that
            // second one is the failure of the open (the rule the login probe shares). Each
            // failed try goes on once the error page of the browser committed: the error page
            // never interrupts the next navigation of the page. A try past _goBound is a timeout.
            response = await ErrorPageCommit.RetriedAsync(
                page,
                async () => await PageCall.ClockedAsync(page.GotoAsync(url.AbsoluteUri, GoOptions()), _goBound, time, cancellationToken).ConfigureAwait(false),
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The page did not come in time: the site may be slow, not gone (the
            // answer the login probe gives a navigation that timed out). Only the navigation's
            // own timeout is a site timeout; a read or an act that times out on a loaded page
            // keeps its timeout.
            return SiteAddress.TimedOut(url);
        }
        catch (PlaywrightException exception) when (IsNavigationFailure(exception))
        {
            if (leave is { Kept: true })
            {
                // The arm of the user dismissed the beforeunload: the browser cancelled the
                // navigation before it started, and the page is where it was and reads.
                return Cancelled;
            }

            return await FailedAsync(page, url, exception, profile, time, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            leave?.Dispose();
        }

        string? left = leave is { Left: true } ? "left unsaved changes on " + leave.Tab + " " + TabAnswers.Shown(before, profile) : null;
        return await OpenedAsync(page, response, profile, target.Shown!, target.Open, layer, framing, left, cancellationToken)
            .ConfigureAwait(false);
    }

    // The answer of an open whose navigation a dismissed beforeunload cancelled.
    private static Answer Cancelled => new("open cancelled: page kept (beforeunload dismissed)", ExitCode.CheckFalse);

    // The target of an open: the answer of an open that ends before its go-to, else what the
    // go-to needs.
    private readonly record struct OpenTarget(
        Answer? Answer,
        IPage? Page = null,
        Uri? Url = null,
        string? Shown = null,
        LayerOpen? Open = null);

    // The answer of an open without the browser: the target is only told apart. A text that
    // names no URL is a usage error; any other target waits for the browser.
    private static Answer Closed(SiteProfile profile, ISiteLayer? layer, string text)
    {
        return Target(profile, layer, text, out _) is null
            ? new Answer("open needs an http or https URL", ExitCode.Usage)
            : new Answer("browser closed: run the command again", ExitCode.Unavailable);
    }

    // The frame of the screen the layer named for the open it gave (a shell the open asked
    // for): the machinery of the frame command makes it the current frame of the tab, the way
    // the frame command makes one, waiting for the frame, its document and its access. Null
    // when the layer named none, or the caller has no tabs; a frame that did not come gives
    // the answer of its problem, and the tab keeps its main frame.
    private static async Task<(IFrame? Screen, Answer? Failure)> FramedAsync(
        Framing? framing,
        LayerOpen? open,
        ISiteLayer? layer,
        SiteProfile profile,
        CancellationToken cancellationToken)
    {
        if (framing?.Tab is not { } tab || open?.Frame is not { } name)
        {
            return (null, null);
        }

        Answer switched = await FrameCommand
            .SwitchAsync(framing.Tabs, tab, name, layer, profile, framing.Time, cancellationToken)
            .ConfigureAwait(false);
        return switched.Code is ExitCode.Ok ? (framing.Tabs.FrameOf(tab), null) : (null, switched);
    }

    // The answer of a page that loaded: what the site answered, the build of the page, the
    // tag of the layer, and the note of the layer after the line. The status stays right
    // after the address, where the reasons of a check read it. The layer holds the answer
    // until its page is ready. A frame the layer named for the open it gave is made the
    // current frame of the tab first, so the readiness and the build read the document of
    // that frame; a frame that did not come answers its problem in place of the note.
    private static async Task<Answer> OpenedAsync(
        IPage page,
        IResponse? response,
        SiteProfile profile,
        string shown,
        LayerOpen? open,
        ISiteLayer? layer,
        Framing? framing,
        string? left,
        CancellationToken cancellationToken)
    {
        string line = "opened " + NoTrailingSemicolon(shown);
        if (response?.Status is { } status && status >= 400)
        {
            line += " status=" + status.ToString(CultureInfo.InvariantCulture);
        }

        (IFrame? screen, Answer? unframed) = await FramedAsync(framing, open, layer, profile, cancellationToken)
            .ConfigureAwait(false);

        // The layer of the site holds the answer until its page has built itself: the next
        // command finds what the page shows once it is ready. The wait reads the frame the
        // open took, where the layer waits for the page it knows, never for the shell.
        Answer? notReady;
        if (layer is null || unframed is not null)
        {
            notReady = null;
        }
        else if (screen is { } frame)
        {
            notReady = await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            notReady = await layer.ReadyAsync(page, cancellationToken).ConfigureAwait(false);
        }

        line += await BuildAsync(page, screen, profile, layer, cancellationToken).ConfigureAwait(false);
        if (open?.Tag is { } tag)
        {
            line += " " + tag;
        }

        if (left is not null)
        {
            line += "; " + left;
        }

        if (unframed is { } frameAnswer)
        {
            // The page is where the open sent it, but the screen is not in the frame the
            // layer named: the answer says so, with the code of the frame.
            return new Answer(line + "; " + frameAnswer.Line, frameAnswer.Code);
        }

        if (!string.IsNullOrEmpty(open?.Note))
        {
            line += "; " + open.Note;
        }

        return notReady is null
            ? new Answer(line, ExitCode.Ok)
            : new Answer(line + "; " + notReady.Line, notReady.Code);
    }

    // The address as the answer line shows it: each ';' at its end is written as %3B, so the
    // address never ends with ';' and never runs into the "; " before a note, where the
    // readers of the answer would miss the status right after the address.
    private static string NoTrailingSemicolon(string shown)
    {
        string bare = shown.TrimEnd(';');
        return bare + string.Concat(Enumerable.Repeat("%3B", shown.Length - bare.Length));
    }

    // The options of a navigation of the open: the time the page may take, and the load.
    private static PageGotoOptions GoOptions()
    {
        return new PageGotoOptions
        {
            Timeout = (float)_timeout.TotalMilliseconds,
            WaitUntil = WaitUntilState.Load,
        };
    }

    // The build of the opened page as the answer shows it: the marker of the profile, else
    // the build the layer of the site knows (of the frame the open took when it took one);
    // empty when there is none.
    private static async Task<string> BuildAsync(
        IPage page,
        IFrame? screen,
        SiteProfile profile,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        // The open went through: a page that does not tell its build in time leaves the
        // build out of the answer, as a page that does not tell it at all.
        if (profile.Build?.Page is not null)
        {
            string? build;
            try
            {
                build = await BuildMarker
                    .ReadAsync(page, profile.Build.Page, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                build = null;
            }

            return " build=" + PageText.Quote(build);
        }

        if (layer is not null)
        {
            // The site does not say where its build is: the layer of the site knows the
            // build of the page it opened, of the frame the open took when it took one.
            string? build;
            try
            {
                build = screen is { } frame
                    ? await layer.BuildMarkerAsync(frame, cancellationToken).ConfigureAwait(false)
                    : await layer.BuildMarkerAsync(page, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                build = null;
            }

            if (build is not null)
            {
                return " build=" + PageText.Quote(build);
            }
        }

        return string.Empty;
    }

    // The answer of an open whose navigation failed: the site is not there, so the origin of
    // it is the answer, unless the page closed while it went again after an aborted open. An
    // aborted navigation is no missing site: the browser cancelled it, and the answer says so
    // with the URL the page is at.
    private static async Task<Answer> FailedAsync(
        IPage page,
        Uri url,
        PlaywrightException failure,
        SiteProfile profile,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!await StayAsync(page, failure, time, cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        return ErrorPageCommit.IsAborted(failure)
            ? new Answer("open aborted: " + AbortedReason + "; page at " + TabAnswers.Shown(page.Url, profile), ExitCode.CheckFalse)
            : SiteAddress.Unavailable(url);
    }

    // The reason an aborted open gives: the failure of the browser, never the rest of its
    // message (it holds the URL with its query).
    private const string AbortedReason = "net::ERR_ABORTED";

    // A navigation the browser aborted (a 204 answer, for one) leaves the page where it
    // was, but Playwright still waits for the document of that navigation: no new document
    // came and no failure of its request either. Every later wait for an element of the page
    // waits for it until its timeout, so an element that is there is not found. The page
    // goes again to its own URL with a GET (a reload would repeat the entry of the history,
    // and a page that came from a form would send the form again): the new document ends
    // the wait. A page of the web alone goes again (a blank page has nothing to find, and
    // an error page would go to the URL that failed); a load that fails leaves the page to
    // tell where it is (its error page committed first, as after any failed open). Returns
    // false when the page closed while it went again.
    private static async Task<bool> StayAsync(
        IPage page,
        PlaywrightException failure,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!ErrorPageCommit.IsAborted(failure)
            || page.IsClosed
            || !Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? at)
            || !IsHttp(at))
        {
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // The go-to waits its timeout and the margin of the driver at most, as the open does.
            _ = await ErrorPageCommit.SettledAsync(
                page,
                async () => await PageCall
                    .ClockedAsync(
                        page.GotoAsync(
                            at.AbsoluteUri,
                            new PageGotoOptions
                            {
                                Timeout = (float)_stayTimeout.TotalMilliseconds,
                                WaitUntil = WaitUntilState.Load,
                            }),
                        _stayTimeout + LoginCall.Margin,
                        time,
                        cancellationToken)
                    .ConfigureAwait(false),
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The page did not come back: the failed open says so, and the page tells
            // where it is; a page that closed meanwhile tells nothing.
            return !page.IsClosed;
        }

        return true;
    }

    /// <summary>
    /// The target of an open with the browser there, as <see cref="RunOnPageAsync"/> resolves
    /// it: the open of the layer first, then a URL of the site.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="text">The target.</param>
    /// <param name="shell">True when the shell of the site is asked for, by the open itself or
    /// by the profile of the site: a target the layer would open as the screen page alone is
    /// opened as the page the site shows its screens in.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The open of the layer (null when the layer does not own the target) and the URL
    /// to open (null for a refusal of the layer, and when the target names none).</returns>
    internal static async Task<(LayerOpen? Open, Uri? Url)> TargetAsync(
        IPage page,
        SiteProfile profile,
        ISiteLayer? layer,
        string text,
        bool shell,
        CancellationToken cancellationToken)
    {
        LayerOpen? open = layer is null
            ? null
            : await layer.OpenTargetAsync(page, profile, text, shell, cancellationToken).ConfigureAwait(false);
        return (open, open is null ? Resolve(profile, text) : open.Url);
    }

    /// <summary>
    /// The URL an open of the target goes to without the browser: the
    /// layer first, then a URL of the site.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="text">The target.</param>
    /// <param name="ofLayer">True when the layer owns the target (a screen of the layer).</param>
    /// <returns>The URL, or null when the target names none.</returns>
    internal static Uri? Target(SiteProfile profile, ISiteLayer? layer, string text, out bool ofLayer)
    {
        Uri? url = layer?.OpenUrl(profile, text);
        ofLayer = url is not null;
        return url ?? Resolve(profile, text);
    }

    // A target the layer owns as the answer shows it: never its query or fragment (they may
    // carry a token, SiteAddress.Shown). A name of the layer stays the name (SO301000); a URL
    // shows the way an open of a URL shows it, else as the URL the layer opened.
    private static string ShownTarget(SiteProfile profile, string text, Uri opened)
    {
        int cut = text.IndexOfAny(['?', '#']);
        string bare = cut < 0 ? text : text[..cut];
        if (bare.Length > 0 && !bare.Contains('/', StringComparison.Ordinal) && !bare.Contains(':', StringComparison.Ordinal)
            && !bare.Contains('\\', StringComparison.Ordinal) && !bare.Contains('@', StringComparison.Ordinal))
        {
            return bare;
        }

        return SiteAddress.Shown(Resolve(profile, text) ?? opened);
    }

    // The URL of the page: a path or a relative URL belongs to the base of the site, and
    // an absolute URL is an http or https URL.
    private static Uri? Resolve(SiteProfile profile, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? absolute) || !IsHttp(absolute))
            {
                return null;
            }

            return absolute;
        }

        if (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith('\\'))
        {
            // A path that starts with two slashes names the authority of another site.
            return null;
        }

        if (!Uri.TryCreate(profile.BaseUrl, text, out Uri? relative) || !IsHttp(relative))
        {
            return null;
        }

        return relative;
    }

    // Tells whether the URL is an http or https URL.
    private static bool IsHttp(Uri uri)
    {
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
    }
}
