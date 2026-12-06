using Microsoft.Playwright;

namespace Uicheck.Acuui;

/// <summary>
/// The dashboard a page shows, and the requests of that dashboard still on their way. The page
/// of the dashboards takes the GUID of its dashboard in its query and then drops the query in
/// place, so the page URL alone cannot tell which dashboard it shows: the watch follows the
/// navigations of the main frame from the open on and keeps the identity through such a drop.
/// A change within the document that leaves the page of the dashboards puts the identity aside
/// and goes on counting its requests; a change within the same document back to the page of the
/// dashboards takes it up again with its count and its trust.
/// It also counts the requests the page makes under the request prefixes of its dashboard
/// (<c>ui/dashboards/&lt;GUID&gt;</c> and <c>ui/dashboard/&lt;GUID&gt;/</c> under the root of the site),
/// and keeps a short log of their methods and paths.
/// </summary>
/// <remarks>
/// The handlers of the page events run on the threads of Playwright, beside the commands. All
/// state of a watch is guarded by its one lock; the identity is an immutable record swapped
/// whole, the pending requests are compared by reference, nothing is awaited and no callback
/// runs under the lock. An exception out of a handler closes the whole connection of
/// Playwright, so the handlers only read properties of Playwright objects and apply
/// <see cref="DashboardRules"/>, which throw for no absolute URL. A page that closes stops the
/// watch: its handlers are removed and a waiter on the drained signal wakes up.
/// </remarks>
internal sealed class DashboardWatch
{
    /// <summary>
    /// The most distinct method and path pairs the request log keeps.
    /// </summary>
    public const int MaxLog = 32;

    /// <summary>
    /// The most requests the watch counts at once. A page that has more on their way than that
    /// is never drained again until its dashboard changes: the count fails closed.
    /// </summary>
    public const int MaxPending = 4096;

    /// <summary>
    /// The time a request stays in the count after its response arrived, when the page never
    /// reads the body: the browser reports a request finished only once its body was read, so
    /// a response the page leaves unread would hold the count for the life of the dashboard.
    /// </summary>
    public static readonly TimeSpan ResponseGrace = TimeSpan.FromSeconds(2);

    // The longest path the log keeps, and the longest method.
    private const int MaxLogPath = 512;
    private const int MaxMethod = 16;

    private readonly Lock _lock = new();
    private readonly IPage _page;
    private readonly DashboardRules _rules;
    private readonly TimeProvider _time;
    private readonly Func<Guid, DashboardIdentity?> _known;

    // The requests counted, each with the time its response arrived; null while none did.
    private readonly Dictionary<IRequest, long?> _pending = [with(ReferenceEqualityComparer.Instance)];
    private readonly List<LogEntry> _log = [];

    // The handlers of the page events, kept so that they can be removed again.
    private readonly EventHandler<IFrame> _onNavigated;
    private readonly EventHandler<IRequest> _onRequest;
    private readonly EventHandler<IResponse> _onResponse;
    private readonly EventHandler<IRequest> _onRequestDone;
    private readonly EventHandler<IRequest> _onRequestFailed;
    private readonly EventHandler<IPage> _onClose;

    // Guarded by _lock.
    private DashboardIdentity? _identity;

    // The identity a change within the document took off the page of the dashboards: its
    // requests are still counted, and a change within the document back to the page takes it up.
    private DashboardIdentity? _parked;

    // The document the watch saw begin last, as its navigation named it; null while it saw none.
    private string? _begun;
    private Guid? _begunDashboard;

    // A change within the document landed on the page of the dashboards without naming one, or
    // named another dashboard than the one shown, since the document shown was last checked
    // against the one the watch saw begin.
    private bool _unchecked;

    // The identity a recovery took up from the one put aside; a forgetting puts it aside again.
    private DashboardIdentity? _takenUp;

