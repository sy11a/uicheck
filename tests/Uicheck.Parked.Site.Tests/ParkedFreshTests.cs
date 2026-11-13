using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The fresh helper of a parked test: the cache command of the host without arguments judges the page, and
// a page that is not fresh fails the test with the line of the host (decision 0002 B7, B11). The test that
// moves the build of the fixture has a lab of its own. The tests with the layer are in
// ParkedReplayAcuuiTests: the layer of a parked test learns one origin per process.
[Collection(ParkedSerial.Name)]
public sealed class ParkedFreshTests
{
    [Fact]
    public async Task ExpectFresh_OnAFreshShell_PassesAsync()
    {
        await using ParkedWorld world = await ParkedWorld.StartAsync(acuui: false);
        HostReply host = await HostCacheAsync(world);
        await using ParkedRun run = await ParkedRun.StartAsync(world);
        await run.Test.OpenStepAsync("/");

        await run.Test.ExpectFreshStepAsync();

        Assert.Equal(0, host.Code);
        Assert.StartsWith("build=p\"b1\" page=p\"b1\" stale=no ", host.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpectFresh_AfterThePinOfTheShell_FailsWithTheStaleLineOfTheHostAsync()
    {
        await using ParkedWorld world = await ParkedWorld.StartAsync(acuui: false);
        _ = await world.Lab.Fixture.PinShellAsync();
        HostReply host = await HostCacheAsync(world);
        await using ParkedRun run = await ParkedRun.StartAsync(world);
        await run.Test.OpenStepAsync("/");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectFreshStepAsync());

        Assert.Equal(1, host.Code);
        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes ", host.Line, StringComparison.Ordinal);
        Assert.Equal(ParkedAssert.CacheVerdict(host.Line), ParkedAssert.CacheVerdict(message));
        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes from_cache=", message, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpectFresh_OnAPageThatTheBuildLeftBehind_FailsAsync()
    {
        await using ParkedWorld world = await ParkedWorld.StartAsync(acuui: false);
        await using ParkedRun run = await ParkedRun.StartAsync(world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ExpectFreshStepAsync();

        // The build moves on behind the page that is open: the same page is now stale.
        await world.Lab.Fixture.DeployAsync();
        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectFreshStepAsync());

        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes from_cache=", message, StringComparison.Ordinal);
    }

    private static async Task<HostReply> HostCacheAsync(ParkedWorld world)
    {
        _ = await world.Lab.AskAsync("fresh", "open", "/");
        return await world.Lab.AskAsync("fresh", "cache");
    }
}
