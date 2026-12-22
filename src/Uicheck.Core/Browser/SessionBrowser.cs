using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of one session: its own context and its tabs, with the state of the login of
/// the user and the tables of each tab. The commands work on the current tab.
/// </summary>
public sealed class SessionBrowser : ISessionBrowser
{
    // Not zero once the browser left its session: the events of its pages and of its
    // context that still come do nothing.
    private int _detached;

    // Not zero once the page of the session is gone: the events of the pages write it on a
    // thread of Playwright, and the queue of the host reads it.
    private int _dead;

    /// <summary>
    /// Starts the browser of a session. The context and the page come later.
    /// </summary>
    /// <param name="session">The session the browser belongs to.</param>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public SessionBrowser(HostSession session, IHostBrowser host)
    {
        Session = session;
        Host = host;
        Tabs = new TabList(new TabHooks
        {
            Layer = () => session.Context.Options.SiteLayer as IPageListener,
            Mark = () => session.Mark,
            Navigated = (tab, url, sequence, newDocument) => Navigated(tab, url, sequence, newDocument),
            Emptied = () => PageGone(),
            Dialog = (tab, dialog) => AnswerDialog(session, tab, dialog),
        }, session.Context.Time);
    }

    /// <summary>
    /// The session the browser belongs to.
    /// </summary>
    public HostSession Session { get; }

    /// <summary>
    /// The browser of the host that holds this browser.
    /// </summary>
    [CLSCompliant(false)]
    public IHostBrowser Host { get; }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public IBrowserContext? Context { get; private set; }

    /// <summary>
    /// The page of the current tab; null until it is made, once the browser left its session,
    /// and while the current tab is gone and no other tab was made current.
    /// </summary>
    [CLSCompliant(false)]
    public IPage? Page => IsDetached ? null : Tabs.CurrentPage;

    /// <summary>
    /// The frame the commands address: the current frame of the current tab, or the main frame
    /// of its page; null when <see cref="Page"/> is.
    /// </summary>
    [CLSCompliant(false)]
    public IFrame? Frame => IsDetached ? null : Tabs.CurrentFrame;

    /// <summary>
    /// The tabs of the session.
    /// </summary>
    [CLSCompliant(false)]
    public TabList Tabs { get; }

    /// <summary>
    /// Tells whether the pages of the session are gone: the page of every tab is closed or
    /// crashed, or the session marked them dead. A current tab that went while other tabs are
    /// open is no dead page: the commands answer that the tab closed.
    /// </summary>
    public bool IsDead => Dead || Tabs.AllClosed;

    /// <inheritdoc/>
    public int Generation { get; private set; }

    /// <summary>
    /// The requests and the responses the current tab saw since the last mark. A request that
    /// is still on its way is in the table as well. With no current tab there is no table to
    /// read: the read fails, never with an empty table.
    /// </summary>
    [CLSCompliant(false)]
    public IReadOnlyList<NetEntry> Net => (Tabs.Current ?? throw NoTab()).Net.Entries;

    /// <summary>
    /// The errors of the console and the errors of the page of the current tab since the last
    /// mark. With no current tab there is no list to read: the read fails, never with an empty
    /// list.
    /// </summary>
    public IReadOnlyList<ErrorEntry> Errors => (Tabs.CurrentErrors() ?? throw NoTab()).Errors;

    /// <summary>
    /// The number of the mark the tables of the current tab start at; null when there is no
    /// current tab.
    /// </summary>
    public int? TableMark => Tabs.CurrentErrors()?.Mark;

    /// <inheritdoc/>
    public void MarkDead() => Dead = true;

    // The failure of a read of the tables with no current tab. The commands never get here: they
    // take their tab first (TabAnswers.Start) and read its tables.
    private static InvalidOperationException NoTab() => new("no current tab");

    /// <inheritdoc/>
    public Answer? CurrentClosed() => TabAnswers.Closed(Tabs);

    // The page of the session is gone.
    private bool Dead
    {
        get => Volatile.Read(ref _dead) is not 0;
        set => Volatile.Write(ref _dead, value ? 1 : 0);
    }

    /// <summary>
    /// Makes an open tab the current one: the session follows its URL from now on (a restart
    /// reopens it).
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <returns>False when the tab is gone.</returns>
    [CLSCompliant(false)]
    public bool SwitchTo(Tab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!Tabs.MakeCurrent(tab))
        {
            return false;
        }

