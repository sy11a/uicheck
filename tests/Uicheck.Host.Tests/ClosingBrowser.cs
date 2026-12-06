using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A browser of the host that never launches and whose close (Dispose) holds its thread until the test releases it:
// Closing is done when the close begins, so the test knows the host is at that step of its way out. The first close
// is the host's; the test's own dispose, at its end, releases a close that still holds and holds nothing itself.
internal sealed class ClosingBrowser : IHostBrowser
{
    // The longest a close holds when the test never releases it.
    private static readonly TimeSpan _holdLimit = TimeSpan.FromMinutes(5);

    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closes;

    public int Generation => 0;

    public bool IsAlive => false;

    // Done when the close of the browser begins.
    public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The closes by the host.
    public int Closes => Volatile.Read(ref _closes);

    public Task<bool> EnsureAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> RestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) =>
        throw new InvalidOperationException("no browser in this test");

    // The close returns.
    public void Release() => _ = _released.TrySetResult();

    public void Dispose()
    {
        if (_released.Task.IsCompleted)
        {
            return;
        }

        _ = Interlocked.Increment(ref _closes);
        _ = Closing.TrySetResult();
        _ = ((IAsyncResult)_released.Task).AsyncWaitHandle.WaitOne(_holdLimit);
    }
}
