using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The open command: it opens a page of the site and tells what the site answered
/// (decision 0002 B6).
/// </summary>
public sealed class OpenCommand : BrowserCommand
{
    // The time the page may take to come.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    // The pause before the one retry of a failed open: a site that just started refuses its first connections.
    private static readonly TimeSpan _retryPause = TimeSpan.FromSeconds(2);

    // The time the page may take to load again after an aborted open: a third of the open's.
    private static readonly TimeSpan _stayTimeout = _timeout / 3;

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

        return await RunOnPageAsync(
            session.Browser?.Page,
            profile,
            session.Context.Options.SiteLayer,
            args,
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the open command on a page without a session: the URL of the target, the goto
    /// and the answer line (decision 0002 B6, B11). The caller owes the probe of the login
    /// and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in; null when the browser is gone.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the target first.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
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
            return new Answer("open needs a URL", ExitCode.Usage);
        }

        // The layer of the site is asked first: it owns the targets of its own site, and
        // a null answer means that the text is not one of them.
        Uri? url = layer?.OpenUrl(profile, args[0]);
        string shown;
        string? note = url is null ? null : layer?.OpenNote(profile, args[0]);
        if (url is null)
        {
            url = Resolve(profile, args[0]);
            if (url is null)
            {
                return new Answer("open needs an http or https URL", ExitCode.Usage);
            }

            shown = SiteAddress.Shown(url);
        }
        else
        {
            shown = ShownTarget(profile, args[0], url);
        }

        if (page is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        return await OpenAsync(page, url, profile, shown, note, layer, cancellationToken).ConfigureAwait(false);
    }

    // Goes to the URL of the page and tells what the site answered; the note of the layer
    // follows the line of a page that loaded.
    private static async Task<Answer> OpenAsync(
        IPage page,
        Uri url,
        SiteProfile profile,
        string shown,
        string? note,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        IResponse? response;
        try
        {
            response = await GoAsync(page, url, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (PlaywrightException exception) when (IsNavigationFailure(exception))
        {
            return await FailedAsync(page, url, exception, cancellationToken).ConfigureAwait(false);
        }

        string line = "opened " + shown;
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
        if (!string.IsNullOrEmpty(note))
        {
            line += "; " + note;
        }

        return notReady is null
            ? new Answer(line, ExitCode.Ok)
            : new Answer(line + "; " + notReady.Line, notReady.Code);
    }

    // Goes to the URL of the page. A site that has just started refuses its first connections
    // for some seconds: a navigation that failed so goes once more after a pause, and the
    // failure of that second one is the failure of the open. An aborted navigation keeps its
    // own way, a timeout is no refused connection, and a page that closed has nothing to open.
    private static async Task<IResponse?> GoAsync(IPage page, Uri url, CancellationToken cancellationToken)
    {
        try
        {
            return await GoOnceAsync(page, url, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (PlaywrightException exception) when (IsNavigationFailure(exception)
            && !ErrorPageCommit.IsAborted(exception)
            && !page.IsClosed)
        {
            // The site did not answer the first try: the second one below tells.
        }

        await Task.Delay(_retryPause, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        return await GoOnceAsync(page, url, cancellationToken).ConfigureAwait(false);
    }

    // Goes to the URL of the page once. A failed navigation goes on once the error page of the
    // browser committed: the error page never interrupts the next navigation of the page.
    private static async Task<IResponse?> GoOnceAsync(IPage page, Uri url, CancellationToken cancellationToken)
    {
        return await ErrorPageCommit.SettledAsync(
            page,
            async () => await page.GotoAsync(
                url.AbsoluteUri,
                new PageGotoOptions
                {
                    Timeout = (float)_timeout.TotalMilliseconds,
                    WaitUntil = WaitUntilState.Load,
                })
                .ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
    }

    // The build of the opened page as the answer shows it: the marker of the profile, else
    // the build the layer of the site knows; empty when there is none.
    private static async Task<string> BuildAsync(
        IPage page,
        SiteProfile profile,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        if (profile.Build?.Page is not null)
        {
            string? build = await BuildMarker
                .ReadAsync(page, profile.Build.Page)
                .ConfigureAwait(false);
            return " build=" + PageText.Quote(build);
        }

        if (layer is not null)
        {
            // The site does not say where its build is: the layer of the site knows the
            // build of the page it opened.
            string? build = await layer
                .BuildMarkerAsync(page, cancellationToken)
                .ConfigureAwait(false);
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
        CancellationToken cancellationToken)
    {
        if (!await StayAsync(page, failure, cancellationToken).ConfigureAwait(false))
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
    private static async Task<bool> StayAsync(IPage page, PlaywrightException failure, CancellationToken cancellationToken)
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
            _ = await ErrorPageCommit.SettledAsync(
                page,
                async () => await page.GotoAsync(
                    at.AbsoluteUri,
                    new PageGotoOptions
                    {
                        Timeout = (float)_stayTimeout.TotalMilliseconds,
                        WaitUntil = WaitUntilState.Load,
                    })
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
    /// The URL an open of the target goes to, as <see cref="RunOnPageAsync"/> resolves it: the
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