        // The session follows the tab first, then takes its URL with a fresh number: a URL the
        // events of the page note meanwhile has a greater number and wins, whatever the order.
        Session.Follow(tab);
        // A tab with no URL (a popup whose first document is an error page) clears the URL of the
        // session: a restart never reopens the URL of another tab.
        (Uri? url, long sequence) = Tabs.UrlOf(tab);
        Session.NoteTabUrl(tab, url, sequence);
        return true;
    }

    /// <inheritdoc/>
    public void Reset()
    {
        // The tables of every open tab start again at the mark of the session; the requests
        // that were on their way are gone, and their waiters wake up.
        Tabs.ResetAll(Session.Mark);
    }

    /// <inheritdoc/>
    public async Task<Answer?> OpenAsync(
        SiteProfile profile,
        HostPaths paths,
        CancellationToken cancellationToken) =>
        await OpenAsync(profile, paths, carried: null, PageCall.Bound, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Makes the context and the page of the session, as <see cref="OpenAsync(SiteProfile, HostPaths, CancellationToken)"/>
    /// does: the file of the state of the login goes through the same checks, and a state
    /// that is carried over from the context this one replaces takes its place when the
    /// checks pass. The file is not written; an open from the file records its text on the
    /// session. The token stops the wait; a context that comes after it is closed, and a
    /// context whose page does not come is closed.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="carried">The context this one replaces, whose state of the login is carried over; null to use the file.</param>
    /// <param name="carriedBound">The time the read of the state of the carried context may take: it asks its pages.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the page is there; the answer of the caller otherwise.</returns>
    internal async Task<Answer?> OpenAsync(
        SiteProfile profile,
        HostPaths paths,
        IBrowserContext? carried,
        TimeSpan carriedBound,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);

        StorageStateUse use = StorageState.TryOpenForUse(paths);
        if (Refusal(use, profile) is { } refusal)
        {
            return refusal;
        }

        if (!await EnsureAsync(cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser not started", ExitCode.Unavailable);
        }

        // The state of the context this one replaces is read as the last step before the
        // open: nothing but the open comes after it. A cookie the old page rotates after
        // the read is lost. The read asks the pages of the old context for their storage, so a
        // page that is stuck makes it time out: nothing is opened, and the old context keeps
        // its state.
        string state = carried is null
            ? use.Json!
            : await PageCall.BoundAsync(carried.StorageStateAsync(), carriedBound, cancellationToken).ConfigureAwait(false);

        IBrowserContext? context = null;
        try
        {
            (context, int generation, Answer? refused) = await ContextAsync(state, cancellationToken)
                .ConfigureAwait(false);
            if (refused is not null)
            {
                return refused;
            }

            await MakePageAsync(context!, generation, cancellationToken).ConfigureAwait(false);
            if (carried is null)
            {
                // Only an open from the file records the text of the file on the session.
                Session.StateText = state;
            }

            return null;
        }
        catch (TimeoutException) when (Host.IsAlive)
        {
            // A timeout of the browser that stays, never a refusal: the command answers it.
            await CloseQuietlyAsync(context, cancellationToken).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            await CloseQuietlyAsync(context, cancellationToken).ConfigureAwait(false);
            return new Answer("browser not started", ExitCode.Unavailable);
        }
        catch (OperationCanceledException)
        {
            // The context never reaches the session: it goes away with its page.
            _ = CloseQuietlyAsync(context, CancellationToken.None);
            throw;
        }
    }

    // Makes the page of the session: every page of the context is a tab from now on, and the
    // page of the session is the core's own, claimed in the window of its making. The making of
    // a page that nobody waits for any more has its failure read.
    private async Task MakePageAsync(IBrowserContext context, int generation, CancellationToken cancellationToken)
    {
        Tabs.Watch(context);
        using TabMaking window = Tabs.BeginMaking();
        Task<IPage> making = context.NewPageAsync();
        IPage page;
        try
        {
            page = await making.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            HandOver.Observe(making);
            throw;
        }

        window.Claim(page);
        Hold(context, await ListenedAsync(context, page, cancellationToken).ConfigureAwait(false), generation);
    }

    // The session holds the context and the tab of its page, and follows the URL of that tab.
    private void Hold(IBrowserContext context, Tab tab, int generation)
    {
        Context = context;
        Generation = generation;
        Dead = false;
        Session.Follow(tab);
    }

    // The page that came becomes the first tab, the current one: the layer of the site follows
    // it when it follows pages, then the core wires its events, before the session holds the
    // page and before it navigates. A layer that fails fails the command: the session holds
    // neither the page nor its context, which goes away.
    private async Task<Tab> ListenedAsync(IBrowserContext context, IPage page, CancellationToken cancellationToken)
    {
        try
        {
            return Tabs.Adopt(page, current: true);
        }
        catch (Exception)
        {
            await CloseQuietlyAsync(context, cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    // The context of the session, with the generation of the browser it belongs to. A browser
    // that went under the open, or that the host dropped with its dead driver, is launched
    // again, and the context is asked for once more in the same command. A state of the login
    // that the browser refused is the refusal of the caller: the operator signs in again, and
    // the text of the failure never reaches an answer.
    private async Task<(IBrowserContext? Context, int Generation, Answer? Refusal)> ContextAsync(
        string state,
        CancellationToken cancellationToken)
    {
        // The generation the context belongs to is read before the context is made: a browser
        // launched in between only makes the session look older than its context, and an
        // older session takes a context of its own again, never the restart of the browser.
        int generation = Host.Generation;
        try
        {
            try
            {
                return (await NewContextAsync(state, cancellationToken).ConfigureAwait(false), generation, null);
            }
            catch (Exception exception) when (exception is (PlaywrightException or TimeoutException) and not StateRefusedException
                && !Host.IsAlive)
            {
                if (!await EnsureAsync(cancellationToken).ConfigureAwait(false))
                {
                    return (null, generation, new Answer("browser not started", ExitCode.Unavailable));
                }

                int relaunched = Host.Generation;
                return (await NewContextAsync(state, cancellationToken).ConfigureAwait(false), relaunched, null);
            }
        }
        catch (StateRefusedException refused)
        {
            Answer answer = refused.Site is { } site
                ? new Answer("login state refused: run uicheck login " + site, ExitCode.Unavailable)
                : new Answer("browser not started", ExitCode.Unavailable);
            return (null, generation, answer);
        }
    }

    // Makes sure that the browser of the host is there; the token stops the wait, and a
    // launch nobody waits for any more goes on and gives the host its browser.
    private async Task<bool> EnsureAsync(CancellationToken cancellationToken)
    {
        Task<bool> ensured = Host.EnsureAsync(cancellationToken);
        try
        {
            return await ensured.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            HandOver.Observe(ensured);
            throw;
        }
    }

    /// <summary>
    /// The answer of a file of the state of the login that may not be used: a file of
    /// another user, or no login at all.
    /// </summary>
    /// <param name="use">The answer of the reader of the file.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>Null when the file is ready; the answer of the caller otherwise.</returns>
    internal static Answer? Refusal(StorageStateUse use, SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(profile);

        if (use.Status is StorageStateStatus.Refused)
        {
            // The file of the state of the login belongs to another user: it is not used.
            return new Answer(use.Message ?? "storage state is not owner-only", ExitCode.Unavailable);
        }

        // There is no login to use: the operator must sign in to the site.
        return use.Status is not StorageStateStatus.Ready || use.Json is null
            ? LoginProbe.Expired(profile)
            : null;
    }

    /// <summary>
    /// Takes the browser out of its session and closes its context: the events of the old
    /// page do nothing from now on, the waiters of the net table wake up, and the close is
    /// awaited for the close timeout of the commands at most, or until the token stops the wait (the close goes on then).
    /// </summary>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the close.</returns>
    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        // The close holds the queue of the host: it is waited for a short time only, and
        // goes on alone after it.
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(BrowserCommand.CloseTimeout);
        IBrowserContext? context = Detach();
        await CloseQuietlyAsync(context, deadline.Token, Session.Context.Log, Session.Name).ConfigureAwait(false);
    }

    // The context of a session that the token may stop waiting for: a context that comes
    // after the token stopped the wait is closed when it comes.
    private async Task<IBrowserContext> NewContextAsync(string state, CancellationToken cancellationToken)
    {
        // Either this method takes the context, or the making sees that nobody waits any
        // more and closes it itself.
        HandOver handOver = new();
        Task<IBrowserContext> made = MakeAsync();
        try
        {
            return await made.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (handOver.Abandon())
            {
                // The context came as the wait stopped: it is closed here, once, and the
                // close goes on without a waiter (the token stopped already).
                await CloseQuietlyAsync(await made.ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // The making goes on alone: it closes a context that comes, and its failure
                // is read.
                HandOver.Observe(made);
            }

            throw;
        }

        // Makes the context: a context that comes after nobody waits any more closes.
        async Task<IBrowserContext> MakeAsync()
        {
            IBrowserContext context = await Host
                .NewContextAsync(new BrowserNewContextOptions { StorageState = state })
                .ConfigureAwait(false);
            if (!handOver.Claim())
            {
                await CloseQuietlyAsync(context, CancellationToken.None).ConfigureAwait(false);
                throw new OperationCanceledException(cancellationToken);
            }

            return context;
        }
    }

    // Closes a context quietly: one that never reached the session, or the old one of the
    // session. The token stops the wait; the close is asked once and goes on without a
    // waiter then, its failure read when it comes. With a log, a close that outlives its wait
    // writes one line when the wait ends without it, and one when it finishes or fails later
    // (the kind of the failure only, never its text).
    private static async Task CloseQuietlyAsync(
        IBrowserContext? context,
        CancellationToken cancellationToken,
        HostLog? log = null,
        string? session = null)
    {
        if (context is null)
        {
            return;
        }

        Task close;
        try
        {
            close = context.CloseAsync();
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The context is gone already.
            return;
        }

        try
        {
            await close.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The context is gone already.
        }
        catch (OperationCanceledException)
        {
            // The close goes on without a waiter.
            HandOver.Observe(close);
            if (log is not null)
            {
                string who = "the close of the browser of session " + session;
                log.WriteNote(who + " outlived its wait and goes on alone");
                _ = close.ContinueWith(
                    done => log.WriteNote(done.Exception is { } failure
                        ? who + " failed later: " + failure.GetBaseException().GetType()
                        : who + " finished later"),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }

    // Takes the browser out of its session: the handlers of its pages do nothing from now
    // on, the net tables go (their waiters wake up), and the context is handed to the caller
    // to close.
    private IBrowserContext? Detach()
    {
        _ = Interlocked.Exchange(ref _detached, 1);
        IBrowserContext? context = Context;
        Context = null;
        Dead = true;
        Tabs.Detach();
        return context;
    }

    // Tells whether the browser left its session.
    private bool IsDetached => Volatile.Read(ref _detached) is not 0;

    /// <inheritdoc/>
    public async Task<bool> ReopenAsync(
        Uri url,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        cancellationToken.ThrowIfCancellationRequested();

        if (Page is not { } page || page.IsClosed)
        {
            return false;
        }

        try
        {
            _ = await page.GotoAsync(
                url.AbsoluteUri,
                new PageGotoOptions
                {
                    Timeout = (float)timeout.TotalMilliseconds,
                    WaitUntil = WaitUntilState.Load,
                })
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The page is not there: the caller says that the browser is closed.
            MarkDead();
            return false;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        IBrowserContext? context = Detach();

        if (context is null)
        {
            return;
        }

        try
        {
            HandOver.Observe(context.CloseAsync());
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The context is gone already.
        }
    }

    // The last tab of the session is gone: a browser that left its session says nothing.
    private void PageGone()
    {
        if (IsDetached)
        {
            return;
        }

        MarkDead();
    }

    // Answers a native dialog of the page of a tab at once, on the thread of the events: with the
    // arm of the session when one is set (it is used up), dismissed otherwise (an alert has only
    // OK, and its dismissal closes it as well). The session keeps the dialog for its next answer,
    // also a dialog of a browser it left: the dialog came in a page of the session all the same.
    // The answer goes on alone; a dialog closed already fails it, and the failure is read.
    private static void AnswerDialog(HostSession session, Tab tab, IDialog dialog)
    {
        string type = dialog.Type is "alert" or "confirm" or "prompt" or "beforeunload" ? dialog.Type : "other";
        DialogArm? arm = session.Dialogs.Came(type, tab.Id, PageText.Quote(dialog.Message));
        try
        {
            HandOver.Observe(arm is { Accept: true } ? dialog.AcceptAsync(arm.Text) : dialog.DismissAsync());
        }
        catch (PlaywrightException)
        {
            // The dialog is closed already.
        }
    }

    // Notes the URL of the main frame of a tab: only the browser the session holds now writes
    // it, and the session keeps it only for the tab it follows, with the latest number. An event
    // of an old page never overwrites the URL of the page that replaced it. A new document of a
    // tab of this browser — an open, a reload, a navigation the page made itself — takes the
    // references of the session away: they name the elements of the document that is gone. A
    // change within the document (a fragment, a state the page pushed) keeps them, and so does
    // a navigation of a frame.
    private void Navigated(Tab tab, Uri url, long sequence, bool newDocument)
    {
        if (IsDetached || !ReferenceEquals(Session.Browser, this))
        {
            return;
        }

        Session.NoteTabUrl(tab, url, sequence);

        if (!newDocument)
        {
            return;
        }

        Session.ResetRefs();
    }
}
