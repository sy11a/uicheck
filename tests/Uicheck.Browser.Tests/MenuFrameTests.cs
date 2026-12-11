using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// menu addresses the frame the tab is in: after frame main the menu of the document of iframe#main, after frame top the
// menu of the page that holds it.
public sealed class MenuFrameTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task<(string Line, int Code)> LineAsync(string session, params string[] command)
    {
        HostReply reply = await AskAsync(_lab, session, command);
        return (Own(reply.Line), reply.Code);
    }

    [Fact]
    public async Task Menu_AddressesTheFrameTheTabIsIn_FrameThenTopAsync()
    {
        const string s = "menu-frames";
        Assert.Equal(0, (await AskAsync(_lab, s, "open", FixtureServer.MenuFramedPath)).Code);

        HostReply into = await AskAsync(_lab, s, "frame", "#main");
        Assert.Equal(("frame #main " + Origin(_lab) + FixtureServer.MenuInnerPath, 0), (Own(into.Line), into.Code));
        Assert.Equal(("menu path ok (2)", 0), await LineAsync(s, "menu", "Screen > Save"));
        Assert.Equal(("p\"Screen/Save\"", 0), await LineAsync(s, "get", "css:#hit"));

        Assert.Equal(0, (await AskAsync(_lab, s, "frame", "top")).Code);
        Assert.Equal(("menu path ok (2)", 0), await LineAsync(s, "menu", "Site > Home"));
        Assert.Equal(("p\"Site/Home\"", 0), await LineAsync(s, "get", "css:#hit"));
    }
}
