using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// A command of the browser: it checks the profile, opens the page of the session, asks
/// the probe of the login whether the login is alive, and runs the command in the page
/// (decision 0002 B4, B6).
/// </summary>
public abstract class BrowserCommand : IHostCommand, IJournaledCommand
{
    // The time the probe of the login waits for its element.
    private static readonly TimeSpan _probeTimeout = TimeSpan.FromSeconds(10);

    // The time after which the probe of the login runs again.
    private static readonly TimeSpan _probeAge = TimeSpan.FromMinutes(5);

    private readonly IHostBrowser _host;

    /// <summary>
    /// Starts a command of the browser.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    protected BrowserCommand(IHostBrowser host) => _host = host;

    // What comes back before the command runs: nothing, the context and the page of the
    // session alone in the browser that is there, or the browser of the host itself.
    private enum Restart
    {
        None,
        Page,
        Browser,
    }

    /// <summary>
    /// The name of the command: the client names it.
    /// </summary>
    public abstract string Name { get; }

    /// <inheritdoc/>
    public string JournalName => Name;

    /// <summary>
    /// The time a page may take to come back on a new context: after a restart, and after
    /// the clear of the cache.
    /// </summary>
    internal static TimeSpan ReopenTimeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The time the queue waits for the old context of a session to close: after a restart,
    /// and in the swap of the clear of the cache. The close holds the one queue of the host,
    /// so it stays below the default busy wait of the host (5 seconds): with that default, a
    /// close that hangs never by itself makes a command of another session that waits for its
    /// turn answer busy.
    /// </summary>
    internal static TimeSpan CloseTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Tells whether the command reads the page as it is, without going anywhere: its next
    /// answer after a reopen that left the page elsewhere says so in front of it.
    /// </summary>
    protected virtual bool ReadsPage => false;

    /// <summary>
    /// Tells whether the command, with these arguments, reads the page as it is: the
    /// <see cref="ReadsPage"/> of the command unless the arguments decide it.
    /// </summary>
    /// <param name="args">The arguments of the command.</param>
    /// <returns>True when the command reads the page.</returns>
    protected virtual bool ReadsPageWith(IReadOnlyList<string> args) => ReadsPage;

    /// <inheritdoc/>
    public async Task<Answer> RunAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        HostContext context = session.Context;
        SiteProfile? profile = context.Options.Profile;
        if (profile is null)
        {
            // The site has no profile: the browser of the site is not known. This is setup, not
            // arguments: the agent cannot fix it, the operator adds the site to sites.json (exit 3).
            return new Answer(
                "no profile for site " + context.Site + ": add it to sites.json",
                ExitCode.Unavailable);
        }

        if (Refuse(args) is { } usage)
        {
            // The arguments are wrong: no browser comes up, and no page is touched.
            return usage;
        }

        try
        {
            return await RunCoreAsync(session, profile, args, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // No failure of the browser reaches the client as it is: the launch, the
            // restart, the page and the probe of the login are under the same map as the
            // command in the page.
            return Failure(exception, session);
        }
    }

