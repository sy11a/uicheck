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
    private readonly List<NetEntry> _net = [];
    private readonly List<Flight> _flights = [];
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
    public IReadOnlyList<NetEntry> Net
    {
        get
        {
            lock (_gate)
            {
                return _net.ToArray();
            }
        }
    }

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
        List<Flight> flights;
        lock (_gate)
        {
            _net.Clear();
            _errors.Clear();
            flights = [.. _flights];
            _flights.Clear();
        }

        // The requests that were on their way are gone: the waiters wake up.
        foreach (Flight flight in flights)
        {
            _ = flight.Done.TrySetResult();
        }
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
        page.Request += (_, request) => AddRequest(request);
        page.RequestFailed += (_, request) => DropRequest(request);
        page.Response += (_, answer) => AddResponse(answer);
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

    // Notes a request that starts: it is in the table of the session until it gets its
    // answer or fails.
    private void AddRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NetEntry entry = new(request.Method, url, 0, request.ResourceType, Response: null, done.Task);
        lock (_gate)
        {
            _net.Add(entry);
            _flights.Add(new Flight(entry, done));
        }
    }

    // Notes a request and its response in the table of the session: the request that is
    // on its way gets its answer.
    private void AddResponse(IResponse answer)
    {
        if (!Uri.TryCreate(answer.Request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        NetEntry entry = new(
            answer.Request.Method,
            url,
            answer.Status,
            answer.Request.ResourceType,
            answer,
            Task.CompletedTask);

        Flight? flight;
        lock (_gate)
        {
            flight = Take(answer.Request.Method, url);
            if (flight is null)
            {
                _net.Add(entry);
            }
            else
            {
                // The request keeps its place in the table: it has its answer now.
                Replace(flight.Entry, entry with { Done = flight.Entry.Done });
            }
        }

        _ = flight?.Done.TrySetResult();
    }

    // A request that failed leaves the table: it has no answer and it is over.
    private void DropRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        Flight? flight;
        lock (_gate)
        {
            flight = Take(request.Method, url);
            if (flight is not null)
            {
                Remove(flight.Entry);
            }
        }

        _ = flight?.Done.TrySetResult();
    }

    // Takes the request that is on its way and that the answer belongs to.
    private Flight? Take(string method, Uri url)
    {
        foreach (Flight flight in _flights)
        {
            if (string.Equals(flight.Entry.Method, method, StringComparison.Ordinal)
                && flight.Entry.Url == url)
            {
                _ = _flights.Remove(flight);
                return flight;
            }
        }

        return null;
    }

    // Puts another entry in the place of an entry of the table.
    private void Replace(NetEntry entry, NetEntry other)
    {
        for (int index = 0; index < _net.Count; index++)
        {
            if (ReferenceEquals(_net[index], entry))
            {
                _net[index] = other;
                return;
            }
        }

        _net.Add(other);
    }

    // Takes an entry out of the table.
    private void Remove(NetEntry entry)
    {
        for (int index = 0; index < _net.Count; index++)
        {
            if (ReferenceEquals(_net[index], entry))
            {
                _net.RemoveAt(index);
                return;
            }
        }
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

    // A request that is on its way: it waits in the table of the session for its answer.
    private sealed record Flight(NetEntry Entry, TaskCompletionSource Done);
}
