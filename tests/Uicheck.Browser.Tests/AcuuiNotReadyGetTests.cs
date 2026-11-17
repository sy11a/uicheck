using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A screen that never builds itself (#134), through the resolution of an address: get waits for it as find does.
public sealed class AcuuiNotReadyGetTests
{
    [Fact]
    public async Task OpenThenGet_AScreenThatNeverBuilds_AreTimeoutCode4Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

        HostReply open = await lab.AskAsync("nr-get", "open", "LD302000");
        HostReply get = await lab.AskAsync("nr-get", "get", "css:#edOrder-CustomerName");

        Assert.Equal(4, open.Code);
        Assert.Equal("opened LD302000; screen not ready: LD302000 after 20s", open.Line);
        Assert.Equal(4, get.Code);
        Assert.Equal("screen not ready: LD302000 after 20s", get.Line);
    }
}
