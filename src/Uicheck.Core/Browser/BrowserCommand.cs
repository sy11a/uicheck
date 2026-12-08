using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// A command of the browser: it checks the profile, opens the page of the session, asks
/// the probe of the login whether the login is alive, and runs the command in the page.
/// </summary>
public abstract class BrowserCommand : IHostCommand, IJournaledCommand
{
    // The time the probe of the login waits for its element.
    private static readonly TimeSpan _probeTimeout = TimeSpan.FromSeconds(10);

    // The time after which the probe of the login runs again.
    private static readonly TimeSpan _probeAge = TimeSpan.FromMinutes(5);

    // The frame the running command addressed, for the flow of that command alone: the
    // commands of several sessions run at once. Null for a command that addressed none.
    private static readonly AsyncLocal<StrongBox<IFrame?>?> _addressed = new();

    // The work the running command left for its settled answer, for the flow of that command
    // alone. Null for a command that left none, and once the answer is settled.
    private static readonly AsyncLocal<StrongBox<Action<Answer>?>?> _settled = new();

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

    /// <summary>
    /// Tells whether the command works on the current tab: while the current tab is gone and
    /// other tabs are open, it answers that the tab closed and runs nothing. The commands of
    /// the tabs themselves do not.
    /// </summary>
    protected virtual bool NeedsCurrentTab => true;

    /// <summary>
    /// Tells whether the command is a gesture that may open a page (a click, a key): its answer
    /// waits a moment for such a page, so the page is named by the answer of its gesture.
    /// </summary>
    protected virtual bool OpensPages => false;

    /// <summary>
    /// Tells whether the answer of the command is data of the tab it ran on (a read, an open):
    /// when that tab went while the command ran, the answer is the closed tab's, never a result
    /// of no tab or of another tab. A write (a click, a key, a value) keeps its own answer: it
    /// says what it did, and the next answer says that the tab closed.
    /// </summary>
    protected virtual bool ReadsTab => true;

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
            return Failure(exception, session, addressed: null);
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

        Answer answer = await AnswerAsync(session, browser, profile, args, restarted, cancellationToken)
            .ConfigureAwait(false);

