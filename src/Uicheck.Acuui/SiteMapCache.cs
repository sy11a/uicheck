namespace Uicheck.Acuui;

/// <summary>
/// The site map of the site and the screen ids a probe found, in memory, for the life of the
/// host; one per layer, and so one origin. One load of the site map runs at a time, the
/// cancellation of a waiter does not cancel it, and a load that failed is not kept: the map read
/// before it stays. The map has no expiry; a lookup that misses reloads it once, unless it was
/// read a short while ago. A load that failed a short while ago is not run again: the map is
/// not readable until <see cref="MinRefreshAge"/> has passed.
/// </summary>
internal sealed class SiteMapCache
{
    /// <summary>
    /// The age under which a miss does not reload the site map, and a failed load is not run again.
    /// </summary>
    public static readonly TimeSpan MinRefreshAge = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private readonly HashSet<(string Origin, string Screen)> _screens = [];
    private SiteMap? _map;
    private long _readAt;
    private long? _failedAt;
    private Task<SiteMap?>? _loading;

    /// <summary>
    /// Initializes a new instance of the <see cref="SiteMapCache"/> class.
    /// </summary>
    /// <param name="time">The clock of the age of the map.</param>
    public SiteMapCache(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>
    /// Gets the map read last; null when none was read.
    /// </summary>
    public SiteMap? Loaded
    {
        get
        {
            lock (_lock)
            {
                return _map;
            }
        }
    }

    /// <summary>
    /// Tells whether a probe found the screen id a screen of the origin.
    /// </summary>
    /// <param name="origin">The origin of the site.</param>
    /// <param name="screen">The screen id.</param>
    /// <returns>True when a probe found it.</returns>
    public bool IsScreen(string origin, string screen)
    {
        lock (_lock)
        {
            return _screens.Contains((origin, screen));
        }
    }

    /// <summary>
    /// Keeps the screen id a probe found a screen of the origin.
    /// </summary>
    /// <param name="origin">The origin of the site.</param>
    /// <param name="screen">The screen id.</param>
    public void KeepScreen(string origin, string screen)
    {
        lock (_lock)
        {
            _ = _screens.Add((origin, screen));
        }
    }

    /// <summary>
    /// The site map: the one read, else the one the load brings.
    /// </summary>
    /// <param name="load">The load of the site map; null means that it is not readable.</param>
    /// <param name="cancellationToken">The token that stops the wait of the caller.</param>
    /// <returns>The map, or null when none is read and the load brought none, or a load failed
    /// less than <see cref="MinRefreshAge"/> ago.</returns>
    public async Task<SiteMap?> GetAsync(Func<Task<SiteMap?>> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        TaskCompletionSource<SiteMap?>? own = null;
        Task<SiteMap?> task;
        lock (_lock)
        {
            if (_map is not null)
            {
                return _map;
            }

            if (_loading is null)
            {
                if (FailedLately())
                {
                    return null;
                }

                own = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _loading = own.Task;
            }

            task = _loading;
        }

        SiteMap? map = await WaitAsync(task, own, load, cancellationToken).ConfigureAwait(false);
        return map;
    }

    /// <summary>
    /// The site map after a miss in the map given: a new read, unless the map was read less
    /// than <see cref="MinRefreshAge"/> ago, or another read replaced it already. A load that
    /// failed less than <see cref="MinRefreshAge"/> ago, after the map given was read, answers
    /// null without a new read.
    /// </summary>
    /// <param name="missed">The map the lookup missed in.</param>
    /// <param name="load">The load of the site map; null means that it is not readable.</param>
    /// <param name="cancellationToken">The token that stops the wait of the caller.</param>
    /// <returns>The map to look in again, or null when the new read failed, or failed lately.</returns>
    public async Task<SiteMap?> RefreshAsync(SiteMap missed, Func<Task<SiteMap?>> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(missed);
        ArgumentNullException.ThrowIfNull(load);
        TaskCompletionSource<SiteMap?>? own = null;
        Task<SiteMap?> task;
        lock (_lock)
        {
            if (_loading is null)
            {
                if (!ReferenceEquals(_map, missed))
                {
                    return _map;
                }

                if (FailedLately())
                {
                    return null;
                }

                if (_time.GetElapsedTime(_readAt) < MinRefreshAge)
                {
                    return _map;
                }

                own = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _loading = own.Task;
            }

            task = _loading;
        }

        SiteMap? map = await WaitAsync(task, own, load, cancellationToken).ConfigureAwait(false);
        return map;
    }

    // Tells whether the last load failed less than the minimum age ago; under the lock.
    private bool FailedLately() => _failedAt is { } failedAt && _time.GetElapsedTime(failedAt) < MinRefreshAge;

    // Waits for the load in flight; the caller that started it runs it, outside the lock, and
    // its own cancellation does not stop it.
    private async Task<SiteMap?> WaitAsync(
        Task<SiteMap?> task,
        TaskCompletionSource<SiteMap?>? own,
        Func<Task<SiteMap?>> load,
        CancellationToken cancellationToken)
    {
        Task<SiteMap?> wait = task;
        if (own is not null)
        {
            wait = RunAsync(own, load);
            Observe(wait);
        }

        SiteMap? map = await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        return map;
    }

    // Runs a load and keeps what it brought; a failed load keeps the map read before. The
    // waiters get the map, null, or the exception of the load.
    private async Task<SiteMap?> RunAsync(TaskCompletionSource<SiteMap?> own, Func<Task<SiteMap?>> load)
    {
        SiteMap? map;
        try
        {
            map = await load().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Done(own, map: null);
            _ = own.TrySetException(exception);
            Observe(own.Task);
            throw;
        }

        Done(own, map);
        _ = own.TrySetResult(map);
        return map;
    }

    // Marks the exception of the task observed when it faults: no waiter may be left to see
    // it (the one that ran the load stopped waiting, or no other caller waited). Every waiter
    // still gets the exception.
    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static faulted => _ = faulted.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Ends the load in flight: a map it brought is kept with the time it was read, and a load
    // that brought none is remembered with the time it failed.
    private void Done(TaskCompletionSource<SiteMap?> own, SiteMap? map)
    {
        lock (_lock)
        {
            if (map is not null)
            {
                _map = map;
                _readAt = _time.GetTimestamp();
                _failedAt = null;
            }
            else
            {
                _failedAt = _time.GetTimestamp();
            }

            if (ReferenceEquals(_loading, own.Task))
            {
                _loading = null;
            }
        }
    }
}
