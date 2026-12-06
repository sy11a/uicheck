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

    /// <summary>
    /// Starts the open command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public OpenCommand(IHostBrowser host)
        : base(host)
    {
    }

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
        return await RunOnPageAsync(
            session.Page,
            profile,
            session.Context.Options.SiteLayer,
            args,
            cancellationToken,
            top)
            .ConfigureAwait(false);
    }

    // An open starts the current tab at the main frame of its page, before the page goes: no
    // event of the page sets the frame, so after the open the tab is at its top whatever the
    // order of the events. The references of the last find or tree in the frame it left name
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
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken,
        Action? navigating = null)
    {
        OpenTarget target = await TargetOfAsync(page, profile, layer, args, cancellationToken).ConfigureAwait(false);
        return target.Answer
            ?? await GoAsync(target, profile, layer, navigating, TimeProvider.System, cancellationToken).ConfigureAwait(false);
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
    /// <returns>The answer of the command.</returns>
    internal static async Task<Answer> RunOnPageClockedAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        OpenTarget target = await TargetOfAsync(page, profile, layer, args, cancellationToken).ConfigureAwait(false);
        return target.Answer
            ?? await GoAsync(target, profile, layer, navigating: null, time, cancellationToken).ConfigureAwait(false);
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

        if (args.Count is 0)
        {
            return new OpenTarget(new Answer("open needs a URL", ExitCode.Usage));
        }

        if (page is null)
        {
            return new OpenTarget(Closed(profile, layer, args[0]));
        }

        // The layer of the site is asked first: it owns the targets of its own site, and
        // a null answer means that the text is not one of them. A target the layer refuses
        // answers at once, and the page goes nowhere.
        (LayerOpen? open, Uri? url) = await TargetAsync(page, profile, layer, args[0], cancellationToken)
            .ConfigureAwait(false);
        if (open?.Refusal is { } refusal)
        {
            return new OpenTarget(refusal);
        }

        if (url is null)
        {
            return new OpenTarget(new Answer("open needs an http or https URL", ExitCode.Usage));
        }

        string shown = open is not null ? ShownTarget(profile, args[0], url) : SiteAddress.Shown(url);
        return new OpenTarget(Answer: null, page, url, shown, open);
    }

    // The go-to of an open whose target is known, and its answer; the bounds of the go-tos run
    // on the clock given.
    private static async Task<Answer> GoAsync(
        OpenTarget target,
        SiteProfile profile,
        ISiteLayer? layer,
        Action? navigating,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        IPage page = target.Page!;
        Uri url = target.Url!;
        navigating?.Invoke();

        IResponse? response;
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
            return await FailedAsync(page, url, exception, time, cancellationToken).ConfigureAwait(false);
        }

        return await OpenedAsync(page, response, profile, target.Shown!, target.Open, layer, cancellationToken)
            .ConfigureAwait(false);
    }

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

    // The answer of a page that loaded: what the site answered, the build of the page, the
    // tag of the layer, and the note of the layer after the line. The status stays right
    // after the address, where the reasons of a check read it. The layer holds the answer
    // until its page is ready.
    private static async Task<Answer> OpenedAsync(
        IPage page,
        IResponse? response,
        SiteProfile profile,
        string shown,
        LayerOpen? open,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        string line = "opened " + NoTrailingSemicolon(shown);
        if (response?.Status is { } status && status >= 400)
        {
            line += " status=" + status.ToString(CultureInfo.InvariantCulture);
        }

        // The layer of the site holds the answer until its page has built itself: the next
        // command finds what the page shows once it is ready.
        Answer? notReady = layer is null
            ? null
            : await layer.ReadyAsync(page, cancellationToken).ConfigureAwait(false);

        line += await BuildAsync(page, profile, layer, cancellationToken).ConfigureAwait(false);
        if (open?.Tag is { } tag)
        {
            line += " " + tag;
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
    // the build the layer of the site knows; empty when there is none.
    private static async Task<string> BuildAsync(
        IPage page,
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
            // build of the page it opened.
            string? build;
            try
            {
                build = await layer
                    .BuildMarkerAsync(page, cancellationToken)
                    .ConfigureAwait(false);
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
    // it is the answer, unless the page closed while it went again after an aborted open.
    private static async Task<Answer> FailedAsync(
        IPage page,
        Uri url,
        PlaywrightException failure,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!await StayAsync(page, failure, time, cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        return SiteAddress.Unavailable(url);
    }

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
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The open of the layer (null when the layer does not own the target) and the URL
    /// to open (null for a refusal of the layer, and when the target names none).</returns>
    internal static async Task<(LayerOpen? Open, Uri? Url)> TargetAsync(
        IPage page,
        SiteProfile profile,
        ISiteLayer? layer,
        string text,
        CancellationToken cancellationToken)
    {
        LayerOpen? open = layer is null
            ? null
            : await layer.OpenTargetAsync(page, profile, text, cancellationToken).ConfigureAwait(false);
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