    // The command of the browser: the browser of the host comes up, the page of the
    // session comes up, the probe of the login runs and the command runs in the page.
    private async Task<Answer> RunCoreAsync(
        HostSession session,
        SiteProfile profile,
        string[] args,
        CancellationToken cancellationToken)
    {
        // The browser of the host and the page of the session: a browser that died starts
        // the browser again, once; a page that died, or a context of a browser that was
        // launched again since, gets a new context in the browser that is there, and the
        // other sessions are not touched.
        int seen = _host.Generation;
        Restart restart = NeedsRestart(session);
        int generation = Before(session, restart);
        if (restart is Restart.Browser && !await _host.RestartAsync(seen, cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser not started", ExitCode.Unavailable);
        }

        bool restarted = restart is not Restart.None;
        (ISessionBrowser? Browser, Answer? Refusal) opened = await OpenAsync(session, profile, restarted, cancellationToken)
            .ConfigureAwait(false);
        if (opened.Refusal is not null)
        {
            // The page of the session may not come: the refusal of the browser is the
            // answer of the caller.
            return opened.Refusal;
        }

        ISessionBrowser browser = opened.Browser!;
        string? what = What(restart, generation, browser);
        string? reopened = null;
        if (restarted)
        {
            reopened = await RestartAsync(session, browser, profile, cancellationToken).ConfigureAwait(false);
            if (reopened is null)
            {
                return new Answer("browser closed: run the command again", ExitCode.Unavailable);
            }
        }

        try
        {
            Answer? probe = await ProbeAsync(session, browser, profile, restarted, cancellationToken)
                .ConfigureAwait(false);
            if (probe is not null)
            {
                return Finish(session, args, what, reopened, probe);
            }

            Answer answer = await RunInPageAsync(session, args, cancellationToken).ConfigureAwait(false);
            return Finish(session, args, what, reopened, answer);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The page of the session and the probe of the login fail: the answer names
            // the failure, and the marks of the session are gone when it restarted.
            Answer failure = await InPageFailureAsync(exception, session, cancellationToken).ConfigureAwait(false);
            return Finish(session, args, what, reopened, failure);
        }
    }

    // The answer of a failure in the page. A failure that tells no reason (a timeout, or a
    // failure that is not a missing browser or a closed page) asks the browser of the host,
    // once, whether its driver still answers: a dead driver goes, and the page of the
    // session with it.
    private async Task<Answer> InPageFailureAsync(
        Exception exception,
        HostSession session,
        CancellationToken cancellationToken)
    {
        bool explained = exception is not TimeoutException
            && (SiteLogin.IsBrowserMissing(exception)
                || IsClosed(exception, session)
                || SelectorError.IsInvalidSelector(exception));
        if (explained || await _host.CheckDriverAsync(cancellationToken).ConfigureAwait(false))
        {
            return Failure(exception, session);
        }

        session.Browser?.MarkDead();
        return new Answer("browser closed: run the command again", ExitCode.Unavailable);
    }

    /// <inheritdoc/>
    public Task<Answer> RunAsync(
        HostSession session,
        ReadOnlySpan<string> args,
        CancellationToken cancellationToken) =>
        RunAsync(session, args.ToArray(), cancellationToken);

    /// <summary>
    /// Refuses the arguments of the command before the browser comes up: the usage line
    /// of a command whose arguments are wrong whatever the page shows.
    /// </summary>
    /// <param name="args">The arguments of the command.</param>
    /// <returns>Null when the command runs; the answer of the caller otherwise.</returns>
    protected virtual Answer? Refuse(ReadOnlySpan<string> args) => null;

    /// <summary>
    /// Runs the command in the page of the session.
    /// </summary>
    /// <param name="session">The session the command runs in: its browser holds the page.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    protected abstract Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken);

    /// <summary>
    /// Runs the command in the page of the session.
    /// </summary>
    /// <param name="session">The session the command runs in: its browser holds the page.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    protected Task<Answer> RunInPageAsync(
        HostSession session,
        ReadOnlySpan<string> args,
        CancellationToken cancellationToken) =>
        RunInPageAsync(session, args.ToArray(), cancellationToken);

    // Tells what is gone: the browser of the host (the process disconnected or crashed; the
    // browser that never came up is not a crash), or the page of the session alone (its page
    // or its context closed or crashed, or its context went with a browser that was launched
    // again since). The first session that finds the browser gone restarts it; the others
    // find the new browser alive and take a context of their own in it.
    private Restart NeedsRestart(HostSession session)
    {
        if (_host.Generation > 0 && !_host.IsAlive)
        {
            return Restart.Browser;
        }

        // A browser that never had a context (generation 0) has no page to restart, dead or
        // not: the open gives it its first page.
        if (session.Browser is { } browser
            && ((browser.IsDead && browser.Generation is not 0)
                || (browser.Context is not null && browser.Generation != _host.Generation)))
        {
            return Restart.Page;
        }

        return Restart.None;
    }

    // The generation of the context of the session before the restart. A restart whose
    // answer did not say yet what came back keeps the generation from before it: a reopen
    // that failed after a restart of the browser still answers that the browser restarted.
    private static int Before(HostSession session, Restart restart)
    {
        int generation = session.RestartedFrom ?? session.Browser?.Generation ?? 0;
        if (restart is not Restart.None)
        {
            session.RestartedFrom = generation;
        }

        return generation;
    }

