using Xunit;

namespace Uicheck.Acuui.Tests;

public sealed class WrapperCacheTests
{
    private const string Origin = "http://127.0.0.1:1";

    private static ScreenWrapper Wrapper() => ScreenWrapper.Parse("{}")!;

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

        ScreenWrapper? first = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        ScreenWrapper? second = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");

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

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "bb");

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

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        _ = await cache.GetAsync(Origin, "AR301000", async () => await FetchAsync(), "aa");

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

        _ = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        _ = await cache.GetAsync("http://127.0.0.1:2", "SO301000", async () => await FetchAsync(), "aa");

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

        ScreenWrapper? failed = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        ScreenWrapper? retried = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");
        ScreenWrapper? kept = await cache.GetAsync(Origin, "SO301000", async () => await FetchAsync(), "aa");

        Assert.Null(failed);
        Assert.NotNull(retried);
        Assert.Same(retried, kept);
        Assert.Equal(2, fetches);
    }
}
