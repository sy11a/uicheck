using Microsoft.Playwright;
using Uicheck.Core.Tests.Browser;

namespace Uicheck.Core.Tests.Sites;

// A driver of Playwright without a browser, as the login starts it: its Chromium launches a browser, the browser makes
// a context, and the context makes the pages the test gives, in order, and gives its state. Each call answers at once
// unless the test gives its task (a held call, or one that never ends). The close of the browser, the end of the
// driver and the let-go of a context are counted.
internal sealed class FakeDriver
{
    private readonly Queue<ProbePage> _pages = new();
    private int _browserCloses;
    private int _contextDisposes;
    private int _disposes;

    public FakeDriver()
    {
        (IPlaywright playwright, FakeBag driver) = FakeBag.Make<IPlaywright>();
        (IBrowserType chromium, FakeBag type) = FakeBag.Make<IBrowserType>();
        (IBrowser browser, FakeBag made) = FakeBag.Make<IBrowser>();
        (IBrowserContext context, FakeBag bag) = FakeBag.Make<IBrowserContext>();
        Playwright = playwright;
        Context = context;
        _ = driver.Set("Chromium", chromium).On("Dispose", () =>
        {
            _ = Interlocked.Increment(ref _disposes);
            _ = Ended.TrySetResult();
            Ending?.Invoke();
            return null;
        });
        _ = type.On("LaunchAsync", () => Task.FromResult(browser));
        _ = made.Set("IsConnected", value: true)
            .On("NewContextAsync", () => NewContext?.Invoke() ?? Task.FromResult(context))
            .On("CloseAsync", () =>
            {
                _ = Interlocked.Increment(ref _browserCloses);
                return BrowserClose?.Invoke() ?? Task.CompletedTask;
            });
        _ = bag.On("NewPageAsync", () => Task.FromResult(_pages.Dequeue().Page))
            .Get("Pages", () => Pages)
            .On("StorageStateAsync", () => StorageState?.Invoke() ?? Task.FromResult(State))
            .On("DisposeAsync", () =>
            {
                _ = Interlocked.Increment(ref _contextDisposes);
                _ = ContextLetGo.TrySetResult();
                return ValueTask.CompletedTask;
            });
    }

    // The driver, as the start of the login gives it.
    public IPlaywright Playwright { get; }

    // The context the browser makes.
    public IBrowserContext Context { get; }

    // The pages of the context, as the sign-in looks at them.
    public IReadOnlyList<IPage> Pages { get; set; } = [];

    // The state of the login the context gives.
    public string State { get; set; } = "{\"cookies\":[],\"origins\":[]}";

    // The task of the making of a context, when the test gives it; null: the context comes at once.
    public Func<object>? NewContext { get; set; }

    // The task of the state of the context, when the test gives it; null: the state comes at once.
    public Func<object>? StorageState { get; set; }

    // The task of the close of the browser, when the test gives it; null: it ends at once.
    public Func<object>? BrowserClose { get; set; }

    // Runs in the end of the driver (it may block); null: the end returns at once.
    public Action? Ending { get; set; }

    // The calls of the close of the browser.
    public int BrowserCloses => Volatile.Read(ref _browserCloses);

    // The calls of the end of the driver.
    public int Disposes => Volatile.Read(ref _disposes);

    // The let-go of a context (DisposeAsync).
    public int ContextDisposes => Volatile.Read(ref _contextDisposes);

    // Done when the driver is ended the first time.
    public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Done when a context is let go the first time.
    public TaskCompletionSource ContextLetGo { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The start of the login: this driver, at once.
    public Func<Task<IPlaywright>> Start => () => Task.FromResult(Playwright);

    // The context makes this page next.
    public FakeDriver Then(ProbePage page)
    {
        _pages.Enqueue(page);
        return this;
    }
}