    // What the answer says restarted, once the page is open: the browser, when it restarted
    // for this session, since the context of the session was made, or inside the open; the
    // page, when it alone came back.
    private static string? What(Restart restart, int generation, ISessionBrowser browser)
    {
        return restart switch
        {
            Restart.None => null,
            Restart.Page when generation is 0 || browser.Generation == generation => "page",
            _ => "browser",
        };
    }

    // Makes the page of the session: a session that has none gets one, and a session
    // whose page died gets a new one. The old context of the session is closed quietly,
    // until a short deadline or the token stops the wait. The refusal of the browser is the answer of the
    // caller when the page may not come.
    private async Task<(ISessionBrowser? Browser, Answer? Refusal)> OpenAsync(
        HostSession session,
        SiteProfile profile,
        bool restarted,
        CancellationToken cancellationToken)
    {
        ISessionBrowser browser = session.Browser ?? new SessionBrowser(session, _host);
        session.Browser = browser;

        if (!restarted && browser.Context is not null)
        {
            return (browser, null);
        }

        if (browser is SessionBrowser old)
        {
            // The close holds the queue of the host: it is waited for a short time only, and
            // goes on alone after it.
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(CloseTimeout);
            await old.CloseAsync(deadline.Token).ConfigureAwait(false);
        }
        else
        {
            browser.Dispose();
        }

        // The session keeps its old browser, dead, until the new one is open: an open that
        // refuses, fails or is cancelled leaves the restart to the next command.
        browser.MarkDead();
        SessionBrowser? fresh = new(session, _host);
        try
        {
            Answer? refusal = await fresh
                .OpenAsync(profile, session.Context.Paths, cancellationToken)
                .ConfigureAwait(false);
            if (refusal is not null)
            {
                return (null, refusal);
            }

            session.Browser = fresh;
            ISessionBrowser opened = fresh;
            fresh = null;
            return (opened, null);
        }
        finally
        {
            // A new browser whose page did not come leaves nothing behind.
            fresh?.Dispose();
        }
    }

    // The restart of a session: the marks are gone, and the page comes back where it
    // was. The shown URL of the page is the answer when the page is there again.
    private static async Task<string?> RestartAsync(
        HostSession session,
        ISessionBrowser browser,
        SiteProfile profile,
        CancellationToken cancellationToken)
    {
        session.ClearMarks();
        session.ResetRefs();
        browser.Reset();

        Uri last = session.LastUrl ?? profile.BaseUrl;
        bool opened = await browser
            .ReopenAsync(last, ReopenTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!opened)
        {
            return null;
        }

        // The page is where it was: no reopen is missing any more.
        session.NotReopened = null;
        return Reopened(last, profile);
    }

    /// <summary>
    /// The URL of a page that comes back, as the answer shows it. The URL of the page is
    /// text of the page: it shows the path only, and the path is quoted when it holds a
    /// character that may not reach an answer. The origin is shown as it is only when it is
    /// the origin of the site: the page may have gone somewhere else, and that host is text
    /// of the page.
    /// </summary>
    /// <param name="url">The URL the page comes back to.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>The shown origin and path.</returns>
    internal static string Reopened(Uri url, SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(profile);

        string origin = SiteAddress.Origin(url);
        string shown = SiteOrigin.Same(url, profile.BaseUrl)
            ? origin
            : PageText.Quote(origin);
        return shown + PageText.Path(url.AbsolutePath);
    }

