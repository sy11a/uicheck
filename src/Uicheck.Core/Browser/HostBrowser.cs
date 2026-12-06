using System.Collections;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of the host: one Chromium for all the sessions of a site. It
/// starts when the first command of the browser asks for it, and it is
/// launched again when it dies.
/// </summary>
/// <remarks>
/// The commands come through the one queue of the host, but the event of a browser that
/// disconnects comes on a thread of Playwright, and a launch that its waiter stopped
/// waiting for goes on outside the queue. So the browser, the driver of Playwright and the
/// launch on its way are read and written under the gate; the generation is written under
/// the gate and read without it. A restart reads the generation and the launch on its way in
/// separate steps: that is safe only because the commands come one at a time through the
/// queue, so no other command launches or restarts in between; a launch that its waiter
/// stopped waiting for may still end there, and the generation the caller saw tells it. One
/// launch at a time: a caller that finds a launch on its way waits for it instead of
/// launching another browser. The driver of Playwright is kept from one launch to the next,
/// and dropped when a launch fails, when the browser is launched again (a healthy driver
/// too: one more start of the driver per crash of the browser), and when a browser that
/// says it is connected makes neither the context asked for nor a plain one, so a dead
/// driver is never used again. The end of a driver runs on a thread of its own. A driver is
/// pending from the moment its end is handed over until that end returns, and a start that
/// timed out is pending until its driver comes or its start fails: while more than two are
/// pending no new driver starts, the launch fails, and the command answers that the browser did
/// not start. An end that outlives its bound is counted as stuck as well, for the tests.
/// </remarks>
public sealed class HostBrowser : IHostBrowser
{
    // The time a context of the browser may take to come, the plain context that probes the
    // driver included: a dead driver that hangs instead of failing fails here.
    private static readonly TimeSpan _contextTimeout = TimeSpan.FromSeconds(10);

    // The time the driver of Playwright may take to start: a start that does not come in time
    // fails the launch as a timeout, and a driver that comes after it is ended when it comes.
    private static readonly TimeSpan _driverStart = TimeSpan.FromSeconds(30);

    // The time the close of the browser on a restart may take: past it the close is given up
    // and goes on alone, and the driver that goes with the old browser ends it.
    private static readonly TimeSpan _browserClose = TimeSpan.FromSeconds(5);

    // The time the host waits on its way out for its driver to end, the browser with it: past
    // it the end goes on alone on its own thread, and the end of the process takes the rest.
    private static readonly TimeSpan _driverEnd = TimeSpan.FromSeconds(10);

    // The most drivers that may be pending (an end handed over and not returned, or a start
    // that timed out and did not come) while a new driver starts. A driver that ignores its
    // closed input never leaves: its end holds one thread, and its process outlives the host; a
    // start that never answers may leave a process too. The process of the driver is not known
    // to the host (Playwright keeps it to itself), so it cannot be ended by force; the host stops
    // making new ones instead. Two allow the healthy case with room to spare: launches come one
    // at a time through the queue of the host, a restart hands over one end, and a healthy
    // driver ends in well under the time the next launch takes, so a healthy host has at most
    // one pending end when it starts a driver. Three pending is a storm of drivers that do not
    // leave, or of starts that do not answer.
    private const int MaxPendingDrivers = 2;

    private readonly SiteProfile? _profile;
    private readonly IDictionary _environment;
    private readonly Func<Task<IPlaywright>> _start;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private Task<bool>? _launching;
    private int _generation;
    private bool _disposed;

    // The ends of drivers past their bound that did not end yet: written by the watch of each
    // end on the pool; atomic, without the gate.
    private int _stuckEnds;

    // The pending drivers: an end handed over and not returned, or a start that timed out and
    // did not come. Written where an end is handed over or a start times out, and in the
    // continuations of the end or the start on the pool; read by a launch; atomic, without
    // the gate.
    private int _pendingDrivers;

