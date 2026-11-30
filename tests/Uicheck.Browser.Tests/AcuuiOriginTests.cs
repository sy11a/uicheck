using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A page of another origin with a /screen/<id> path is not a screen of the layer (fix 1).
public sealed class AcuuiOriginTests
{
    [Fact]
    public async Task ViewField_OnAScreenPathOfAnotherOrigin_IsNotResolvedByTheLayerAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        await using FixtureServer other = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        Assert.NotEqual(lab.Fixture.BaseAddress.Authority, other.BaseAddress.Authority, StringComparer.Ordinal);

        HostReply own = await lab.AskAsync("o", "open", "SO301000");
        HostReply own2 = await lab.AskAsync("o", "get", "Order.Status");
        HostReply foreign = await lab.AskAsync("o", "open", new Uri(other.BaseAddress, "/screen/SO301000").AbsoluteUri);
        HostReply foreignGet = await lab.AskAsync("o", "get", "Order.Status");
        HostReply foreignMap = await lab.AskAsync("o", "map", "SO301000");

        Assert.Equal(0, own.Code);
        Assert.Equal("p\"Open\"", own2.Line);
        Assert.Equal(0, foreign.Code);
        Assert.DoesNotContain("build=", foreign.Line, StringComparison.Ordinal);
        Assert.NotEqual(0, foreignGet.Code);
        Assert.NotEqual("p\"Open\"", foreignGet.Line, StringComparer.Ordinal);
        Assert.DoesNotContain("unknown field", foreignGet.Line, StringComparison.Ordinal);

        // The map command asks the site of the profile, whatever page is open.
        Assert.Equal(0, foreignMap.Code);
    }
}