    // The login of the site: the probe runs before the first command of a session,
    // after a restart and when the last probe is old.
    private static async Task<Answer?> ProbeAsync(
        HostSession session,
        ISessionBrowser browser,
        SiteProfile profile,
        bool restarted,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = session.Context.Time.GetUtcNow();
        if (!restarted && !session.NeedsProbe(now, _probeAge))
        {
            return null;
        }

        Answer? expired = await LoginProbe
            .CheckAsync(browser.Context!, profile, _probeTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (expired is not null)
        {
            return expired;
        }

        session.NoteProbe(now);
        return null;
    }

    // The answer of the command: the restart of the browser, or of the page of the session
    // alone, says in front of it that the page came back and that the marks are gone. Once it
    // said so, no restart is pending for the session. A command that reads the page after a
    // reopen that left the page elsewhere says so in front of it, once, the same way; a page
    // that reached the missed URL since (a navigation that went on after its wait) has
    // nothing to say.
    private Answer Finish(HostSession session, string[] args, string? restarted, string? reopened, Answer answer)
    {
        if (session.NotReopened is { } reached && IsAt(session, reached))
        {
            session.NotReopened = null;
        }

        if (ReadsPageWith(args) && session.NotReopened is { } missed)
        {
            session.NotReopened = null;
            answer = new Answer("page not reopened: " + missed + "; " + answer.Line, answer.Code);
        }

        if (restarted is null)
        {
            return answer;
        }

        session.RestartedFrom = null;
        return new Answer(
            restarted + " restarted: reopened " + reopened + ", marks lost; " + answer.Line,
            answer.Code);
    }

    // Tells whether the page of the session is, as it is now (no navigation), on the origin
    // and the path of the missed reopen: both are compared in the form the mark shows.
    private static bool IsAt(HostSession session, string missed)
    {
        return session.Browser?.Page is { IsClosed: false } page
            && session.Context.Options.Profile is { } profile
            && Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url)
            && string.Equals(Reopened(url, profile), missed, StringComparison.Ordinal);
    }

    /// <summary>
    /// The answer of a failure of the browser: the text of the failure never reaches an
    /// answer.
    /// </summary>
    /// <param name="exception">The failure of the browser.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <returns>The answer of the caller.</returns>
    private Answer Failure(Exception exception, HostSession session)
    {
        if (exception is TimeoutException)
        {
            return new Answer("timeout: " + Name, ExitCode.Timeout);
        }

        if (SiteLogin.IsBrowserMissing(exception))
        {
            // The browser of Playwright is not there: the operator installs it.
            return new Answer("browser not installed", ExitCode.Unavailable);
        }

        if (IsClosed(exception, session))
        {
            // The page is gone in the middle of the command: the next command starts it
            // again.
            session.Browser?.MarkDead();
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        if (SelectorError.IsInvalidSelector(exception))
        {
            // The browser refused a selector of the command: the arguments are wrong, the
            // site is fine (issue #138). The text of the failure stays out of the answer.
            return new Answer("bad selector: " + Name, ExitCode.Usage);
        }

        // A site that is not there is answered at the navigation call itself: here the
        // failure may come from any call, and its message decides nothing but the refused
        // selector above.
        return new Answer("command failed: " + Name, ExitCode.Unavailable);
    }

    /// <summary>
    /// Tells whether the page of the session is gone under a failure of the browser: the
    /// state of the page alone decides, the page of the session that is closed, crashed or
    /// marked dead. The words of the message never decide: the message may carry text of the
    /// page. (The failure type of Playwright for a closed target is not public.)
    /// </summary>
    /// <param name="exception">The failure of the browser.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <returns>True when the page or the context is closed or crashed.</returns>
    internal static bool IsClosed(Exception exception, HostSession session)
    {
        if (exception is not PlaywrightException)
        {
            return false;
        }

        return session.Browser?.IsDead is true;
    }

    /// <summary>
    /// Tells whether the browser says that the site is not there. Only the failure of a
    /// navigation call itself (the go-to or the reload of a page) is read so, at the place of
    /// that call: the failure of any other call may carry text of the page in its message.
    /// </summary>
    /// <param name="exception">The failure of the navigation call.</param>
    /// <returns>True when the navigation failed.</returns>
    internal static bool IsNavigationFailure(Exception exception)
    {
        if (exception is not PlaywrightException)
        {
            return false;
        }

        string message = exception.Message;
        return message.Contains("net::ERR_", StringComparison.OrdinalIgnoreCase)
            || message.Contains("NS_ERROR_", StringComparison.OrdinalIgnoreCase);
    }
}
