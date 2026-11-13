using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of one session: its own context and its own page, with the state of the
/// login of the user and the tables of the page (decision 0002 B14).
/// </summary>
public sealed class SessionBrowser : ISessionBrowser
{
    private readonly Lock _gate = new();
    private readonly NetRecorder _net = new();
    private readonly List<ErrorEntry> _errors = [];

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
    private bool Dead { get; set; }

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
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);

        StorageStateUse use = StorageState.TryOpenForUse(paths);
        if (use.Status is StorageStateStatus.Refused)
        {
            // The file of the state of the login belongs to another user: it is not used.
            return new Answer(use.Message ?? "storage state is not owner-only", ExitCode.Unavailable);
        }

        if (use.Status is not StorageStateStatus.Ready || use.Json is null)
        {
            // There is no login to use: the operator must sign in to the site.
            return LoginProbe.Expired(profile);
        }

        if (!await Host.EnsureAsync(cancellationToken).ConfigureAwait(false))
        {
            return new Answer("browser not started", ExitCode.Unavailable);
        }

        try
        {
            IBrowserContext context = await Host
                .NewContextAsync(new BrowserNewContextOptions { StorageState = use.Json })
                .ConfigureAwait(false);
            IPage page = await context.NewPageAsync().ConfigureAwait(false);
            Context = context;
            Page = page;
            Dead = false;
            Listen(page);
            return null;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return new Answer("browser not started", ExitCode.Unavailable);
        }
    }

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
        IBrowserContext? context = Context;
        Context = null;
        Page = null;
        Dead = true;

        if (context is null)
        {
            return;
        }

        try
        {
            _ = context.CloseAsync();
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The context is gone already.
        }
    }

    // The page listens to the site: the errors of the console, the errors of the page,
    // the requests with their responses and the navigations of the main frame.
    private void Listen(IPage page)
    {
        page.Console += (_, message) => AddConsole(message);
        page.PageError += (_, error) => AddError(new ErrorEntry("page", error));
        _net.Listen(page);
        page.FrameNavigated += (_, frame) => Navigate(frame, page);
        page.Close += (_, _) => MarkDead();
        page.Crash += (_, _) => MarkDead();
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

    // Notes the URL of the main frame: the page is where it says it is.
    private void Navigate(IFrame frame, IPage page)
    {
        if (frame != page.MainFrame || !Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        Session.LastUrl = url;
    }

    // Notes an error of the console or of the page in the list of the session.
    private void AddError(ErrorEntry entry)
    {
        lock (_gate)
        {
            _errors.Add(entry);
        }
    }
}