    /// <summary>
    /// Starts the browser of a host that launches Chromium without the variables of the
    /// desktop, exactly as a parked test launches it (see <see cref="BrowserDesktop"/>): a
    /// baseline this browser takes and the check of a run render alike, whatever desktop the
    /// host runs in. The browser itself starts later.
    /// </summary>
    /// <param name="profile">The profile of the site: it holds the channel of the browser.</param>
    /// <param name="environment">
    /// The variables of the process, given by the layer that owns it: there is no launch with
    /// the environment of the process as it is, so every caller decides what the browser sees.
    /// </param>
    public HostBrowser(SiteProfile? profile, IDictionary environment)
        : this(profile, environment, async () => await Playwright.CreateAsync().ConfigureAwait(false), TimeProvider.System)
    {
    }

    /// <summary>
    /// Starts the browser of a host whose driver of Playwright comes from the start given, with
    /// its bounds on the clock given. Internal for the tests: they give a driver that never
    /// answers or never ends, and a clock they move.
    /// </summary>
    /// <param name="profile">The profile of the site: it holds the channel of the browser.</param>
    /// <param name="environment">The variables of the process, given by the layer that owns it.</param>
    /// <param name="start">Starts the driver of Playwright.</param>
    /// <param name="time">The clock of the bounds of the browser.</param>
    internal HostBrowser(
        SiteProfile? profile,
        IDictionary environment,
        Func<Task<IPlaywright>> start,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(time);
        _profile = profile;
        _environment = environment;
        _start = start;
        _time = time;
    }

    /// <summary>
    /// The ends of drivers that outlived their bound and did not end yet.
    /// </summary>
    internal int StuckEnds => Volatile.Read(ref _stuckEnds);

    /// <summary>
    /// The drivers whose end was handed over and did not return, and the starts that timed out
    /// and whose driver did not come: more than two start no new driver.
    /// </summary>
    internal int PendingDrivers => Volatile.Read(ref _pendingDrivers);

    /// <inheritdoc/>
    public int Generation => Volatile.Read(ref _generation);

    /// <inheritdoc/>
    public bool IsAlive
    {
        get
        {
            lock (_gate)
            {
                return _browser is { } browser && browser.IsConnected;
            }
        }
    }

