using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #143 in the core: without a layer, or with a layer that keeps the default of LabeledAsync, a label the page
// does not tie to its control finds nothing, and a find answers the snapshot matches only, as it always did.
public sealed class CoreLabeledMatchTests
{
    [Fact]
    public async Task FindAndAddress_WithoutALayer_GetNoFieldLinesAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: false);

        await AssertNoFieldLinesAsync(lab);
    }

    [Fact]
    public async Task FindAndAddress_WithALayerThatKeepsTheDefault_GetNoFieldLinesAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new DefaultReadyLayer()));

        await AssertNoFieldLinesAsync(lab);
    }

    private static async Task AssertNoFieldLinesAsync(LabHost lab)
    {
        HostReply open = await lab.AskAsync("c", "open", lab.Url("/screen/FV301000").AbsoluteUri);
        HostReply find = await lab.AskAsync("c", "find", "Ship Via");
        HostReply get = await lab.AskAsync("c", "get", "Ship Via");
        HostReply ship = await lab.AskAsync("c", "find", "Ship");
        HostReply shipTo = await lab.AskAsync("c", "get", "Ship");

        Assert.Equal(0, open.Code);
        Assert.Equal(1, find.Code);
        Assert.Equal("0 matches: \"Ship Via\"", find.Line);
        Assert.Equal(1, get.Code);
        Assert.Equal("0 matches: \"Ship Via\"", get.Line);
        Assert.Equal(0, ship.Code);
        Assert.Equal("1 match: textbox p\"Ship To\" e1", ship.Line);
        Assert.Equal(0, shipTo.Code);
        Assert.Equal("p\"Main Office\"", shipTo.Line);
    }
}
