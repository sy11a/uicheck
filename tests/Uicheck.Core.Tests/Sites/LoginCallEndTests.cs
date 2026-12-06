using System.Diagnostics;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The end of the driver of Playwright on a fake driver: the end runs on a thread of its own, never on a thread of the
// pool, so a driver that never leaves holds no thread of the pool; its task never fails, a dispose that throws
// included. The wait of a dispose (EndDriver) gives up after its bound and says so (false), and a dispose that ends,
// or throws, counts as an end (true). The end of the login (EndAsync) gives up a driver that does not leave within
// its bound and stands, never fails on a dispose that throws, and a stopped command waits a moment (1 s) at most for
// the end before its stop goes up. The bounds run on the system clock, so each test waits its bound for real.
public sealed class LoginCallEndTests
{
    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 60_000;

    // The bound a test gives the wait for the end.
    private static readonly TimeSpan _bound = TimeSpan.FromSeconds(1);

    // How long past its bound a wait may still take on a loaded machine.
    private static readonly TimeSpan _slack = TimeSpan.FromSeconds(8);

    // How early a timer may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // The dispose of the driver blocks: the wait gives up after its bound and answers false; the dispose ran once, on a
    // thread that is not one of the pool.
    [Fact(Timeout = Limit)]
    public async Task EndDriver_TheDisposeBlocks_IsFalseAfterTheBound_AndTakesNoThreadOfThePoolAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ManualResetEventSlim release = new();
        TaskCompletionSource<bool> onPool = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDriver driver = new()
        {
            Ending = () =>
            {
                _ = onPool.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);
                release.Wait(ct);
            },
        };
        Stopwatch watch = Stopwatch.StartNew();
        bool ended;
        try
        {
            ended = LoginCall.EndDriver(driver.Playwright, _bound);
        }
        finally
        {
            // The end that was given up returns once the test is done with it.
            release.Set();
        }

        TimeSpan took = watch.Elapsed;
        Assert.False(ended);
        Assert.False(await onPool.Task.WaitAsync(ct));
        Assert.Equal(1, driver.Disposes);
        Assert.InRange(took, _bound - _tick, _bound + _slack);
    }

    // The dispose of the driver returns: the wait answers true well within its bound.
    [Fact]
    public void EndDriver_TheDisposeReturns_IsTrue()
    {
        FakeDriver driver = new();
        Stopwatch watch = Stopwatch.StartNew();

        bool ended = LoginCall.EndDriver(driver.Playwright, TimeSpan.FromSeconds(30));

        Assert.True(ended);
        Assert.Equal(1, driver.Disposes);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }

    // The dispose of the driver throws: that is an end too, and the wait answers true without the failure.
    [Fact]
    public void EndDriver_TheDisposeThrows_IsTrueAndThrowsNothing()
    {
        FakeDriver driver = new() { Ending = () => throw new InvalidOperationException("the driver is gone") };

        bool ended = LoginCall.EndDriver(driver.Playwright, TimeSpan.FromSeconds(30));

        Assert.True(ended);
        Assert.Equal(1, driver.Disposes);
    }

    // The dispose of the driver throws: the task of the end completes without a fault.
    [Fact(Timeout = Limit)]
    public async Task EndDriverAsync_TheDisposeThrows_NeverFaultsAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeDriver driver = new() { Ending = () => throw new InvalidOperationException("the driver is gone") };

        Task end = LoginCall.EndDriverAsync(driver.Playwright);
        await end.WaitAsync(ct);

        Assert.True(end.IsCompletedSuccessfully);
        Assert.Equal(1, driver.Disposes);
    }

    // The dispose of the driver blocks: the task of the end returns to its caller at once, its dispose runs on a
    // thread that is not one of the pool, and the end completes without a fault once the dispose returns.
    [Fact(Timeout = Limit)]
    public async Task EndDriverAsync_TheDisposeBlocks_ReturnsAtOnce_OnAThreadOfItsOwnAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ManualResetEventSlim release = new();
        TaskCompletionSource<bool> onPool = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDriver driver = new()
        {
            Ending = () =>
            {
                _ = onPool.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);
                release.Wait(ct);
            },
        };
        Stopwatch watch = Stopwatch.StartNew();
        Task end;
        bool onPoolThread;
        bool doneWhileBlocked;
        try
        {
            end = LoginCall.EndDriverAsync(driver.Playwright);
            onPoolThread = await onPool.Task.WaitAsync(ct);
            doneWhileBlocked = end.IsCompleted;
        }
        finally
        {
            release.Set();
        }

        await end.WaitAsync(ct);
        Assert.False(onPoolThread);
        Assert.False(doneWhileBlocked);
        Assert.True(end.IsCompletedSuccessfully);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }

    // The end of the login: a dispose that blocks is given up after the bound, and the end stands without a failure.
    [Fact(Timeout = Limit)]
    public async Task EndAsync_TheDisposeBlocks_IsGivenUpAfterTheBoundAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ManualResetEventSlim release = new();
        FakeDriver driver = new() { Ending = () => release.Wait(ct) };
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            await LoginCall.EndAsync(driver.Playwright, _bound, ct);
        }
        finally
        {
            release.Set();
        }

        TimeSpan took = watch.Elapsed;
        Assert.Equal(1, driver.Disposes);
        Assert.InRange(took, _bound - _tick, _bound + _slack);
    }

    // The end of the login: a dispose that throws never fails it.
    [Fact(Timeout = Limit)]
    public async Task EndAsync_TheDisposeThrows_ThrowsNothingAsync()
    {
        FakeDriver driver = new() { Ending = () => throw new InvalidOperationException("the driver is gone") };

        await LoginCall.EndAsync(driver.Playwright, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(1, driver.Disposes);
    }

    // The end of the login, stopped while the dispose blocks: the stop goes up once the end had its moment (1 s), long
    // before the bound of the end.
    [Fact(Timeout = Limit)]
    public async Task EndAsync_StoppedWhileTheDisposeBlocks_GoesUpAfterTheMomentOfTheEndAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using ManualResetEventSlim release = new();
        TimeSpan stopAfter = TimeSpan.FromMilliseconds(300);
        FakeDriver driver = new() { Ending = () => release.Wait(ct) };
        Stopwatch watch = Stopwatch.StartNew();
        stop.CancelAfter(stopAfter);
        try
        {
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await LoginCall.EndAsync(driver.Playwright, TimeSpan.FromSeconds(30), stop.Token));
        }
        finally
        {
            release.Set();
        }

        TimeSpan took = watch.Elapsed;
        Assert.Equal(1, driver.Disposes);
        Assert.InRange(took, stopAfter + LoginCall.StoppedEnd - _tick, stopAfter + LoginCall.StoppedEnd + _slack);
    }
}
