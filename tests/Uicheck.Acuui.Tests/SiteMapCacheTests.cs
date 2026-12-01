using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The site map of a layer is read once and kept; one load runs at a time, the cancellation of a waiter does not stop
// it, and a load that failed is not kept, nor run again until it is 10 s old. A miss reads the map again once, unless it
// was read less than 10 s ago. The probed screens are kept per origin.
public sealed class SiteMapCacheTests
{
    private const string Origin = "http://h:1";

    private static readonly Uri _site = new("http://h:1/");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SiteMap Map(string screen)
    {
        return SiteMap.Parse(
            Encoding.UTF8.GetBytes("[{\"screenID\":\"" + screen + "\",\"url\":\"/Main?ScreenId=" + screen + "\"}]"),
            _site)!;
    }

    [Fact]
    public void MinRefreshAge_IsTenSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(10), SiteMapCache.MinRefreshAge);

    [Fact]
    public async Task GetAsync_Twice_LoadsOnceAsync()
    {
        SiteMapCache cache = new(new ManualTime());
        int loads = 0;
        SiteMap map = Map("SO301000");

        SiteMap? first = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(map); }, Token);
        SiteMap? second = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(Map("SO302000")); }, Token);

        Assert.Equal(1, loads);
        Assert.Same(map, first);
        Assert.Same(map, second);
        Assert.Same(map, cache.Loaded);
    }

    // The next load, once the failed one is 10 s old, brings the map.
    [Fact]
    public async Task GetAsync_ALoadThatBroughtNothing_IsNotKeptAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = Map("SO301000");

        SiteMap? failed = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(null); }, Token);
        SiteMap? loadedBefore = cache.Loaded;
        time.Advance(SiteMapCache.MinRefreshAge);
        SiteMap? next = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(map); }, Token);

        Assert.Null(failed);
        Assert.Null(loadedBefore);
        Assert.Same(map, next);
        Assert.Equal(2, loads);
    }

    [Fact]
    public async Task GetAsync_ALoadThatThrew_IsNotKeptAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        SiteMap map = Map("SO301000");

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await cache.GetAsync(() => throw new InvalidOperationException("load"), Token));
        time.Advance(SiteMapCache.MinRefreshAge);
        SiteMap? next = await cache.GetAsync(() => Task.FromResult<SiteMap?>(map), Token);

        Assert.Same(map, next);
    }

    // Runs a load that fails: it brings nothing, or it throws.
    private static async Task FailAsync(SiteMapCache cache, bool threw)
    {
        if (threw)
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await cache.GetAsync(() => throw new InvalidOperationException("load"), Token));
            return;
        }

        Assert.Null(await cache.GetAsync(() => Task.FromResult<SiteMap?>(null), Token));
    }

    // A load that failed less than 10 s ago is not run again: the map is not readable, and the loader is not called.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsync_WithinTenSecondsOfAFailedLoad_CallsNoLoaderAsync(bool threw)
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        await FailAsync(cache, threw);

        SiteMap? atOnce = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(Map("SO301000")); }, Token);
        time.Advance(TimeSpan.FromSeconds(9.9));
        SiteMap? later = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(Map("SO301000")); }, Token);

        Assert.Null(atOnce);
        Assert.Null(later);
        Assert.Null(cache.Loaded);
        Assert.Equal(0, loads);
    }

    // Once the failed load is 10 s old the next caller loads again; a load that fails again starts a new 10 s.
    [Fact]
    public async Task GetAsync_AFailedLoadTenSecondsOld_IsRunAgainAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = Map("SO301000");
        Task<SiteMap?> FailLoadAsync()
        {
            loads++;
            return Task.FromResult<SiteMap?>(null);
        }

        _ = await cache.GetAsync(async () => await FailLoadAsync(), Token);
        time.Advance(SiteMapCache.MinRefreshAge);
        SiteMap? second = await cache.GetAsync(async () => await FailLoadAsync(), Token);
        int afterSecond = loads;
        time.Advance(TimeSpan.FromSeconds(9.9));
        SiteMap? within = await cache.GetAsync(async () => await FailLoadAsync(), Token);
        int afterWithin = loads;
        time.Advance(TimeSpan.FromSeconds(0.1));
        SiteMap? third = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(map); }, Token);

        Assert.Null(second);
        Assert.Null(within);
        Assert.Equal((2, 2), (afterSecond, afterWithin));
        Assert.Same(map, third);
        Assert.Equal(3, loads);
    }

    // A load that brings the map after a failure keeps it: it is given without a load, and a miss reads it again only
    // once the map itself is 10 s old.
    [Fact]
    public async Task GetAsync_ASuccessAfterAFailure_KeepsTheMapAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = Map("SO301000");
        SiteMap newer = Map("SO302000");
        await FailAsync(cache, threw: false);
        time.Advance(SiteMapCache.MinRefreshAge);

        SiteMap? read = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(map); }, Token);
        SiteMap? kept = await cache.GetAsync(() => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);
        SiteMap? young = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);
        time.Advance(SiteMapCache.MinRefreshAge);
        SiteMap? refreshed = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);

        Assert.Same(map, read);
        Assert.Same(map, kept);
        Assert.Same(map, young);
        Assert.Same(newer, refreshed);
        Assert.Equal(2, loads);
    }

    // A load that throws after its only caller stopped waiting: its exception is observed, so no unobserved task
    // exception reaches the scheduler when its tasks are collected.
    [Fact]
    public async Task GetAsync_ALoadThatThrowsAfterItsCallerLeft_LeavesNoUnobservedExceptionAsync()
    {
        InvalidOperationException fault = new("a load that throws after its caller left");
        using UnobservedWatch watch = new(fault);

        await ThrowAfterTheCallerLeftAsync(fault);

        // The load ends on its own thread just after its signal; each round collects what has ended by then and runs the
        // finalizers, which raise the event for a faulted task nobody observed.
        for (int round = 0; round < 10; round++)
        {
            await Task.Yield();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Equal(0, watch.Count);
    }

    // Starts a load that waits, cancels the wait of its only caller, then lets the load throw the fault given. Nothing
    // of it is left referenced when this returns, so its tasks can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ThrowAfterTheCallerLeftAsync(InvalidOperationException fault)
    {
        SiteMapCache cache = new(new ManualTime());
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource throwing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource leave = new();
        async Task<SiteMap?> LoadAsync()
        {
            await gate.Task.WaitAsync(Token);
            throwing.SetResult();
            throw fault;
        }

        Task<SiteMap?> started = cache.GetAsync(async () => await LoadAsync(), leave.Token);
        await leave.CancelAsync();
        bool left = false;
        try
        {
            _ = await started;
        }
        catch (OperationCanceledException)
        {
            left = true;
        }

        Assert.True(left);
        gate.SetResult();
        await throwing.Task.WaitAsync(Token);
    }

    // Two callers at once share one load.
    [Fact]
    public async Task GetAsync_TwoCallersAtOnce_ShareOneLoadAsync()
    {
        SiteMapCache cache = new(new ManualTime());
        TaskCompletionSource<SiteMap?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int loads = 0;
        SiteMap map = Map("SO301000");
        async Task<SiteMap?> LoadAsync()
        {
            _ = Interlocked.Increment(ref loads);
            return await gate.Task.WaitAsync(Token);
        }

        Task<SiteMap?> first = cache.GetAsync(async () => await LoadAsync(), Token);
        Task<SiteMap?> second = cache.GetAsync(async () => await LoadAsync(), Token);
        gate.SetResult(map);

        Assert.Same(map, await first);
        Assert.Same(map, await second);
        Assert.Equal(1, loads);
    }

    // The waiter that started the load goes away: the load runs on, keeps its map, and the next caller gets it.
    [Fact]
    public async Task GetAsync_TheCancelledStarter_DoesNotStopTheLoadAsync()
    {
        SiteMapCache cache = new(new ManualTime());
        TaskCompletionSource<SiteMap?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cancel = new();
        int loads = 0;
        SiteMap map = Map("SO301000");
        async Task<SiteMap?> LoadAsync()
        {
            _ = Interlocked.Increment(ref loads);
            return await gate.Task.WaitAsync(Token);
        }

        Task<SiteMap?> started = cache.GetAsync(async () => await LoadAsync(), cancel.Token);
        Task<SiteMap?> waiting = cache.GetAsync(async () => await LoadAsync(), Token);
        await cancel.CancelAsync();
        bool stopped = false;
        try
        {
            _ = await started;
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }

        Assert.True(stopped);
        gate.SetResult(map);

        Assert.Same(map, await waiting);
        Assert.Same(map, await cache.GetAsync(async () => await LoadAsync(), Token));
        Assert.Equal(1, loads);
    }

    // Counts the unobserved task exceptions that hold the fault given, from its making to its disposal: an unobserved
    // task of another test cannot count.
    private sealed class UnobservedWatch : IDisposable
    {
        private readonly EventHandler<UnobservedTaskExceptionEventArgs> _handler;
        private int _count;

        public UnobservedWatch(Exception fault)
        {
            _handler = (_, args) =>
                _ = Interlocked.Add(ref _count, args.Exception.Flatten().InnerExceptions.Count(inner => ReferenceEquals(inner, fault)));
            TaskScheduler.UnobservedTaskException += _handler;
        }

        public int Count => Volatile.Read(ref _count);

        public void Dispose() => TaskScheduler.UnobservedTaskException -= _handler;
    }

    [Fact]
    public async Task RefreshAsync_AMapReadLessThanTenSecondsAgo_IsNotReadAgainAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = await cache.GetAsync(() => Task.FromResult<SiteMap?>(Map("SO301000")), Token) ?? throw new InvalidOperationException();
        time.Advance(TimeSpan.FromSeconds(9.9));

        SiteMap? refreshed = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(Map("SO302000")); }, Token);

        Assert.Same(map, refreshed);
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task RefreshAsync_AMapTenSecondsOld_IsReadAgainOnceAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = await cache.GetAsync(() => Task.FromResult<SiteMap?>(Map("SO301000")), Token) ?? throw new InvalidOperationException();
        SiteMap newer = Map("SO302000");
        time.Advance(SiteMapCache.MinRefreshAge);

        SiteMap? refreshed = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);
        SiteMap? again = await cache.RefreshAsync(newer, () => { loads++; return Task.FromResult<SiteMap?>(Map("SO303000")); }, Token);

        Assert.Same(newer, refreshed);
        Assert.Same(newer, cache.Loaded);
        // The new read is young: the second miss reads nothing.
        Assert.Same(newer, again);
        Assert.Equal(1, loads);
    }

    // Another caller replaced the map the miss was in: the miss gets the new map without a read of its own.
    [Fact]
    public async Task RefreshAsync_AMapAlreadyReplaced_GivesTheNewMapAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap old = await cache.GetAsync(() => Task.FromResult<SiteMap?>(Map("SO301000")), Token) ?? throw new InvalidOperationException();
        time.Advance(TimeSpan.FromSeconds(11));
        SiteMap newer = await cache.RefreshAsync(old, () => Task.FromResult<SiteMap?>(Map("SO302000")), Token) ?? throw new InvalidOperationException();
        time.Advance(TimeSpan.FromSeconds(11));

        SiteMap? refreshed = await cache.RefreshAsync(old, () => { loads++; return Task.FromResult<SiteMap?>(Map("SO303000")); }, Token);

        Assert.Same(newer, refreshed);
        Assert.Equal(0, loads);
    }

    // A refresh that fails keeps the map read before; the caller of the refresh is told the read failed.
    [Fact]
    public async Task RefreshAsync_AFailedRead_KeepsTheMapReadBeforeAsync()
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        SiteMap map = await cache.GetAsync(() => Task.FromResult<SiteMap?>(Map("SO301000")), Token) ?? throw new InvalidOperationException();
        time.Advance(TimeSpan.FromSeconds(11));

        SiteMap? refreshed = await cache.RefreshAsync(map, () => Task.FromResult<SiteMap?>(null), Token);

        Assert.Null(refreshed);
        Assert.Same(map, cache.Loaded);
        Assert.Same(map, await cache.GetAsync(() => throw new InvalidOperationException("no load expected"), Token));
    }

    // A refresh that failed is not run again for 10 s: the miss is told the map is not readable, without a load, and the
    // map read before stays; once the failure is 10 s old a miss reads again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshAsync_WithinTenSecondsOfAFailedRefresh_CallsNoLoaderAsync(bool threw)
    {
        ManualTime time = new();
        SiteMapCache cache = new(time);
        int loads = 0;
        SiteMap map = await cache.GetAsync(() => Task.FromResult<SiteMap?>(Map("SO301000")), Token) ?? throw new InvalidOperationException();
        SiteMap newer = Map("SO302000");
        time.Advance(SiteMapCache.MinRefreshAge);
        if (threw)
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await cache.RefreshAsync(map, () => throw new InvalidOperationException("load"), Token));
        }
        else
        {
            Assert.Null(await cache.RefreshAsync(map, () => Task.FromResult<SiteMap?>(null), Token));
        }

        SiteMap? atOnce = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);
        time.Advance(TimeSpan.FromSeconds(9.9));
        SiteMap? within = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);
        int afterWithin = loads;
        SiteMap? loadedWithin = cache.Loaded;
        time.Advance(TimeSpan.FromSeconds(0.1));
        SiteMap? after = await cache.RefreshAsync(map, () => { loads++; return Task.FromResult<SiteMap?>(newer); }, Token);

        Assert.Null(atOnce);
        Assert.Null(within);
        Assert.Equal(0, afterWithin);
        Assert.Same(map, loadedWithin);
        Assert.Same(newer, after);
        Assert.Same(newer, cache.Loaded);
        Assert.Equal(1, loads);
    }

    [Fact]
    public void KeepScreen_IsKeptPerOriginAndScreen()
    {
        SiteMapCache cache = new(new ManualTime());

        bool before = cache.IsScreen(Origin, "SO301000");
        cache.KeepScreen(Origin, "SO301000");

        Assert.False(before);
        Assert.True(cache.IsScreen(Origin, "SO301000"));
        Assert.False(cache.IsScreen("http://h:2", "SO301000"));
        Assert.False(cache.IsScreen(Origin, "SO302000"));
    }

    [Fact]
    public void New_NullClock_Throws()
        => Assert.Throws<ArgumentNullException>(() => new SiteMapCache(time: null!));
}
