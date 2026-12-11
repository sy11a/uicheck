using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// menu against the menus of the lab whose submenus open while the pointer is over their parent, and on nothing else: the
// walk reaches the leaf, and a name at two levels is acted on at its own level.
public sealed class MenuHoverTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session, string path)
    {
        HostReply open = await AskAsync(_lab, session, "open", path);
        Assert.True(open.Code is 0, open.Line);
    }

    private async Task<(string Line, int Code)> MenuAsync(string session, string path)
    {
        HostReply reply = await AskAsync(_lab, session, "menu", path);
        return (Own(reply.Line), reply.Code);
    }

    private async Task<string> HitAsync(string session) => Own((await AskAsync(_lab, session, "get", "css:#hit")).Line);

    // A click on a parent does nothing on this page; the pointer over it opens its submenu.
    [Fact]
    public async Task Menu_HoverMenu_ReachesTheLeafAsync()
    {
        const string s = "menu-hover-reached";
        await OpenAsync(s, FixtureServer.MenuHoverPath);

        Assert.Equal(("menu path ok (3)", 0), await MenuAsync(s, "File > Recent > Budget"));
        Assert.Equal("p\"File/Recent/Budget\"", await HitAsync(s));
    }

    // The same name at the top and in the submenu: the leaf of the submenu is the one acted on.
    [Fact]
    public async Task Menu_HoverMenu_ANameAtTwoLevels_ActsOnTheItemOfItsOwnLevelAsync()
    {
        const string s = "menu-hover-levels";
        await OpenAsync(s, FixtureServer.MenuDupHoverPath);

        Assert.Equal(("menu path ok (2)", 0), await MenuAsync(s, "Reports > Reports"));
        Assert.Equal("p\"Reports/Inner\"", await HitAsync(s));
    }
}
