namespace Uicheck.Acuui;

/// <summary>
/// The wrappers of the screens, in memory, for the life of the host (decision 0002 B5):
/// one entry per origin and screen, replaced when the build changes; a failed fetch and a
/// fetch without a known build are not kept.
/// </summary>
internal sealed class WrapperCache
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Origin, string Screen), Entry> _entries = [];

    /// <summary>
    /// The wrapper of a screen: the kept one, or the one the fetch brings.
    /// </summary>
    /// <param name="origin">The origin of the site, as <see cref="Uri.GetLeftPart(UriPartial)"/> gives it for the authority.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="fetch">The fetch of the wrapper; null means that there is none.</param>
    /// <param name="build">The build of the screen; empty when it is not known, and then nothing is kept.</param>
    /// <param name="cancellationToken">The token that stops the wait of the caller.</param>
    /// <returns>The wrapper, or null when the fetch brought none.</returns>
    public async Task<ScreenWrapper?> GetAsync(
        string origin,
        string screen,
        Func<Task<ScreenWrapper?>> fetch,
        string build = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(build);

        // A wrapper without a known build is not kept: a later call fetches again.
        if (build.Length is 0)
        {
            return await fetch().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        (string, string) key = (origin, screen);
        Entry? kept = null;
        Entry? own = null;
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out Entry? entry) && string.Equals(entry.Build, build, StringComparison.Ordinal))
            {
                kept = entry;
            }
            else
            {
                // A different build replaces the entry of the screen.
                own = new Entry(build);
                _entries[key] = own;
            }
        }

        if (own is not null)
        {
            // The fetch starts outside the lock.
            return await RunAsync(key, own, fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        ScreenWrapper? wrapper = await kept!.Source.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (wrapper is not null)
        {
            return wrapper;
        }

        // The fetch of another caller brought none (its session may have closed): one retry
        // with the fetch of this caller.
        Entry retry = new(build);
        lock (_lock)
        {
            _entries[key] = retry;
        }

        return await RunAsync(key, retry, fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    // Runs the fetch of an entry and completes it for the waiters; a failed fetch is dropped.
    private async Task<ScreenWrapper?> RunAsync((string, string) key, Entry entry, Func<Task<ScreenWrapper?>> fetch)
    {
        ScreenWrapper? wrapper;
        try
        {
            wrapper = await fetch().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Forget(key, entry);
            _ = entry.Source.TrySetException(exception);
            throw;
        }

        if (wrapper is null)
        {
            Forget(key, entry);
        }

        _ = entry.Source.TrySetResult(wrapper);
        return wrapper;
    }

    // Drops an entry, unless another one has replaced it already.
    private void Forget((string, string) key, Entry entry)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out Entry? kept) && ReferenceEquals(kept, entry))
            {
                _ = _entries.Remove(key);
            }
        }
    }

    // The entry of a screen: its build and the wrapper the fetch brings.
    private sealed class Entry(string build)
    {
        public string Build { get; } = build;

        public TaskCompletionSource<ScreenWrapper?> Source { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
