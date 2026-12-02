using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// The tab helper of a parked test, as park writes it (the words of the step): the pages the context of the test opens
// are tabs as in a session of the host, and the steps work on the current one. Fails without the tab helper.
[Collection(ParkedSerial.Name)]
public sealed class ParkedReplayTabTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string NoPage = "no page: OpenAsync comes first";

    private readonly ParkedWorld _world = fixture.World;
    private readonly LabHost _lab = fixture.World.Lab;

    // A popup the page opened is the next tab: a switch reads it, a switch back reads the first page again.
    [Fact]
    public async Task Tab_SwitchToAPopupAndBack_ReadsEachTabAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.TabsPath);
        await run.Test.ActAsync("css:#open");

        await run.Test.TabAsync("t2");
        await run.Test.ExpectGetAsync("p\"child open\"", "css:#who");
        await run.Test.TabAsync("1");

        await run.Test.ExpectGetAsync("p\"main\"", "css:#who");
    }

    // A new tab of a target is current until a switch; a close of it leaves the first tab current.
    [Fact]
    public async Task Tab_NewAndClose_ReplayAsTheHostDoesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.TabsPath);

        await run.Test.TabAsync("new", FixtureServer.TabsPath);
        await run.Test.ActAsync("css:#bump");
        await run.Test.ExpectGetAsync("p\"1\"", "css:#count");
        await run.Test.TabAsync("t1");
        await run.Test.ExpectGetAsync("p\"0\"", "css:#count");
        await run.Test.TabAsync("close", "t2");

        await run.Test.ExpectGetAsync("p\"main\"", "css:#who");
    }

    // A tab that is not open and words the command does not take fail the step with the line the host answers.
    [Theory]
    [InlineData("t9")]
    [InlineData("close|t1")]
    [InlineData("t0")]
    [InlineData("close|x")]
    public async Task Tab_ARefusedStep_FailsWithTheLineOfTheHostAsync(string words)
    {
        string[] args = words.Split('|');
        string session = "replay-tab-bad-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await _lab.AskAsync(session, "open", FixtureServer.TabsPath)).Code);
        HostReply host = await _lab.AskAsync(session, ["tab", .. args]);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.TabsPath);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.TabAsync(args));

        Assert.NotEqual(0, host.Code);
        Assert.Equal(host.Line, message);
        await run.Test.ExpectGetAsync("p\"main\"", "css:#who");
    }

    // Before an open there are no tabs.
    [Fact]
    public async Task Tab_BeforeOpen_FailsWithNoPageAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        Assert.Equal(NoPage, await ParkedAssert.FailureAsync(async () => await run.Test.TabAsync("t1")));
    }
}
