using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The find sees the items of a toolbar or a menu (plain list items with no accessible name) by the text they show, keeps the
// data rows of a grid out while anything else matches, and answers the element, never the text line of the snapshot.
public sealed class ToolbarFindTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(TimeSpan.FromSeconds(40), TimeProvider.System, Ct);
        return reply;
    }

    private async Task OpenAsync(string session, string path)
    {
        HostReply open = await AskAsync(session, "open", path);
        Assert.True(open.Code is 0, open.Line);
    }

    [Fact]
    public async Task Find_AToolbarItemByItsText_ReturnsTheItemAndActClicksItAsync()
    {
        await OpenAsync("tb", FixtureServer.ToolbarFindPath);

        HostReply find = await AskAsync("tb", "find", "Remove");
        HostReply act = await AskAsync("tb", "act", "ref:e1");

        Assert.Equal(0, find.Code);
        Assert.Equal("1 match: listitem p\"Remove\" e1", find.Line);
        Assert.Equal(0, act.Code);
        Assert.Equal("p\"Remove\"", (await AskAsync("tb", "get", "css:#hit")).Line);
    }

    [Fact]
    public async Task Find_AWordOfAToolbarAndOfGridRows_KeepsTheRowsOutAsync()
    {
        await OpenAsync("tb-rows", FixtureServer.ToolbarFindPath);

        HostReply find = await AskAsync("tb-rows", "find", "Modify");
        HostReply act = await AskAsync("tb-rows", "act", "ref:e1");

        Assert.Equal("1 match: listitem p\"Modify\" e1", find.Line);
        Assert.Equal(0, act.Code);
        Assert.Equal("p\"Modify\"", (await AskAsync("tb-rows", "get", "css:#hit")).Line);
    }

    [Fact]
    public async Task Find_AnItemOfAnOpenMenu_ReturnsTheItemAsync()
    {
        await OpenAsync("menu", FixtureServer.ToolbarFindPath);

        HostReply find = await AskAsync("menu", "find", "Import");
        HostReply act = await AskAsync("menu", "act", "ref:e1");

        Assert.Equal("1 match: listitem p\"Import\" e1", find.Line);
        Assert.Equal(0, act.Code);
        Assert.Equal("p\"Import\"", (await AskAsync("menu", "get", "css:#hit")).Line);
    }

    [Fact]
    public async Task Find_AWordOnlyTheGridRowsHold_ReportsTheGridTextAsync()
    {
        await OpenAsync("grid", FixtureServer.GridFindPath);

        HostReply find = await AskAsync("grid", "find", "Zebra");

        Assert.Equal(0, find.Code);
        Assert.StartsWith("2 matches: listitem p\"Zebra one\" e1", find.Line, StringComparison.Ordinal);
        Assert.Contains("listitem p\"Zebra two\" e2", find.Line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Archive")]
    [InlineData("Duplicate")]
    public async Task Find_ATextLineRightUnderAnItem_ReturnsTheItemNeverTheLineAsync(string word)
    {
        string session = "value-" + word;
        await OpenAsync(session, FixtureServer.ValueFindPath);

        HostReply find = await AskAsync(session, "find", word);
        HostReply act = await AskAsync(session, "act", "ref:e1");

        Assert.True(find.Code is 0, find.Line);
        Assert.StartsWith("1 match: listitem ", find.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("text ", find.Line, StringComparison.Ordinal);
        Assert.True(act.Code is 0, act.Line);
        Assert.Equal("p\"" + word + "\"", (await AskAsync(session, "get", "css:#hit")).Line);
    }
}
