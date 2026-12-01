using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of one session: its own context and its own page, with the state of the
/// login of the user and the tables of the page.
/// </summary>
public sealed class SessionBrowser : ISessionBrowser
{
    private readonly Lock _gate = new();
    private readonly NetRecorder _net = new();
    private readonly List<ErrorEntry> _errors = [];

    // Not zero once the browser left its session: the events of its page and of its
    // context that still come do nothing.
    private int _detached;

    // Not zero once the page of the session is gone: the events of the page write it on a
    // thread of Playwright, and the queue of the host reads it.
    private int _dead;

    // The URL, without its fragment, of the last new document the main frame asked for that
    // has not come yet: null when none is on its way. The request and the navigation come on
    // a thread of Playwright, in the order of the browser; the field is read and written
    // with Volatile and Interlocked.
    private string? _pending;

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

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public IPage? Page { get; private set; }

    /// <inheritdoc/>
    public bool IsDead => Dead || Page?.IsClosed is true;

    /// <inheritdoc/>
    public int Generation { get; private set; }

    /// <summary>
    /// The requests and the responses the page saw since the last mark. A request that
    /// is still on its way is in the table as well.
    /// </summary>
    [CLSCompliant(false)]
    public IReadOnlyList<NetEntry> Net => _net.Entries;

    /// <summary>
    /// The errors of the console and the errors of the page since the last mark.
    /// </summary>
    public IReadOnlyList<ErrorEntry> Errors
    {
        get
        {
            lock (_gate)
            {
                return _errors.ToArray();
            }
        }
    }

    /// <inheritdoc/>
    public void MarkDead() => Dead = true;

    // The page of the session is gone.
    private bool Dead
    {
        get => Volatile.Read(ref _dead) is not 0;
        set => Volatile.Write(ref _dead, value ? 1 : 0);
    }

    /// <inheritdoc/>
    public void Reset()
    {
        lock (_gate)
        {
            _errors.Clear();
        }

        // The requests that were on their way are gone: the waiters wake up.
        _net.Reset();
    }

