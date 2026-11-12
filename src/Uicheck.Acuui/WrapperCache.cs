namespace Uicheck.Acuui;

/// <summary>
/// The wrappers of the screens, in memory, for the life of the host (decision 0002 B5):
/// a wrapper is fetched once per origin, screen and build and reused; a failed fetch is not kept.
/// </summary>
internal sealed class WrapperCache
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Origin, string Screen, string Build), Task<ScreenWrapper?>> _entries = [];

    /// <summary>
    /// The wrapper of a screen: the kept one, or the one the fetch brings.
    /// </summary>
    /// <param name="origin">The origin of the site, as <see cref="Uri.GetLeftPart(UriPartial)"/> gives it for the authority.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="fetch">The fetch of the wrapper; null means that there is none.</param>
    /// <param name="build">The build of the screen; empty until it is known.</param>
    /// <returns>The wrapper, or null when the fetch brought none.</returns>
    public async Task<ScreenWrapper?> GetAsync(
        string origin,
        string screen,
        Func<Task<ScreenWrapper?>> fetch,
        string build = "")
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(fetch);

        (string, string, string) key = (origin, screen, build);
        Task<ScreenWrapper?> task;
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out task!))
            {
                task = fetch();
                _entries[key] = task;
            }
        }

        ScreenWrapper? wrapper = null;
        try
        {
            wrapper = await task.ConfigureAwait(false);
            return wrapper;
        }
        finally
        {
            if (wrapper is null)
            {
                Forget(key, task);
            }
        }
    }

    // Drops a failed fetch, unless another one has replaced it already.
    private void Forget((string, string, string) key, Task<ScreenWrapper?> task)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out Task<ScreenWrapper?>? kept) && ReferenceEquals(kept, task))
            {
                _ = _entries.Remove(key);
            }
        }
    }
}
