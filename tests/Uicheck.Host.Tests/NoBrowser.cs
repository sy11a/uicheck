using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A browser that never launches: the host only needs it to take the commands of the test.
internal sealed class NoBrowser : IHostBrowser
{
    public int Generation => 0;

    public bool IsAlive => false;

    public Task<bool> EnsureAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> RestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) =>
        throw new InvalidOperationException("no browser in this test");

    public void Dispose()
    {
    }
}