    /// <inheritdoc/>
    public async Task<Answer?> OpenAsync(
        SiteProfile profile,
        HostPaths paths,
        CancellationToken cancellationToken) =>
        await OpenAsync(profile, paths, carried: null, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Makes the context and the page of the session, as <see cref="OpenAsync(SiteProfile, HostPaths, CancellationToken)"/>
    /// does: the file of the state of the login goes through the same checks, and a state
    /// that is carried over from the context this one replaces takes its place when the
    /// checks pass. Nothing is written. The token stops the wait; a context that comes
    /// after it is closed, and a context whose page does not come is closed.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="carried">The context this one replaces, whose state of the login is carried over; null to use the file.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the page is there; the answer of the caller otherwise.</returns>
    internal async Task<Answer?> OpenAsync(
        SiteProfile profile,
        HostPaths paths,
        IBrowserContext? carried,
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
        // the read is lost.
        string state = carried is null
            ? use.Json!
            : await carried.StorageStateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

        IBrowserContext? context = null;
        Task<IPage>? making = null;
        try
        {
            (context, int generation, Answer? refused) = await ContextAsync(state, cancellationToken)
                .ConfigureAwait(false);
            if (refused is not null)
            {
                return refused;
            }

            making = context!.NewPageAsync();
            Hold(context, await ListenedAsync(context, making, cancellationToken).ConfigureAwait(false), generation);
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
            // The context never reaches the session: it goes away with its page, and the
            // making of the page that nobody waits for has its failure read.
            if (making is not null)
            {
                HandOver.Observe(making);
            }

            _ = CloseQuietlyAsync(context, CancellationToken.None);
            throw;
        }
    }

    // The session holds the context and the page that came, and the page listens.
    private void Hold(IBrowserContext context, IPage page, int generation)
    {
        Context = context;
        Page = page;
        Generation = generation;
        Dead = false;
        Listen(page);
    }

    // The page that came, given to the layer of the site when it follows pages, before the
    // session holds the page and before it navigates. A layer that fails fails the command: the
    // session holds neither the page nor its context, which goes away.
    private async Task<IPage> ListenedAsync(IBrowserContext context, Task<IPage> making, CancellationToken cancellationToken)
    {
        IPage page = await making.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (Session.Context.Options.SiteLayer is not IPageListener listener)
        {
            return page;
        }

        try
        {
            listener.Listen(page);
        }
        catch (Exception)
        {
            await CloseQuietlyAsync(context, cancellationToken).ConfigureAwait(false);
            throw;
        }

        return page;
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
        Reset();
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

    // Takes the browser out of its session: the handlers of its page do nothing from now
    // on, and the context is handed to the caller to close.
    private IBrowserContext? Detach()
    {
        _ = Interlocked.Exchange(ref _detached, 1);
        IBrowserContext? context = Context;
        Context = null;
        Page = null;
        Dead = true;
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

    // The page listens to the site: the errors of the console, the errors of the page,
    // the requests with their responses and the navigations of the main frame. Once the
    // browser left its session, the events do nothing: the net table of a detached
    // browser is read by nobody, and its other handlers check the detach.
    private void Listen(IPage page)
    {
        page.Console += (_, message) => AddConsole(message);
        page.PageError += (_, error) => AddError(new ErrorEntry("page", error));
        _net.Listen(page);
        page.Request += (_, request) => Request(request, page);
        page.FrameNavigated += (_, frame) => Navigate(frame, page);
        page.Close += (_, _) => PageGone();
        page.Crash += (_, _) => PageGone();
    }

    // The page of the session is gone: a page that left its session says nothing.
    private void PageGone()
    {
        if (IsDetached)
        {
            return;
        }

        MarkDead();
    }

    // Notes the error of the console: only the errors are kept.
    private void AddConsole(IConsoleMessage message)
    {
        if (!string.Equals(message.Type, "error", StringComparison.Ordinal))
        {
            return;
        }

        AddError(new ErrorEntry("console", message.Text));
    }

    // Notes the URL of the new document the main frame asks for: a navigation within the
    // document (a change of the history by the page, a fragment) asks for none. Each hop of
    // a redirect asks again, so the last request holds the URL the document comes with.
    private void Request(IRequest request, IPage page)
    {
        if (IsDetached
            || !request.IsNavigationRequest
            || !Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        try
        {
            if (request.Frame != page.MainFrame)
            {
                return;
            }
        }
        catch (PlaywrightException)
        {
            // The request belongs to no frame of this page.
            return;
        }

        Volatile.Write(ref _pending, WithoutFragment(url));
    }

    // The URL without its fragment: a request never carries the fragment its frame shows.
    private static string WithoutFragment(Uri url) => url.GetLeftPart(UriPartial.Query);

    // Notes the URL of the main frame: the page is where it says it is. Only the browser
    // the session holds now writes it: an event of an old page never overwrites the URL
    // of the page that replaced it. An error page of the browser is no URL of the site.
    // A navigation within the document that drops the query of the last URL keeps it; a
    // new document always replaces it. The navigation is the new document asked for when
    // its URL is the URL of that request; only then is the request done. A change within
    // the old document while the new one is on its way leaves the request waiting.
    private void Navigate(IFrame frame, IPage page)
    {
        if (IsDetached
            || !ReferenceEquals(Session.Browser, this)
            || frame != page.MainFrame
            || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri? url)
            || url.Scheme.StartsWith("chrome-error", StringComparison.Ordinal))
        {
            return;
        }

        string? pending = Volatile.Read(ref _pending);
        bool newDocument = pending is not null
            && string.Equals(pending, WithoutFragment(url), StringComparison.Ordinal)
            && ReferenceEquals(Interlocked.CompareExchange(ref _pending, value: null, comparand: pending), pending);
        Session.NoteUrl(url, newDocument);
    }

    // Notes an error of the console or of the page in the list of the session.
    private void AddError(ErrorEntry entry)
    {
        if (IsDetached)
        {
            return;
        }

        lock (_gate)
        {
            _errors.Add(entry);
        }
    }
}
