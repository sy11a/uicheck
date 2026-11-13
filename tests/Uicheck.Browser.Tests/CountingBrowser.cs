using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Browser.Tests;

// The browser of the host with a count of the contexts it made: a clear that refuses opens none, a clear that works
// opens exactly one. (Whether a context is still open cannot be asked here: the members of Playwright that say it
// are banned in this tier.)
internal sealed class CountingBrowser : IHostBrowser
{
    private readonly IHostBrowser _inner;
    private int _opened;

    public CountingBrowser(IHostBrowser inner) => _inner = inner;

    public int OpenedContexts => Volatile.Read(ref _opened);

    public int Generation => _inner.Generation;

    public bool IsAlive => _inner.IsAlive;

    public async Task<bool> EnsureAsync(CancellationToken cancellationToken) =>
        await _inner.EnsureAsync(cancellationToken);

    public async Task<bool> RestartAsync(CancellationToken cancellationToken) =>
        await _inner.RestartAsync(cancellationToken);

    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options)
    {
        IBrowserContext context = await _inner.NewContextAsync(options);
        _ = Interlocked.Increment(ref _opened);
        return context;
    }

    public void Dispose() => _inner.Dispose();
}