    // Counts the changes of the identity, the trust and the check: every navigation of the main
    // frame, recovery, check that found another document, forgetting and stop.
    private long _generation;
    private DashboardIdentity? _expected;
    private TaskCompletionSource _drained = Drained();
    private long _navigations;
    private string? _document;
    private IRequest? _documentRequest;
    private bool _trusted;
    private bool _overflow;
    private bool _subscribed;
    private bool _stopped;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardWatch"/> class on the clock of the
    /// system. It listens to no event until <see cref="Start"/>.
    /// </summary>
    /// <param name="page">The page the watch follows.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="known">The identity the site map gives a GUID; null when it lists none. It is
    /// called outside the lock of the watch.</param>
    public DashboardWatch(IPage page, Uri site, Func<Guid, DashboardIdentity?> known)
        : this(page, site, known, TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardWatch"/> class. It listens to no
    /// event until <see cref="Start"/>.
    /// </summary>
    /// <param name="page">The page the watch follows.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="known">The identity the site map gives a GUID; null when it lists none. It is
    /// called outside the lock of the watch.</param>
    /// <param name="time">The clock of the arrival of the responses.</param>
    public DashboardWatch(IPage page, Uri site, Func<Guid, DashboardIdentity?> known, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(time);
        _page = page;
        _rules = new DashboardRules(site);
        _known = known;
        _time = time;
        _onNavigated = (_, frame) => OnFrameNavigated(frame);
        _onRequest = (_, request) => OnRequest(request);
        _onResponse = (_, response) => OnResponse(response);
        _onRequestDone = (_, request) => OnRequestDone(request);
        _onRequestFailed = (_, request) => OnRequestFailed(request);
        _onClose = (_, _) => Stop();
    }

    /// <summary>
    /// Gets the dashboard the page shows; null when it shows none the watch knows, or the page
    /// left the page of the dashboards within its document.
    /// </summary>
    public DashboardIdentity? Identity
    {
        get
        {
            lock (_lock)
            {
                return _identity;
            }
        }
    }

    /// <summary>
    /// Gets the generation of the watch: it grows with every navigation of the main frame the
    /// watch takes, every recovery, every check that found another document, every forgetting and
    /// the stop. A wait reads it before it reads the page and gives it to <see cref="Settled"/>.
    /// </summary>
    public long Generation
    {
        get
        {
            lock (_lock)
            {
                return _generation;
            }
        }
    }

    /// <summary>
    /// Gets the number of the navigations of the main frame the watch has seen.
    /// </summary>
    public long Navigations
    {
        get
        {
            lock (_lock)
            {
                return _navigations;
            }
        }
    }

    /// <summary>
    /// Tells whether the count holds every request of the dashboard: the watch
    /// saw the main frame ask for the document it shows, so it listened before that document
    /// began any request. A watch that took its identity from the page itself (a recovery) listens
    /// to a document that may have begun requests before, and is not trusted until it sees a new
    /// document asked for; nothing else makes it trusted. A recovery that takes up the identity
    /// the document put aside keeps the trust the watch had, and a document the watch did not
    /// see begin (<see cref="Check"/>) is not trusted.
    /// </summary>
    /// <returns>True when the count is trusted.</returns>
    public bool IsTrusted()
    {
        lock (_lock)
        {
            return _trusted;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the page closed: the watch follows it no more.
    /// </summary>
    public bool Stopped
    {
        get
        {
            lock (_lock)
            {
                return _stopped;
            }
        }
    }

    /// <summary>
    /// The identity of the dashboard after a navigation of the main frame to a URL: a URL of a
    /// dashboard of the site (its path, ignoring case, with exactly one <c>id</c> that holds a
    /// GUID) names that dashboard; the same path without a query (the page dropped its query in
    /// place) keeps the current identity; any other URL clears it.
    /// </summary>
    /// <param name="current">The identity before the navigation; null for none.</param>
    /// <param name="url">The URL of the main frame after the navigation; null when it is not one.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="known">The identity the open or the site map gives the GUID of the URL; it is
    /// used only when its GUID is the one of the URL.</param>
    /// <returns>The identity after the navigation; null for none.</returns>
    public static DashboardIdentity? Next(DashboardIdentity? current, Uri? url, Uri site, DashboardIdentity? known)
    {
        ArgumentNullException.ThrowIfNull(site);
        return new DashboardRules(site).Next(current, url, known);
    }

    /// <summary>
    /// Tells whether a request belongs to a dashboard: a URL on the origin of the site whose path
    /// starts with <c>&lt;root&gt;ui/dashboards/&lt;GUID&gt;</c> followed by the end of the path or
    /// a <c>/</c>, or with <c>&lt;root&gt;ui/dashboard/&lt;GUID&gt;/</c>. The prefix is compared
    /// ignoring case, and so is the GUID, which must be the whole segment.
    /// </summary>
    /// <param name="url">The URL of the request.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>True when the request belongs to the dashboard.</returns>
    public static bool IsDashboardRequest(Uri url, Uri site, Guid dashboard)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(site);
        return new DashboardRules(site).IsRequest(url, dashboard);
    }

    /// <summary>
    /// Starts to follow the page: the navigations of its main frame, its requests, their
    /// responses and its close. A second call does nothing, and so does a call after the page
    /// closed.
    /// </summary>
    /// <remarks>
    /// The add and remove accessors of the request, response and frame events of a Playwright
    /// page are a read-modify-write that is not atomic: a subscription that runs while another
    /// caller adds or removes a handler of the same event (a wait-for of Playwright on it) may
    /// lose one of the two. The layer subscribes from a command, before the core navigates or
    /// waits on the page.
    /// </remarks>
    public void Start()
    {
        lock (_lock)
        {
            if (_subscribed || _stopped)
            {
                return;
            }

            _subscribed = true;
        }

        _page.FrameNavigated += _onNavigated;
        _page.Request += _onRequest;
        _page.Response += _onResponse;
        _page.RequestFinished += _onRequestDone;
        _page.RequestFailed += _onRequestFailed;
        _page.Close += _onClose;

        // A page that closed while the handlers were added keeps none of them, and a page that
        // closed before raises its close no more: the watch stops at once.
        bool stopped;
        lock (_lock)
        {
            stopped = _stopped;
        }

        if (stopped)
        {
            Unsubscribe();
            return;
        }

        if (!_page.IsClosed)
        {
            return;
        }

        Stop();
    }

    /// <summary>
    /// Notes the dashboard an open is about to navigate to, for the screen id and the title of
    /// the identity when the navigation lands on it.
    /// </summary>
    /// <param name="expected">The dashboard of the open.</param>
    public void Expect(DashboardIdentity expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        lock (_lock)
        {
            _expected = expected;
        }
    }

    /// <summary>
    /// Gives the watch the identity of a page it did not see navigate (a page reached without an
    /// open), read from the page itself; an identity the watch has already stays. When the page
    /// left the page of the dashboards within its document and the identity it put aside names
    /// the same dashboard, the watch takes that one up again with its count and its trust: the
    /// watch counted its requests all along. Otherwise the count starts over and is not trusted.
    /// </summary>
    /// <param name="identity">The identity the page names.</param>
    /// <returns>The identity the recovery gave the watch; null when the watch had one already, or
    /// the page closed.</returns>
    public DashboardIdentity? Recover(DashboardIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        TaskCompletionSource? drained = null;
        DashboardIdentity given;
        lock (_lock)
        {
            if (_stopped || _identity is not null)
            {
                return null;
            }

            if (_parked is { } parked && parked.Guid == identity.Guid)
            {
                given = parked;
                _unchecked = true;
                _takenUp = parked;
            }
            else
            {
                given = identity;
                _trusted = false;
                _takenUp = null;
                drained = Reset();
            }

            _generation++;
            _parked = null;
            _identity = given;
        }

        _ = drained?.TrySetResult();
        return given;
    }

    /// <summary>
    /// Tells whether the document the page shows must be read before the count is used: a change
    /// within the document landed on the page of the dashboards without naming one, or named
    /// another dashboard than the one shown, since the last check, and the watch trusts its count. A document the browser restores from its
    /// back/forward cache raises no request and looks the same, with the identity of the document
    /// before it.
    /// </summary>
    /// <param name="navigations">The navigations the watch had seen; given to <see cref="Check"/>.</param>
    /// <returns>True when the document must be checked.</returns>
    public bool NeedsCheck(out long navigations)
    {
        lock (_lock)
        {
            navigations = _navigations;
            return _unchecked && _trusted && !_stopped;
        }
    }

    /// <summary>
    /// Checks the URL the document of the page was loaded with against the document the watch saw
    /// begin last: the same dashboard (or, when it names none, the same URL) is that document. Any
    /// other document was not seen begin: the watch takes the dashboard its URL names, starts the
    /// count over and trusts it no more. Nothing changes when the URL was not read, or the watch
    /// saw a navigation since <paramref name="navigations"/>.
    /// </summary>
    /// <param name="loaded">The URL the document was loaded with; null when it was not read.</param>
    /// <param name="navigations">The navigations the watch had seen before the URL was read.</param>
    /// <returns>True when the document is the one the watch saw begin, or no check is due.</returns>
    public bool Check(Uri? loaded, long navigations)
    {
        if (loaded is null)
        {
            return false;
        }

        Guid? guid = _rules.Dashboard(loaded);
        string document = DocumentOf(loaded);
        DashboardIdentity? known = guid is { } named ? Known(named) : null;
        TaskCompletionSource drained;
        lock (_lock)
        {
            if (_stopped || !_unchecked || !_trusted)
            {
                return true;
            }

            if (navigations != _navigations)
            {
                return false;
            }

            _unchecked = false;
            if (guid == _begunDashboard && (guid is not null || string.Equals(document, _begun, StringComparison.Ordinal)))
            {
                return true;
            }

            _generation++;
            _trusted = false;
            _parked = null;
            _takenUp = null;
            _identity = guid is { } other ? known ?? new DashboardIdentity(other, Screen: null, Title: null) : null;
            drained = Reset();
        }

        _ = drained.TrySetResult();
        return false;
    }

    /// <summary>
    /// Clears an identity a recovery gave, when the page moved on meanwhile; an identity a
    /// navigation set since stays. An identity the recovery took up from the one put aside is put
    /// aside again with its count and its trust, as the move within the document would have.
    /// </summary>
    /// <param name="identity">The identity of the recovery.</param>
    public void Forget(DashboardIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        TaskCompletionSource? drained = null;
        lock (_lock)
        {
            if (ReferenceEquals(_identity, identity))
            {
                _generation++;
                _identity = null;
                if (ReferenceEquals(_takenUp, identity))
                {
                    _parked = identity;
                }
                else
                {
                    drained = Reset();
                }

                _takenUp = null;
            }
        }

        _ = drained?.TrySetResult();
    }

    /// <summary>
    /// The requests of the dashboard still on their way: those with no response yet, and those
    /// whose response arrived less than <see cref="ResponseGrace"/> ago while the browser did not
    /// report them finished. Requests past their grace leave the count here.
    /// </summary>
    /// <returns>The count; a task that completes when the count falls to 0 (complete already when
    /// it is 0); and the time until the next grace runs out, null when none runs.</returns>
    public (int Count, Task Drained, TimeSpan? NextExpiry) Pending()
    {
        TaskCompletionSource? drained = null;
        (int Count, Task Drained, TimeSpan? NextExpiry) answer;
        lock (_lock)
        {
            long now = _time.GetTimestamp();
            TimeSpan? next = null;
            List<IRequest> expired = [];
            foreach ((IRequest request, long? arrived) in _pending)
            {
                if (arrived is not { } at)
                {
                    continue;
                }

                TimeSpan left = ResponseGrace - _time.GetElapsedTime(at, now);
                if (left <= TimeSpan.Zero)
                {
                    expired.Add(request);
                }
                else if (next is null || left < next)
                {
                    next = left;
                }
            }

            foreach (IRequest request in expired)
            {
                _ = _pending.Remove(request);
            }

            if (expired.Count > 0 && _pending.Count is 0 && !_overflow)
            {
                drained = _drained;
            }

            answer = (_pending.Count + (_overflow ? 1 : 0), _drained.Task, next);
        }

        _ = drained?.TrySetResult();
        return answer;
    }

    /// <summary>
    /// Tells, in one look under the lock, whether a wait that read <paramref name="generation"/>
    /// before it read the page may end ready: the watch changed nothing since, follows the page,
    /// knows its dashboard, has no check of the document due, trusts its count, and counts no
    /// request on its way (requests past their grace leave the count first).
    /// </summary>
    /// <param name="generation">The <see cref="Generation"/> the wait read first.</param>
    /// <returns>True when the wait may end ready.</returns>
    public bool Settled(long generation)
    {
        _ = Pending();
        lock (_lock)
        {
            return generation == _generation
                && !_stopped
                && _identity is not null
                && !_unchecked
                && _trusted
                && _pending.Count is 0
                && !_overflow;
        }
    }

    /// <summary>
    /// The request log of the dashboard: the distinct method and path pairs of its requests, at
    /// most <see cref="MaxLog"/>, in the order they were first seen, each with its count. Paths
    /// carry no query.
    /// </summary>
    /// <returns>The log.</returns>
    public IReadOnlyList<DashboardRequest> RequestLog()
    {
        lock (_lock)
        {
            return [.. _log.Select(entry => new DashboardRequest(entry.Method, entry.Path, entry.Count))];
        }
    }

    /// <summary>
    /// Takes the URL a command read from the page as a navigation of its main frame, unless the
    /// watch saw a navigation since the command read <see cref="Navigations"/>: the URL read is
    /// older than the identity then.
    /// </summary>
    /// <param name="url">The URL of the main frame.</param>
    /// <param name="navigations">The navigations the watch had seen before the URL was read.</param>
    public void Navigated(string? url, long navigations) => Apply(url, navigations);

    /// <summary>
    /// Stops following the page: its handlers are removed, the identity and the count are
    /// cleared, and a waiter on the drained signal wakes up.
    /// </summary>
    public void Stop()
    {
        TaskCompletionSource drained;
        bool subscribed;
        lock (_lock)
        {
            if (_stopped)
            {
                return;
            }

            _stopped = true;
            subscribed = _subscribed;
            _identity = null;
            _parked = null;
            _takenUp = null;
            _unchecked = false;
            _generation++;
            drained = Reset();
        }

        _ = drained.TrySetResult();
        if (!subscribed)
        {
            return;
        }

        Unsubscribe();
    }

    // Takes a navigation of the main frame: from the event of the page when navigations is
    // null, else from a command that read the URL after it saw that many navigations. The event
    // of a new document (the URL the main frame asked for last, see OnRequest) starts the count
    // and the log over and trusts the count: the watch saw that document begin. Any other change
    // (the history of the page, within its document) keeps the count and the trust; it keeps the
    // identity while the URL stays on the page of the dashboards without naming a dashboard (the
    // query dropped or rewritten in place), puts it aside while the URL is off the page of the
    // dashboards, and starts the count over only when the dashboard changes, since the requests
    // on their way belong to the one before. A change that stays on the page without naming a
    // dashboard, or names another one, makes the check of the document due.
    private void Apply(string? url, long? navigations)
    {
        Uri? at = Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ? parsed : null;
        Guid? guid = _rules.Dashboard(at);
        string? document = at is null ? null : DocumentOf(at);
        DashboardIdentity? known = guid is { } named ? Known(named) : null;

        TaskCompletionSource? drained;
        lock (_lock)
        {
            if (_stopped || (navigations is { } seen && seen != _navigations))
            {
                return;
            }

            drained = Step(at, guid, document, known, fromEvent: navigations is null);
        }

        _ = drained?.TrySetResult();
    }

    // The identity the open or the site map gives a GUID; the site map is asked outside the
    // lock of the watch.
    private DashboardIdentity? Known(Guid dashboard)
    {
        DashboardIdentity? expected;
        lock (_lock)
        {
            expected = _expected;
        }

        return expected is not null && expected.Guid == dashboard ? expected : _known(dashboard);
    }

    // One navigation of the main frame, under the lock: gives back the drained signal to
    // complete outside the lock when the count starts over.
    private TaskCompletionSource? Step(Uri? at, Guid? guid, string? document, DashboardIdentity? known, bool fromEvent)
    {
        _generation++;
        bool newDocument = fromEvent && _document is not null && string.Equals(_document, document, StringComparison.Ordinal);
        if (fromEvent)
        {
            // The document asked for last is consumed by the navigation, whether it showed it or
            // not: a request that never committed (no content, a download, an abort) names no
            // later change of the history.
            _navigations++;
            _document = null;
            _documentRequest = null;
        }

        // A new document starts with no identity of the one before.
        if (newDocument)
        {
            _trusted = true;
            _begun = document;
            _begunDashboard = guid;
            _unchecked = false;
            _parked = null;
            _takenUp = null;
            _identity = _rules.Next(current: null, at, known);
            return Reset();
        }

        return InPlace(at, guid, known);
    }

    // A change of the history of the page within its document, under the lock: gives back the
    // drained signal to complete outside the lock when the count starts over.
    private TaskCompletionSource? InPlace(Uri? at, Guid? guid, DashboardIdentity? known)
    {
        // A change within the document that leaves it on the page of the dashboards without
        // naming one keeps its identity, or takes up the one put aside; one that names another
        // dashboard than the identity takes that one. Either may be a document the browser
        // restored with no request, so the document is checked before the count is used again.
        // One that leaves the page puts the identity aside.
        DashboardIdentity? before = _identity ?? _parked;
        bool onPage = at is not null && _rules.IsPage(at);
        if ((guid is null && onPage) || (guid is { } named && named != before?.Guid))
        {
            _unchecked = true;
        }

        DashboardIdentity? next = guid is null && onPage ? before : _rules.Next(before, at, known);
        if (next is null)
        {
            _parked = before;
            _identity = null;
            return null;
        }

        _parked = null;
        _identity = next;
        return next.Guid != before?.Guid ? Reset() : null;
    }

    // The URL of a document as its request names it: without the fragment, which a request
    // never carries.
    private static string DocumentOf(Uri url) => url.GetLeftPart(UriPartial.Query);

    // Tells whether a request asks for a new document of the main frame of the page. A request
    // that belongs to no frame of the page (a worker) has no frame to read.
    private static bool IsDocument(IRequest request)
    {
        if (!request.IsNavigationRequest)
        {
            return false;
        }

        try
        {
            return request.Frame.ParentFrame is null;
        }
        catch (PlaywrightException)
        {
            return false;
        }
    }

    // Removes the handlers of the watch from the page; removing one twice changes nothing.
    private void Unsubscribe()
    {
        _page.FrameNavigated -= _onNavigated;
        _page.Request -= _onRequest;
        _page.Response -= _onResponse;
        _page.RequestFinished -= _onRequestDone;
        _page.RequestFailed -= _onRequestFailed;
        _page.Close -= _onClose;
    }

    // A completed drained signal.
    private static TaskCompletionSource Drained()
    {
        TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        drained.SetResult();
        return drained;
    }

    // Forgets the requests of the dashboard that was shown; under the lock. Gives back the
    // drained signal to complete outside the lock.
    private TaskCompletionSource Reset()
    {
        _pending.Clear();
        _overflow = false;
        _log.Clear();
        return _drained;
    }

    // A navigation of a frame of the page: only the main frame names the dashboard.
    private void OnFrameNavigated(IFrame frame)
    {
        if (frame.ParentFrame is not null)
        {
            return;
        }

        Apply(frame.Url, navigations: null);
    }

    // A request of the page: counted and logged when it belongs to the dashboard shown.
    private void OnRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        // The main frame asks for a new document: each hop of a redirect asks again, so the last
        // such request names the document the next navigation of the main frame shows.
        if (IsDocument(request))
        {
            string document = DocumentOf(url);
            lock (_lock)
            {
                _document = document;
                _documentRequest = request;
            }

            return;
        }

        string method = request.Method;
        lock (_lock)
        {
            if (_stopped || (_identity ?? _parked) is not { } identity || !_rules.IsRequest(url, identity.Guid))
            {
                return;
            }

            Log(method, url.AbsolutePath);
            if (_pending.Count >= MaxPending)
            {
                _overflow = true;
                return;
            }

            if (_pending.TryAdd(request, value: null) && _pending.Count is 1 && !_overflow)
            {
                // The drained signal of the count that left 0.
                _drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    // The response of a request of the page: a counted request has its grace from now on.
    private void OnResponse(IResponse response)
    {
        IRequest request = response.Request;
        long now = _time.GetTimestamp();
        lock (_lock)
        {
            if (_pending.TryGetValue(request, out long? arrived) && arrived is null)
            {
                _pending[request] = now;
            }
        }
    }

    // A request of the page that failed: a navigation of the main frame that failed asks for
    // no document any more.
    private void OnRequestFailed(IRequest request)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_documentRequest, request))
            {
                _document = null;
                _documentRequest = null;
            }
        }

        OnRequestDone(request);
    }

    // A request of the page that finished or failed.
    private void OnRequestDone(IRequest request)
    {
        TaskCompletionSource? drained = null;
        lock (_lock)
        {
            if (_pending.Remove(request) && _pending.Count is 0 && !_overflow)
            {
                drained = _drained;
            }
        }

        _ = drained?.TrySetResult();
    }

    // Adds a request to the log; under the lock. A method or a path the log cannot show as it is
    // is not kept.
    private void Log(string? method, string path)
    {
        if (string.IsNullOrEmpty(method)
            || method.Length > MaxMethod
            || !method.All(character => char.IsAsciiLetterUpper(character))
            || path.Length > MaxLogPath)
        {
            return;
        }

        foreach (LogEntry entry in _log)
        {
            if (string.Equals(entry.Method, method, StringComparison.Ordinal)
                && string.Equals(entry.Path, path, StringComparison.Ordinal))
            {
                entry.Count++;
                return;
            }
        }

        if (_log.Count >= MaxLog)
        {
            return;
        }

        _log.Add(new LogEntry(method, path));
    }

    // One pair of the request log; under the lock.
    private sealed class LogEntry(string method, string path)
    {
        public string Method { get; } = method;

        public string Path { get; } = path;

        public int Count { get; set; } = 1;
    }
}