        // The tabs that came and went and the native dialogs that came since the last answer
        // close the answer, once.
        return await TabAnswers
            .WithNotesAsync(session, Finish(session, args, what, reopened, answer), OpensPages, Name, cancellationToken)
            .ConfigureAwait(false);
    }

    // The answer of the command once its page is there: the probe of the login, the answer of a
    // current tab that went, or the command in the page. The page of the session and the probe
    // of the login fail: the answer names the failure.
    private async Task<Answer> AnswerAsync(
        HostSession session,
        ISessionBrowser browser,
        SiteProfile profile,
        string[] args,
        bool restarted,
        CancellationToken cancellationToken)
    {
        StrongBox<IFrame?> addressed = new();
        _addressed.Value = addressed;
        StrongBox<Action<Answer>?> settled = new();
        _settled.Value = settled;
        try
        {
            Answer? probe = await ProbeAsync(session, browser, profile, restarted, cancellationToken)
                .ConfigureAwait(false);
            if (probe is not null)
            {
                return probe;
            }

            // The tab the command starts on, taken once with the check that it is there: a command
            // never runs on no tab, and a read whose tab went meanwhile has no result.
            Tab? start = null;
            if (NeedsCurrentTab && TabAnswers.Start(browser, out start) is { } closed)
            {
                return closed;
            }

            Answer answer = await RunInPageAsync(session, args, cancellationToken).ConfigureAwait(false);
            Answer final = TabAnswers.AfterRead(session, browser, ReadsTab ? start : null) ?? answer;
            settled.Value?.Invoke(final);
            return final;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return await InPageFailureAsync(exception, session, addressed.Value, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // What the work left goes with the answer: nothing keeps it after the command.
            settled.Value = null;
        }
    }

    // The answer of a failure in the page. A failure that tells no reason (a timeout, or a
    // failure that is not a missing browser or a closed page) asks the browser of the host,
    // once, whether its driver still answers: a dead driver goes, and the page of the
    // session with it.
    private async Task<Answer> InPageFailureAsync(
        Exception exception,
        HostSession session,
        IFrame? addressed,
        CancellationToken cancellationToken)
    {
        bool explained = exception is not TimeoutException
            && (exception is FrameCheckException or LayerRefusedException
                || SiteLogin.IsBrowserMissing(exception)
                || TabClosed(exception, session) is not null
                || IsClosed(exception, session)
                || FrameGone(exception, session, addressed)
                || SelectorError.IsInvalidSelector(exception));
        if (explained || await _host.CheckDriverAsync(cancellationToken).ConfigureAwait(false))
        {
            return Failure(exception, session, addressed);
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

        // The close holds the queue of the host: it is waited for a short time only, and
        // goes on alone after it. The tabs of the old browser other than the one reopened are
        // lost: the next answer says so.
        int lost = restarted ? Lost(browser) : 0;
        await browser.CloseAsync(cancellationToken).ConfigureAwait(false);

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
            fresh.Tabs.NoteLost(lost);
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

    /// <summary>
    /// The tabs a browser that replaces this one loses: every open tab, and every tab that went
    /// with no answer saying so, but the one the new browser reopens.
    /// </summary>
    /// <param name="browser">The browser that is replaced.</param>
    /// <returns>The number of the tabs lost.</returns>
    internal static int Lost(ISessionBrowser browser) =>
        browser is SessionBrowser { Tabs: { } tabs } ? Math.Max(tabs.Unsettled - 1, 0) : 0;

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

        // The arm of the next native dialog is gone after a restart, of the page or of the
        // browser: it was set for the pages that are gone. The dialogs that came are still said.
        session.Dialogs.Disarm();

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

        // The page of the probe is the core's own: it is claimed in the window of its making,
        // and never becomes a tab; nor does a page it opens, which is closed as it comes. A page
        // whose making the probe stopped waiting for is let go when it comes: the window of its
        // making goes with it. A page whose close the probe gave up stays claimed, never a tab,
        // until it closes: then its claim goes. Without tabs the probe closes such a page itself.
        TabMaking? window = (browser as SessionBrowser)?.Tabs.BeginMaking();
        Action<Task<IPage>>? abandoned = null;
        if (window is { } open)
        {
            abandoned = making =>
            {
                open.LetGo(making);
                window = null;
            };
        }

        Answer? expired;
        try
        {
            expired = await LoginProbe
                .CheckAsync(
                    browser.Context!,
                    profile,
                    _probeTimeout,
                    page => window?.ClaimWithPopups(page),
                    abandoned,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            window?.Dispose();
        }

        if (expired is not null)
        {
            // A lost login whose file of the state holds other text than the session recorded answers the
            // renewed login; every other answer of the probe stands.
            StorageStateUse use = StorageState.TryOpenForUse(session.Context.Paths);
            return LoginProbe.RenewedOrProbe(expired, use, session.StateText);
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
        return session.Page is { IsClosed: false } page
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
    /// <param name="addressed">The frame the command addressed; null when it addressed none.</param>
    /// <returns>The answer of the caller.</returns>
    private Answer Failure(Exception exception, HostSession session, IFrame? addressed)
    {
        if (exception is LayerRefusedException refused)
        {
            // The layer refused the command: the one line of its refusal is the answer of the
            // caller (exit 2), as a file of the sites that does not load refuses every command.
            return new Answer(refused.Message, ExitCode.Usage);
        }

        if (exception is TimeoutException)
        {
            return new Answer("timeout: " + Name, ExitCode.Timeout);
        }

        if (exception is FrameCheckException)
        {
            // The driver of the host has no engine for the check of a frame: no frame can be
            // read, and a command again would not change it. The text of the failure stays out
            // of the answer.
            return new Answer("command failed: " + Name, ExitCode.Unavailable);
        }

        if (SiteLogin.IsBrowserMissing(exception))
        {
            // The browser of Playwright is not there: the operator installs it.
            return new Answer("browser not installed", ExitCode.Unavailable);
        }

        if (TabClosed(exception, session) is { } closed)
        {
            // The current tab went in the middle of the command while other tabs stay open:
            // the session goes on with them, and no other tab is read in its place.
            return closed;
        }

        if (IsClosed(exception, session))
        {
            // The page is gone in the middle of the command: the next command starts it
            // again.
            session.Browser?.MarkDead();
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        if (FrameGone(exception, session, addressed))
        {
            // The frame the command addressed went in the middle of the command while its page stays: the
            // address names nothing, as an address in a frame that went before the command.
            return new Answer(FrameScope.GoneHead + Name, ExitCode.CheckFalse);
        }

        if (SelectorError.IsInvalidSelector(exception))
        {
            // The browser refused a selector of the command: the arguments are wrong, the
            // site is fine. The text of the failure stays out of the answer.
            return new Answer("bad selector: " + Name, ExitCode.Usage);
        }

        // A site that is not there is answered at the navigation call itself: here the
        // failure may come from any call, and its message decides nothing but the refused
        // selector above.
        return new Answer("command failed: " + Name, ExitCode.Unavailable);
    }

    // Tells whether the frame the command addressed went under a failure of the browser while
    // its page stays open. The state of that frame alone decides, never the message: a command
    // that addressed no frame never fails so.
    private static bool FrameGone(Exception exception, HostSession session, IFrame? addressed) =>
        exception is PlaywrightException && addressed is not null && FrameScope.Gone(addressed, session);

    /// <summary>
    /// The frame a command that reads or acts in the page addresses: the current frame of the
    /// session, or the main frame of its page; null while it has no page. The command notes it,
    /// so a failure of the browser under it is read against that frame.
    /// </summary>
    /// <param name="session">The session of the command.</param>
    /// <returns>The frame, or null.</returns>
    [CLSCompliant(false)]
    protected static IFrame? AddressedFrame(HostSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        IFrame? frame = session.Frame;
        _addressed.Value?.Value = frame;
        return frame;
    }

    /// <summary>
    /// The frame the running command addressed when it started (<see cref="AddressedFrame"/>):
    /// the same frame for the whole command, even when the current tab or frame of the session
    /// changes meanwhile. Null when the running command addressed none.
    /// </summary>
    /// <returns>The frame, or null.</returns>
    [CLSCompliant(false)]
    protected static IFrame? StartFrame() => _addressed.Value?.Value;

    /// <summary>
    /// Leaves work for the settled answer of the running command: it runs once, with the answer
    /// the command gives after every check of the page and of its tab, and never when the
    /// command fails. A failure of the work is the failure of the command. Work left later
    /// replaces work left before.
    /// </summary>
    /// <param name="work">The work; it reads the answer.</param>
    /// <exception cref="InvalidOperationException">No command of the browser is running.</exception>
    protected static void WhenSettled(Action<Answer> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        StrongBox<Action<Answer>?> settled = _settled.Value
            ?? throw new InvalidOperationException("Work for the answer is left only while a command runs.");
        settled.Value = work;
    }

    // The answer of a failure of the browser under which the current tab went while other tabs
    // stay open; null otherwise. The state of the tabs alone decides, never the message.
    private static Answer? TabClosed(Exception exception, HostSession session) =>
        exception is PlaywrightException ? TabAnswers.Closed(session) : null;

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
    internal static bool IsNavigationFailure(Exception exception) =>
        ErrorPageCommit.IsNavigationFailure(exception);
}