    /// <inheritdoc/>
    public async Task<bool> EnsureAsync(CancellationToken cancellationToken)
    {
        if (IsAlive)
        {
            return true;
        }

        return await LaunchAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// It does not force a launch past one on its way: it joins that launch, and the browser
    /// that launch brings is the restart.
    /// </remarks>
    public async Task<bool> RestartAsync(CancellationToken cancellationToken) =>
        await RestartAsync(Generation, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    /// <remarks>
    /// A launch on its way is the restart: it is waited for, and a browser that came up while
    /// the caller waited, or since the caller saw the generation, is the new one, not
    /// launched again. The driver of Playwright goes with the old browser, healthy or not: it
    /// may be what died. A restart that fails after the old browser closed leaves no browser:
    /// the next command launches it again.
    /// </remarks>
    public async Task<bool> RestartAsync(int seen, CancellationToken cancellationToken)
    {
        Task<bool>? pending;
        lock (_gate)
        {
            pending = _launching;
        }

        if (Generation != seen && IsAlive)
        {
            return true;
        }

        if (pending is not null)
        {
            _ = await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (Generation != seen && IsAlive)
            {
                return true;
            }
        }

        // The old browser closes: one that is gone already is no failure. The close waits its
        // bound at most, or until the token stops it: past it the close goes on alone, observed,
        // and the end of the driver that goes with the old browser takes the browser with it.
        if (TakeBrowser() is { } old)
        {
            await LoginCall.CloseClockedAsync(old.CloseAsync(), _browserClose, _time, cancellationToken).ConfigureAwait(false);
        }

        IPlaywright? kept;
        lock (_gate)
        {
            kept = _playwright;
        }

        DropDriver(kept);
        return await LaunchAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        (IBrowser? browser, IPlaywright? playwright) = Current();

        if (browser is null)
        {
            throw new PlaywrightException("the browser of the host is not there");
        }

        try
        {
            return await BoundAsync(
                async () => await browser.NewContextAsync(options).ConfigureAwait(false),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when ((exception is PlaywrightException or TimeoutException) && browser.IsConnected)
        {
            // The browser says that it is connected and makes no context in time: a plain
            // context tells whether the driver of Playwright under it died, or whether the
            // options of the session, its state of the login, are what the browser refused.
            if (await ProbeAsync(browser, playwright, CancellationToken.None).ConfigureAwait(false))
            {
                // The driver answers: the browser stays for the other sessions. A context
                // that only took too long is a timeout, never a refusal: the command answers
                // it as one. A context the browser failed to make is the state of the login
                // the browser refused.
                if (exception is TimeoutException)
                {
                    throw;
                }

                throw new StateRefusedException(_profile?.Name);
            }

            // The probe dropped the browser and its driver: the session that opens launches
            // them again and asks once more in the same command; a session that still has
            // its context loses the command it runs in its page, and its next command
            // restarts.
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> CheckDriverAsync(CancellationToken cancellationToken)
    {
        (IBrowser? browser, IPlaywright? playwright) = Current();

        if (browser?.IsConnected is not true)
        {
            // The browser is gone already: the next command launches it again.
            return false;
        }

        return await ProbeAsync(browser, playwright, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Close();
    }

    // The browser and its driver as they are now, read together under the gate.
    private (IBrowser? Browser, IPlaywright? Playwright) Current()
    {
        lock (_gate)
        {
            return (_browser, _playwright);
        }
    }

    // Starts the browser, or joins the launch that is on its way, and gives the caller its
    // wait for that launch: the token stops the wait, and a launch nobody waits for any more
    // goes on and gives the host its browser. A token that is cancelled already starts no
    // launch. The launch runs on the pool: nothing of it runs under the gate. The gate only
    // starts it, sets the reader of its failure, and makes the wait for the launch it read.
    private Task<bool> LaunchAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_launching is null)
            {
                _launching = Task.Run(async () => await LaunchCoreAsync().ConfigureAwait(false), CancellationToken.None);

                // A launch whose waiters all left still has its failure read.
                HandOver.Observe(_launching);
            }

            // The wait sits under the gate on purpose: the task read outside the lock trips
            // MA0214. WaitAsync only registers the token and returns; it never blocks, so it
            // cannot deadlock the gate.
            return _launching.WaitAsync(cancellationToken);
        }
    }

    // The launch itself: the driver of Playwright comes up when there is none, and Chromium
    // comes up with it.
    private async Task<bool> LaunchCoreAsync()
    {
        IPlaywright? playwright = null;
        try
        {
            playwright = await DriverAsync().ConfigureAwait(false);
            if (playwright is null)
            {
                return false;
            }

            BrowserTypeLaunchOptions options = new() { Headless = true };
            if (_profile?.Channel is { } channel)
            {
                options.Channel = channel;
            }

            // The launch of a parked test does the same: both render alike.
            BrowserDesktop.Apply(options, _environment);

            IBrowser browser = await playwright.Chromium.LaunchAsync(options).ConfigureAwait(false);
            browser.Disconnected += (_, _) => MarkDead(browser);

            lock (_gate)
            {
                if (_disposed)
                {
                    // The host left while the browser came up: the driver the host disposed
                    // takes the browser with it.
                    return false;
                }

                _browser = browser;
                _ = Interlocked.Increment(ref _generation);
            }

            return true;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The browser of Playwright is not there: the answer of the caller says so. The
            // driver may be what failed: it goes, and the next launch makes a fresh one.
            DropDriver(playwright);
            if (SiteLogin.IsBrowserMissing(exception))
            {
                // The browser is not installed: the caller says so in its answer.
                throw;
            }

            return false;
        }
        finally
        {
            lock (_gate)
            {
                _launching = null;
            }
        }
    }

    // The driver of Playwright: the one of the last launch, or a new one. Null when the host
    // left, or when more than MaxPendingDrivers drivers are pending: no new driver starts then.
    private async Task<IPlaywright?> DriverAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            if (_playwright is { } kept)
            {
                return kept;
            }
        }

        if (PendingDrivers > MaxPendingDrivers)
        {
            return null;
        }

        IPlaywright made = await StartDriverAsync().ConfigureAwait(false);
        bool held = false;
        try
        {
            // The check of a frame asks with its engine: registered before the first context,
            // within the bound of a call of the driver.
            await LoginCall
                .ClockedAsync(FrameReach.RegisterAsync(made), LoginCall.Bound, _time, CancellationToken.None)
                .ConfigureAwait(false);
            lock (_gate)
            {
                if (!_disposed)
                {
                    // The host holds the driver from now on: a host that leaves disposes it.
                    _playwright = made;
                    held = true;
                    return made;
                }
            }

            return null;
        }
        finally
        {
            if (!held)
            {
                // A driver the host does not hold (it left, or the registration failed) goes,
                // on a thread of its own: the launch does not wait for it.
                EndDriver(made);
            }
        }
    }

    // Starts a driver within its bound: a driver that never answers fails the launch as a
    // timeout and is pending until it comes or its start fails; one that comes late is ended when
    // it comes, its end watched as every end.
    private async Task<IPlaywright> StartDriverAsync()
    {
        Task<IPlaywright> start = _start();
        try
        {
            return await start.WaitAsync(_driverStart, _time, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The count rises before the continuation is set: a start that comes in between
            // drops it at once.
            _ = Interlocked.Increment(ref _pendingDrivers);
            _ = start.ContinueWith(
                static (done, state) => ((HostBrowser)state!).Came(done),
                this,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    // A start that timed out ended, on the thread that ended it: a driver that came is ended,
    // and its end is pending before the start stops being pending, so the count never dips in
    // between; a start that failed has its failure read.
    private void Came(Task<IPlaywright> start)
    {
        try
        {
            if (start.IsCompletedSuccessfully)
            {
                EndDriver(start.Result);
            }
            else
            {
                _ = start.Exception;
            }
        }
        finally
        {
            _ = Interlocked.Decrement(ref _pendingDrivers);
        }
    }

    // Ends a driver on a thread of its own (see LoginCall.EndDriverAsync) and watches the end;
    // nobody waits for it.
    private void EndDriver(IPlaywright playwright) => Watch(LoginCall.EndDriverAsync(playwright));

    // Watches the end of a driver: it is pending from now until the end returns, and an end that
    // outlives its bound counts as stuck until it ends. The count rises before the continuation
    // is set: an end that returned already drops it at once.
    private void Watch(Task ended)
    {
        _ = Interlocked.Increment(ref _pendingDrivers);
        _ = ended.ContinueWith(
            static (_, state) => ((HostBrowser)state!).Returned(),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        HandOver.Observe(WatchEndAsync(ended));
    }

    // An end of a driver returned: the driver is not pending any more.
    private void Returned() => _ = Interlocked.Decrement(ref _pendingDrivers);

    // Counts an end of a driver as stuck from its bound on until it ends. The watch holds no
    // thread: only the thread of the end itself waits for the driver, and the count drops in a
    // continuation of the end. A driver that never leaves stays counted for the life of the host.
    private async Task WatchEndAsync(Task ended)
    {
        try
        {
            await ended.WaitAsync(_driverEnd, _time, CancellationToken.None).ConfigureAwait(false);
            return;
        }
        catch (TimeoutException)
        {
            // The driver did not leave within the bound: its end is stuck until it ends.
        }

        // The count rises before the continuation is set: an end that comes in between drops
        // it at once.
        _ = Interlocked.Increment(ref _stuckEnds);
        _ = ended.ContinueWith(
            static (_, state) => ((HostBrowser)state!).EndedLate(),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // A stuck end of a driver ended.
    private void EndedLate() => _ = Interlocked.Decrement(ref _stuckEnds);

    // Drops the driver of a failed launch: the host ends it unless it left already. The end runs
    // on a thread of its own and nobody waits for it: a driver that does not leave never holds
    // the command that dropped it.
    private void DropDriver(IPlaywright? playwright)
    {
        if (playwright is null)
        {
            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_playwright, playwright))
            {
                return;
            }

            _playwright = null;
            _browser = null;
        }

        EndDriver(playwright);
    }

    // Asks the browser for a plain context and closes it at once: a browser that makes none
    // in time goes with its driver. True when the driver answers.
    private async Task<bool> ProbeAsync(IBrowser browser, IPlaywright? playwright, CancellationToken cancellationToken)
    {
        IBrowserContext probe;
        try
        {
            probe = await BoundAsync(
                async () => await browser.NewContextAsync().ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The driver of Playwright under the browser died: both go, and the next launch
            // makes a fresh driver.
            DropDead(browser, playwright);
            return false;
        }

        try
        {
            await probe.CloseAsync().WaitAsync(_contextTimeout, _time, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The driver made the context: a close that fails says nothing more.
        }

        return true;
    }

    // The wait for a context of the browser, bounded: a context that comes after the wait
    // stopped is closed when it comes, and a making that fails then has its failure read.
    private async Task<IBrowserContext> BoundAsync(
        Func<Task<IBrowserContext>> make,
        CancellationToken cancellationToken)
    {
        // Either the wait takes the context, or the making sees that nobody waits any more
        // and closes it itself.
        HandOver handOver = new();
        Task<IBrowserContext> made = MakeAsync();
        try
        {
            return await made.WaitAsync(_contextTimeout, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            if (handOver.Abandon())
            {
                // The context came as the wait stopped: it is closed here, without a waiter.
                HandOver.Observe((await made.ConfigureAwait(false)).CloseAsync());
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
            IBrowserContext context = await make().ConfigureAwait(false);
            if (!handOver.Claim())
            {
                HandOver.Observe(context.CloseAsync());
                throw new OperationCanceledException(cancellationToken);
            }

            return context;
        }
    }

    // Drops a browser whose driver died, with that driver: a browser or a driver that was
    // replaced already stays as it is. The end of the driver runs on a thread of its own and
    // nobody waits for it: a command whose failure is handled here never waits for a stuck
    // driver.
    private void DropDead(IBrowser browser, IPlaywright? playwright)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_browser, browser))
            {
                return;
            }

            _browser = null;
            if (!ReferenceEquals(_playwright, playwright))
            {
                return;
            }

            _playwright = null;
        }

        if (playwright is null)
        {
            return;
        }

        EndDriver(playwright);
    }

    // The browser died: the next command starts it again. Only the browser the host holds
    // now goes: the late event of a browser that was replaced changes nothing.
    private void MarkDead(IBrowser browser)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_browser, browser))
            {
                _browser = null;
            }
        }
    }

    // Takes the browser out of the host for its close; null when there is none.
    private IBrowser? TakeBrowser()
    {
        lock (_gate)
        {
            IBrowser? browser = _browser;
            _browser = null;
            return browser;
        }
    }

    // Closes the browser when the host leaves: the browser of Playwright goes with the driver.
    // The host waits for the end of the driver within its bound, so a stop returns once the
    // browser is gone; a driver that does not leave in time ends alone, on its own thread.
    private void Close()
    {
        IPlaywright? playwright;
        lock (_gate)
        {
            _browser = null;
            playwright = _playwright;
            _playwright = null;
        }

        if (playwright is null)
        {
            return;
        }

        // The driver of Playwright takes the browser with it. A dispose that fails is observed
        // by the end itself, and never fails the way out of the host. The wait runs on the thread
        // of the caller (a dispose), 10 s at most.
        Task ended = LoginCall.EndDriverAsync(playwright);
        Watch(ended);
        _ = LoginCall.WaitEnd(ended, _driverEnd, _time);
    }
}
