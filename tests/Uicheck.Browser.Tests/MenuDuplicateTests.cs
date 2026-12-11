using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// menu against the click menu of the menus lab that repeats names: Reports (Reports, Export, Export), the link Help. Of
// two items of one level the first of the page is acted on; an item named like one of a level before it is acted on at its
// own level; a segment never matches an item of a level before its own.
public sealed class MenuDuplicateTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await AskAsync(_lab, session, "open", FixtureServer.MenuDupClickPath);
        Assert.True(open.Code is 0, open.Line);
    }

    private async Task<(string Line, int Code)> MenuAsync(string session, string path)
    {
        HostReply reply = await AskAsync(_lab, session, "menu", path);
        return (Own(reply.Line), reply.Code);
    }

    private async Task<string> HitAsync(string session) => Own((await AskAsync(_lab, session, "get", "css:#hit")).Line);

    // Two items of one level with one name: the walk lands on the first of the page, the leaf keyed Export1.
    [Fact]
    public async Task Menu_TwoItemsOfALevelWithOneName_ActsOnTheFirstAsync()
    {
        const string s = "menu-dup-first";
        await OpenAsync(s);

        Assert.Equal(("menu path ok (2)", 0), await MenuAsync(s, "Reports > Export"));
        Assert.Equal("p\"Reports/Export1\"", await HitAsync(s));
    }

    // A name at the top and in the submenu: the second segment acts on the submenu's item (the leaf keyed Inner), not on
    // the top item that is still on the page.
    [Fact]
    public async Task Menu_ANameAtTwoLevels_ActsOnTheItemOfItsOwnLevelAsync()
    {
        const string s = "menu-dup-levels";
        await OpenAsync(s);

        Assert.Equal(("menu path ok (2)", 0), await MenuAsync(s, "reports > REPORTS"));
        Assert.Equal("p\"Reports/Inner\"", await HitAsync(s));
    }

    // The link of the top level stays on the page behind the open submenu, yet a segment of the second level never matches
    // it: the walk stops there, with the items of the submenu alone.
    [Fact]
    public async Task Menu_AnItemOfAnEarlierLevel_IsNeverMatchedAtALaterOneAsync()
    {
        const string s = "menu-dup-earlier";
        await OpenAsync(s);

        Assert.Equal(
            ("menu stopped at \"Help\" (1 of 2), items: p\"Reports\", p\"Export\", p\"Export\"", 1),
            await MenuAsync(s, "Reports > Help"));
        Assert.Equal("p\"none\"", await HitAsync(s));
    }
}
