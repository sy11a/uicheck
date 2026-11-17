using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #125 in the core: without a layer, or with a layer that keeps the default of HiddenAsync, a find or a
// plain-text address that matches nothing shown is the plain "0 matches" it always was, hidden fields or not.
public sealed class CoreHiddenMatchTests
{
    [Fact]
    public async Task FindAndAddress_WithoutALayer_AreZeroMatchesAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: false);

        await AssertZeroMatchesAsync(lab);
    }

    [Fact]
    public async Task FindAndAddress_WithALayerThatKeepsTheDefault_AreZeroMatchesAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new DefaultReadyLayer()));

        await AssertZeroMatchesAsync(lab);
    }

    private static async Task AssertZeroMatchesAsync(LabHost lab)
    {
        HostReply open = await lab.AskAsync("c", "open", lab.Url("/screen/TS301000").AbsoluteUri);
        HostReply find = await lab.AskAsync("c", "find", "Ship Via");
        HostReply get = await lab.AskAsync("c", "get", "Ship Via");

        Assert.Equal(0, open.Code);
        Assert.Equal(1, find.Code);
        Assert.Equal("0 matches: \"Ship Via\"", find.Line);
        Assert.Equal(1, get.Code);
        Assert.Equal("0 matches: \"Ship Via\"", get.Line);
    }
}
