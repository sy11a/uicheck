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

    // The time a page may take to come back after a restart.
    private static readonly TimeSpan _reopenTimeout = TimeSpan.FromSeconds(30);

    private readonly IHostBrowser _host;

    /// <summary>
    /// Starts a command of the browser.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    protected BrowserCommand(IHostBrowser host) => _host = host;

    /// <summary>
    /// The name of the command: the client names it.
    /// </summary>
    public abstract string Name { get; }

    /// <inheritdoc/>
    public string JournalName => Name;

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
            // The site has no profile: the browser of the site is not known.
            return new Answer(
                "no profile for site " + context.Site + ": add it to sites.json",
                ExitCode.Usage);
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
        // The browser of the host and the page of the session: a browser that died or a
        // page that died starts the browser again.
        bool restarted = NeedsRestart(session);
        if (restarted && !await _host.RestartAsync(cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser not started", ExitCode.Unavailable);
        }

        (ISessionBrowser? Browser, Answer? Refusal) opened = await OpenAsync(session, profile, restarted, cancellationToken)
            .ConfigureAwait(false);
        if (opened.Refusal is not null)
        {
            // The page of the session may not come: the refusal of the browser is the
            // answer of the caller.
            return opened.Refusal;
        }

        ISessionBrowser browser = opened.Browser!;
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
                return Finish(restarted, reopened, probe);
            }

            Answer answer = await RunInPageAsync(session, args, cancellationToken).ConfigureAwait(false);
            return Finish(restarted, reopened, answer);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The page of the session and the probe of the login fail: the answer names
            // the failure, and the marks of the session are gone when it restarted.
            return Finish(restarted, reopened, Failure(exception, session));
        }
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

    // Tells whether the browser of the host or the page of the session is gone: the
    // browser that never came up is not a crash.
    private bool NeedsRestart(HostSession session)
    {
        if (session.Browser is { } browser && browser.IsDead)
        {
            return true;
        }

        return _host.Generation > 0 && !_host.IsAlive;
    }

    // Makes the page of the session: a session that has none gets one, and a session
    // whose page died gets a new one. The refusal of the browser is the answer of the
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

        browser.Dispose();
        browser = new SessionBrowser(session, _host);
        session.Browser = browser;

        Answer? refusal = await browser
            .OpenAsync(profile, session.Context.Paths, cancellationToken)
            .ConfigureAwait(false);
        return refusal is null ? (browser, null) : (null, refusal);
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
            .ReopenAsync(last, _reopenTimeout, cancellationToken)
            .ConfigureAwait(false);

        // The URL of the page is text of the page: it shows the path only, and the path
        // is quoted when it holds a character that may not reach an answer. The origin is
        // shown as it is only when it is the origin of the site: the page may have gone
        // somewhere else, and that host is text of the page.
        string origin = SiteAddress.Origin(last);
        string shown = origin == SiteAddress.Origin(profile.BaseUrl)
            ? origin
            : PageText.Quote(origin);
        return opened ? shown + PageText.Path(last.AbsolutePath) : null;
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

    // The answer of the command: the restart of the browser says in front of it that the
    // page came back and that the marks are gone.
    private static Answer Finish(bool restarted, string? reopened, Answer answer)
    {
        if (!restarted)
        {
            return answer;
        }

        return new Answer(
            "browser restarted: reopened " + reopened + ", marks lost; " + answer.Line,
            answer.Code);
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

        if (IsClosed(exception))
        {
            // The page is gone in the middle of the command: the next command starts it
            // again.
            session.Browser?.MarkDead();
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        if (IsNavigationFailure(exception))
        {
            Uri url = session.LastUrl ?? session.Context.Options.Profile!.BaseUrl;
            return SiteAddress.Unavailable(url);
        }

        return new Answer("command failed: " + Name, ExitCode.Unavailable);
    }

    /// <summary>
    /// Tells whether the browser says that it is closed.
    /// </summary>
    /// <param name="exception">The failure of the browser.</param>
    /// <returns>True when the page or the context is closed or crashed.</returns>
    internal static bool IsClosed(Exception exception)
    {
        string message = exception.Message;
        return message.Contains("closed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("crashed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Target closed", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tells whether the browser says that the site is not there.
    /// </summary>
    /// <param name="exception">The failure of the browser.</param>
    /// <returns>True when the navigation failed.</returns>
    internal static bool IsNavigationFailure(Exception exception)
    {
        string message = exception.Message;
        return message.Contains("net::ERR_", StringComparison.OrdinalIgnoreCase)
            || message.Contains("NS_ERROR_", StringComparison.OrdinalIgnoreCase);
    }
}
