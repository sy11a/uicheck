using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// The helpers of a parked test on a screen of the layer: the addresses of the layer give the same answer
// lines as the commands of the host.
[Collection(ParkedSerial.Name)]
public sealed class ParkedReplayAcuuiTests(ParkedAcuuiLab fixture) : IClassFixture<ParkedAcuuiLab>
{
    private readonly ParkedWorld _world = fixture.World;
    private readonly LabHost _lab = fixture.World.Lab;

    [Fact]
    public async Task Open_ByScreenId_OpensTheScreenOfTheLayerAsync()
    {
        const string session = "acuui-open";
        HostReply host = await _lab.AskAsync(session, "open", "SO301000");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        await run.Test.OpenAsync("SO301000");

        Assert.Equal(0, host.Code);
        await run.Test.ExpectGetAsync("p\"Open\"", "Order.Status");
    }

    // Two labs of the layer are two origins in one process: each site resolves its own fields (one layer
    // per site, not the origin of the first site for every site).
    [Fact]
    public async Task TwoSitesWithTheLayerAndOtherOrigins_BothResolveTheirFieldsAsync()
    {
        await using ParkedWorld second = await ParkedWorld.StartAsync(acuui: true);
        Assert.NotEqual(_lab.Fixture.BaseAddress.Port, second.Lab.Fixture.BaseAddress.Port);

        await using (ParkedRun first = await ParkedRun.StartAsync(_world))
        {
            await first.Test.OpenAsync("SO301000");
            await first.Test.ExpectGetAsync("p\"Open\"", "Order.Status");
        }

        await using (ParkedRun other = await ParkedRun.StartAsync(second))
        {
            await other.Test.OpenAsync("SO301000");
            await other.Test.ExpectGetAsync("p\"Open\"", "Order.Status");
            await other.Test.ExpectGetAsync("25 rows", "Details");
        }

        await using ParkedRun again = await ParkedRun.StartAsync(_world);
        await again.Test.OpenAsync("SO301000");
        await again.Test.ExpectGetAsync("p\"Open\"", "Order.Status");
    }

    [Fact]
    public async Task Open_ByPath_AScreenPathAndAQueryOpenAPageAsync()
    {
        const string session = "acuui-path";
        _ = await _lab.AskAsync(session, "open", "/screen/AR301000?v=2");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        await run.Test.OpenAsync("/screen/AR301000?v=2");

        await ParkedAssert.ParityOfGetAsync(_lab, session, run.Test, "Invoice.Status");
    }

    [Theory]
    [InlineData("Order.Status")]
    [InlineData("Order.Description")]
    [InlineData("Details[3].Quantity")]
    [InlineData("Details")]
    [InlineData("Details[26].Quantity")]
    [InlineData("Order.Nope")]
    public async Task Get_AFieldACellAndABareGridWord_EqualTheHostLineAsync(string address)
    {
        string session = "acuui-get-" + Guid.NewGuid().ToString("N");
        _ = await _lab.AskAsync(session, "open", "SO301000");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        await ParkedAssert.ParityOfGetAsync(_lab, session, run.Test, address);
    }

    [Fact]
    public async Task Get_TheKnownLinesOfTheLayer_AreTheOnesTheHostGivesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        await run.Test.ExpectGetAsync("p\"37.50\"", "Details[3].Quantity");
        await run.Test.ExpectGetAsync("25 rows", "Details");
        Assert.Equal(
            "unknown field: Order.Nope",
            await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetAsync("p\"x\"", "Order.Nope")));
    }

    [Fact]
    public async Task SetThenGet_AFieldOfTheLayer_EqualsTheHostLineAsync()
    {
        const string session = "acuui-set";
        _ = await _lab.AskAsync(session, "open", "SO301000");
        HostReply set = await _lab.AskAsync(session, "set", "Order.Description", "lab check");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        await run.Test.SetAsync("Order.Description", "lab check");

        HostReply host = await _lab.AskAsync(session, "get", "Order.Description");
        Assert.Equal(0, set.Code);
        Assert.Equal("p\"lab check\"", host.Line);
        await run.Test.ExpectGetAsync(host.Line, "Order.Description");
    }

    [Fact]
    public async Task SetAnUnknownField_FailsWithTheLineOfTheHostAsync()
    {
        const string session = "acuui-set-bad";
        _ = await _lab.AskAsync(session, "open", "SO301000");
        HostReply host = await _lab.AskAsync(session, "set", "Order.Nope", "x");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.SetAsync("Order.Nope", "x"));

        Assert.Equal(1, host.Code);
        Assert.Equal(host.Line, message);
    }

    [Fact]
    public async Task Act_SaveOnTheScreen_ClicksAndTheNetStepSeesTheSaveAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        await run.Test.ActAsync("save");

        await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 200, "p\"Saved\""));
    }

    [Fact]
    public async Task ExpectFresh_OnAFreshScreen_PassesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");

        await run.Test.ExpectFreshAsync();
    }

    [Fact]
    public async Task ExpectFresh_OnTheLabPageWithTheLayer_PassesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");

        await run.Test.ExpectFreshAsync();
    }

    // A current frame that went gives no verdict: the fresh step fails with the line of the cache command of the host.
    [Fact]
    public async Task ExpectFresh_AfterTheCurrentFrameWent_FailsWithFrameGoneAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesShellPath + "SO301000");
        await run.Test.ActAsync("css:#shell-drop");
        await run.Test.FrameAsync("main");
        await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectFreshAsync());

        Assert.Equal("frame gone: cache", message);
    }

    // A deploy moves the build for good, and a page that is opened afterwards is fresh again: the tests
    // of the class that open a page do not care. The host opens its page before the deploy, so that the
    // cache of its browser does not matter.
    [Fact]
    public async Task ExpectFresh_AfterADeploy_FailsWithTheLineAndTheHintsOfTheHostAsync()
    {
        _ = await _lab.AskAsync("fresh-acuui", "open", "SO301000");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("SO301000");
        await run.Test.ExpectFreshAsync();
        await _lab.Fixture.DeployAsync();

        HostReply host = await _lab.AskAsync("fresh-acuui", "cache");
        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectFreshAsync());

        Assert.Equal(1, host.Code);
        Assert.Contains("stale=yes", host.Line, StringComparison.Ordinal);
        Assert.Contains("; hints: ", host.Line, StringComparison.Ordinal);
        Assert.Contains("Reset Caches", message, StringComparison.Ordinal);
        Assert.Equal(ParkedAssert.CacheVerdict(host.Line), ParkedAssert.CacheVerdict(message));
        Assert.Equal(ParkedAssert.CacheHints(host.Line), ParkedAssert.CacheHints(message));
    }
}
