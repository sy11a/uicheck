using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A screen that never builds itself (#134): LD302000 keeps its splash. The bound of the wait is 20 s and the layer
// takes no other, so these tests wait it out (two classes, so that they run side by side).
public sealed class AcuuiNotReadyFindTests
{
    [Fact]
    public async Task OpenThenFind_AScreenThatNeverBuilds_AreTimeoutCode4Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

        HostReply open = await lab.AskAsync("nr-find", "open", "LD302000");
        HostReply find = await lab.AskAsync("nr-find", "find", "Screen is loading");

        Assert.Equal(4, open.Code);
        Assert.Equal("opened LD302000; screen not ready: LD302000 after 20s", open.Line);
        Assert.Equal(4, find.Code);
        Assert.Equal("screen not ready: LD302000 after 20s", find.Line);
    }
}
