using Xunit;

namespace Uicheck.Acuui.Tests;

public sealed class WrapperCacheTests
{
    private const string Origin = "http://127.0.0.1:1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ScreenWrapper Wrapper() => ScreenWrapper.Parse("""{"containers":[]}""")!;

    [Fact]
    public async Task GetAsync_SameScreenAndBuild_FetchesOnceAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        ScreenWrapper? first = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        ScreenWrapper? second = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);

        Assert.Equal(1, fetches);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task GetAsync_NewBuild_FetchesAgainAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "bb", Token);

        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task GetAsync_BuildBReplacedA_BuildAFetchesAgainAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "bb", Token);
        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);

        Assert.Equal(3, fetches);
    }

    [Fact]
    public async Task GetAsync_EmptyBuild_IsNeverKeptAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        ScreenWrapper? first = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), string.Empty, Token);
        ScreenWrapper? second = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), string.Empty, Token);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task GetAsync_OtherScreen_FetchesAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        _ = await cache.GetAsync(Origin, "AR301000", async () => await FetchAsync(), "aa", Token);

        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task GetAsync_SameScreenOnTwoOrigins_FetchesTwiceAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(Wrapper());
        }

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        _ = await cache.GetAsync("http://127.0.0.1:2", "SO301000", async () => await FetchAsync(), "aa", Token);

        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task GetAsync_AFailedFetch_IsNotKeptAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        Task<ScreenWrapper?> FetchAsync()
        {
            fetches++;
            return Task.FromResult<ScreenWrapper?>(fetches is 1 ? null : Wrapper());
        }

        ScreenWrapper? failed = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        ScreenWrapper? retried = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        ScreenWrapper? kept = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);

        Assert.Null(failed);
        Assert.NotNull(retried);
        Assert.Same(retried, kept);
        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task GetAsync_ParallelCallsForOneKey_ShareOneFetchAsync()
    {
        WrapperCache cache = new();
        int fetches = 0;
        TaskCompletionSource<ScreenWrapper?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<ScreenWrapper?> FetchAsync()
        {
            _ = Interlocked.Increment(ref fetches);
            return await gate.Task.WaitAsync(Token);
        }

        Task<ScreenWrapper?> a = cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        Task<ScreenWrapper?> b = cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        Task<ScreenWrapper?> c = cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa", Token);
        ScreenWrapper wrapper = Wrapper();
        gate.SetResult(wrapper);

        ScreenWrapper?[] all = await Task.WhenAll(a, b, c);

        Assert.Equal(1, fetches);
        Assert.All(all, w => Assert.Same(wrapper, w));
    }

    [Fact]
    public async Task GetAsync_AWaiterWhoseSharedFetchGaveNull_RetriesOnceWithItsOwnFetchAsync()
    {
        WrapperCache cache = new();
        TaskCompletionSource<ScreenWrapper?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int ownFetches = 0;
        ScreenWrapper wrapper = Wrapper();

        Task<ScreenWrapper?> starter = cache.GetAsync(Origin, "SO301000", async () => await gate.Task.WaitAsync(Token), "aa", Token);
        Task<ScreenWrapper?> waiter = cache.GetAsync(
            Origin,
            "SO301000",
            () =>
            {
                _ = Interlocked.Increment(ref ownFetches);
                return Task.FromResult<ScreenWrapper?>(wrapper);
            },
            "aa",
            Token);
        gate.SetResult(null);

        ScreenWrapper? fromStarter = await starter;
        ScreenWrapper? fromWaiter = await waiter;

        Assert.Null(fromStarter);
        Assert.Same(wrapper, fromWaiter);
        Assert.Equal(1, ownFetches);
    }

    [Fact]
    public async Task GetAsync_ACancelledToken_EndsTheWaitWhileTheFetchHangsAsync()
    {
        WrapperCache cache = new();
        TaskCompletionSource<ScreenWrapper?> hang = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<ScreenWrapper?> call = cache.GetAsync(Origin, "SO301000", async () => await hang.Task.WaitAsync(Token), "aa", cts.Token);
        await cts.CancelAsync();

        OperationCanceledException? cancelled = null;
        try
        {
            _ = await call;
        }
        catch (OperationCanceledException exception)
        {
            cancelled = exception;
        }

        Assert.NotNull(cancelled);
        hang.SetResult(null);
    }
}
