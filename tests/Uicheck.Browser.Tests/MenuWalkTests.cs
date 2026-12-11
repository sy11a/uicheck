using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// menu against the click menu of the menus lab (File (Open, Recent (Report, Budget)), Edit (Undo), Void (no item), a hidden
// Secret, the link Help): the walk that reaches a leaf (the page shows what the leaf did), the path's own words (split on
// " > ", trimmed, any case), and the stopped line, which names the segment as typed, the levels completed and the items of
// the level the walk stopped at as page text. Each test walks a fresh page in a session of its own.
public sealed class MenuWalkTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await AskAsync(_lab, session, "open", FixtureServer.MenuClickPath);
        Assert.True(open.Code is 0, open.Line);
    }

    private async Task<(string Line, int Code)> MenuAsync(string session, string path)
    {
        HostReply reply = await AskAsync(_lab, session, "menu", path);
        return (Own(reply.Line), reply.Code);
    }

    private async Task<string> HitAsync(string session) => Own((await AskAsync(_lab, session, "get", "css:#hit")).Line);

    // A path of three levels is walked to its leaf: the answer counts the segments and the leaf did its work.
    [Fact]
    public async Task Menu_ClickMenu_ReachesTheLeafAsync()
    {
        const string s = "menu-click-reached";
        await OpenAsync(s);

        Assert.Equal(("menu path ok (3)", 0), await MenuAsync(s, "File > Recent > Budget"));
        Assert.Equal("p\"File/Recent/Budget\"", await HitAsync(s));
    }

    // The words of the path: " > " splits, each segment is trimmed, the case does not matter.
    [Fact]
    public async Task Menu_SegmentsAreSplitTrimmedAndMatchedWithoutCaseAsync()
    {
        const string s = "menu-click-words";
        await OpenAsync(s);

        Assert.Equal(("menu path ok (3)", 0), await MenuAsync(s, "  FILE >   recent   > rEPORT  "));
        Assert.Equal("p\"File/Recent/Report\"", await HitAsync(s));
    }

    // A walk that stops two levels down: k is the levels completed, the segment is echoed as typed, the items are the
    // items of that level, in the order of the page, as page text; the leaf was never acted on.
    [Fact]
    public async Task Menu_MissingDeepItem_StopsWithTheItemsOfItsLevelAsync()
    {
        const string s = "menu-click-stopped";
        await OpenAsync(s);

        Assert.Equal(
            ("menu stopped at \"Absent\" (2 of 3), items: p\"Report\", p\"Budget\"", 1),
            await MenuAsync(s, "File > Recent > Absent"));
        Assert.Equal("p\"none\"", await HitAsync(s));
    }

    // A submenu that shows no item: the walk stops at the next segment and the list is none.
    [Fact]
    public async Task Menu_SubmenuWithoutItems_StopsWithNoneAsync()
    {
        const string s = "menu-click-empty";
        await OpenAsync(s);

        Assert.Equal(
            ("menu stopped at \"Anything\" (1 of 2), items: none", 1),
            await MenuAsync(s, "Void > Anything"));
    }

    // The first level is the page as it is: every visible item of the roles of a menu in the order of the page, the link
    // among them, the hidden button never.
    [Fact]
    public async Task Menu_StoppedAtTheFirstLevel_NamesTheWholePageAsync()
    {
        const string s = "menu-click-level1";
        await OpenAsync(s);

        Assert.Equal(
            ("menu stopped at \"Nope\" (0 of 2), items: p\"File\", p\"Edit\", p\"Void\", p\"Help\"", 1),
            await MenuAsync(s, "Nope > File"));
        Assert.Equal("p\"none\"", await HitAsync(s));
    }
}
