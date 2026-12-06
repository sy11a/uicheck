using Microsoft.Playwright;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// A driver of Playwright for the browser of the host, without a browser: its selectors take the engine of the check of
// a frame at once, its Chromium launches a browser that says it is connected, and the browser makes a context and
// closes at once unless the test gives the task of the making or of the close. The end of the driver (Dispose) returns
// at once, or, for a driver made with endBlocks, holds its thread until the test releases it. The launches, the closes
// of the browser and the ends are counted.
internal sealed class HostDriver : IDisposable
{
    // The time the dispose of the fake waits for an end it released to leave before it lets go of the event.
    private static readonly TimeSpan _leaveWait = TimeSpan.FromSeconds(30);

    private readonly ManualResetEventSlim _release = new();
    private readonly CancellationToken _test = TestContext.Current.CancellationToken;
    private readonly bool _endBlocks;
    private int _launches;
    private int _browserCloses;
    private int _disposes;
    private int _inEnd;

    public HostDriver(bool endBlocks = false)
    {
        _endBlocks = endBlocks;
        (IPlaywright playwright, FakeBag driver) = FakeBag.Make<IPlaywright>();
        (ISelectors selectors, FakeBag selectorsBag) = FakeBag.Make<ISelectors>();
        (IBrowserType chromium, FakeBag type) = FakeBag.Make<IBrowserType>();
        (IBrowser browser, FakeBag made) = FakeBag.Make<IBrowser>();
        (IBrowserContext context, FakeBag bag) = FakeBag.Make<IBrowserContext>();
        Playwright = playwright;
        _ = selectorsBag.On("RegisterAsync", () => Task.CompletedTask);
        _ = driver.Set("Chromium", chromium).Set("Selectors", selectors).On("Dispose", () =>
        {
            _ = Interlocked.Increment(ref _disposes);
            _ = Ended.TrySetResult();
            End();
            return null;
        });
        _ = type.On("LaunchAsync", () =>
        {
            _ = Interlocked.Increment(ref _launches);
            return Task.FromResult(browser);
        });
        _ = made.Set("IsConnected", value: true)
            .On("add_Disconnected", () => null)
            .On("remove_Disconnected", () => null)
            .On("NewContextAsync", () => NewContext?.Invoke() ?? Task.FromResult(context))
            .On("CloseAsync", () =>
            {
                _ = Interlocked.Increment(ref _browserCloses);
                return BrowserClose?.Invoke() ?? Task.CompletedTask;
            });
        _ = bag.On("CloseAsync", () => Task.CompletedTask);
    }

    // The driver, as the start of the host gives it.
    public IPlaywright Playwright { get; }

    // The start of the host: this driver, at once.
    public Func<Task<IPlaywright>> Start => () => Task.FromResult(Playwright);

    // The task of the making of a context, when the test gives it; null: the context comes at once.
    public Func<object>? NewContext { get; set; }

    // The task of the close of the browser, when the test gives it; null: it ends at once.
    public Func<object>? BrowserClose { get; set; }

    // The launches of the browser.
    public int Launches => Volatile.Read(ref _launches);

    // The calls of the close of the browser.
    public int BrowserCloses => Volatile.Read(ref _browserCloses);

    // The calls of the end of the driver.
    public int Disposes => Volatile.Read(ref _disposes);

    // Done when the end of the driver begins.
    public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Done when the end of the driver returns.
    public TaskCompletionSource Left { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // A failure of the making of a context, as a driver that died gives it.
    public static object Dead() =>
        Task.FromException<IBrowserContext>(ProbePage.Failure("Target page, context or browser has been closed"));

    // The end of the driver that blocks returns.
    public void Release() => _release.Set();

    public void Dispose()
    {
        _release.Set();
        _ = SpinWait.SpinUntil(() => Volatile.Read(ref _inEnd) is 0, _leaveWait);
        _release.Dispose();
    }

    // The end of the driver: it holds its thread until the test releases it, when it blocks.
    private void End()
    {
        _ = Interlocked.Increment(ref _inEnd);
        try
        {
            if (_endBlocks)
            {
                _release.Wait(_test);
            }
        }
        finally
        {
            _ = Interlocked.Decrement(ref _inEnd);
            _ = Left.TrySetResult();
        }
    }
}
