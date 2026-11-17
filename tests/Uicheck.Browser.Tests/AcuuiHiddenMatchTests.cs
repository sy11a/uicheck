using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #125: when nothing the page shows matches, find and a plain-text address name the hidden match and the closed
// tab that holds it, read-only (no tab is opened), exit 1; act <tab> clicks the header of the tab. TS301000 of the
// fixture has the tab headers of a real screen (no role, the id of the tab in tabid): Details open; Shipping (Ship
// Via, Ship Date, Freight Terms) and Totals (Freight Total) closed; Approvals (Approver) closed with its header hidden;
// Internal Note hidden on no tab; Ship To shown on the summary.
public sealed class AcuuiHiddenMatchTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string ShipViaHidden = "0 visible; 1 hidden: p\"Ship Via\" on tab p\"Shipping\" (act Shipping)";

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "TS301000");
        Assert.Equal(0, open.Code);
    }

    [Fact]
    public async Task Find_AFieldOnAClosedTab_NamesItAndItsTab_Exit1Async()
    {
        await OpenAsync("h-one");

        HostReply find = await _lab.AskAsync("h-one", "find", "Ship Via");

        Assert.Equal(1, find.Code);
        Assert.Equal(ShipViaHidden, find.Line);
    }

    // Read-only: the find opened no tab, so a second find gives the same answer, and the grid of the tab is still not
    // shown.
    [Fact]
    public async Task Find_HiddenMatch_OpensNoTabAsync()
    {
        await OpenAsync("h-readonly");

        HostReply first = await _lab.AskAsync("h-readonly", "find", "Ship Via");
        HostReply second = await _lab.AskAsync("h-readonly", "find", "Ship Via");
        HostReply grid = await _lab.AskAsync("h-readonly", "get", "Packages");

        Assert.Equal(ShipViaHidden, first.Line);
        Assert.Equal(ShipViaHidden, second.Line);
        Assert.Equal(1, grid.Code);
        Assert.StartsWith("not shown: Packages", grid.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_SeveralHiddenMatchesOnTwoTabs_NamesEachWithItsTabAsync()
    {
        await OpenAsync("h-many");

        HostReply find = await _lab.AskAsync("h-many", "find", "Freight");

        Assert.Equal(1, find.Code);
        Assert.Equal(
            "0 visible; 2 hidden: p\"Freight Terms\" on tab p\"Shipping\" (act Shipping); p\"Freight Total\" on tab p\"Totals\" (act Totals)",
            find.Line);
    }

    [Fact]
    public async Task Find_HiddenOnATabWhoseHeaderIsNotShown_SaysSoInsteadOfAnActAsync()
    {
        await OpenAsync("h-header");

        HostReply find = await _lab.AskAsync("h-header", "find", "Approver");

        Assert.Equal(1, find.Code);
        Assert.Equal("0 visible; 1 hidden: p\"Approver\" on tab p\"Approvals\" (tab header not shown)", find.Line);
    }

    [Fact]
    public async Task Find_HiddenOnNoTab_SaysNotOnATabAsync()
    {
        await OpenAsync("h-notab");

        HostReply find = await _lab.AskAsync("h-notab", "find", "Internal Note");

        Assert.Equal(1, find.Code);
        Assert.Equal("0 visible; 1 hidden: p\"Internal Note\" (not on a tab)", find.Line);
    }

    [Fact]
    public async Task Find_NothingShownNorHidden_IsZeroMatches_Exit1Async()
    {
        await OpenAsync("h-none");

        HostReply find = await _lab.AskAsync("h-none", "find", "zzz-nothing-like-this");

        Assert.Equal(1, find.Code);
        Assert.Equal("0 matches: \"zzz-nothing-like-this\"", find.Line);
    }

    // Ship To is shown, Ship Via and Ship Date are hidden: the shown match is the answer, the hidden ones are not named.
    [Fact]
    public async Task Find_AShownMatch_WinsOverTheHiddenOnes_Exit0Async()
    {
        await OpenAsync("h-wins");

        HostReply find = await _lab.AskAsync("h-wins", "find", "Ship");

        Assert.Equal(0, find.Code);
        Assert.Contains("p\"Ship To\"", find.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", find.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("Ship Via", find.Line, StringComparison.Ordinal);
    }

    // A plain-text address resolves like find: the same answer, exit 1, and nothing is set or clicked.
    [Theory]
    [InlineData("get")]
    [InlineData("act")]
    public async Task Address_PlainTextOfAHiddenField_NamesItAndItsTab_Exit1Async(string command)
    {
        string s = "h-addr-" + command;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, command, "Ship Via");

        Assert.Equal(1, reply.Code);
        Assert.Equal(ShipViaHidden, reply.Line);
    }

    [Fact]
    public async Task Address_PlainTextOfSeveralHiddenFields_NamesThemAll_Exit1Async()
    {
        await OpenAsync("h-addr-many");

        HostReply reply = await _lab.AskAsync("h-addr-many", "get", "Freight");

        Assert.Equal(1, reply.Code);
        Assert.StartsWith("0 visible; 2 hidden: ", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Address_PlainTextOfAShownField_StillReadsIt_Exit0Async()
    {
        await OpenAsync("h-addr-shown");

        HostReply reply = await _lab.AskAsync("h-addr-shown", "get", "Ship To");

        Assert.Equal(0, reply.Code);
        Assert.Equal("p\"Main Office\"", reply.Line);
    }

    // The act word of the answer opens the tab: then the field is shown and found.
    [Fact]
    public async Task ActTab_ClicksTheTabHeader_ThenTheFieldIsShownAsync()
    {
        await OpenAsync("h-act");

        HostReply act = await _lab.AskAsync("h-act", "act", "Shipping");
        HostReply find = await _lab.AskAsync("h-act", "find", "Ship Via");
        HostReply get = await _lab.AskAsync("h-act", "get", "Ship Via");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked Shipping", act.Line);
        Assert.Equal(0, find.Code);
        Assert.StartsWith("1 match: textbox p\"Ship Via\"", find.Line, StringComparison.Ordinal);
        Assert.Equal("p\"FEDEX-GROUND\"", get.Line);
    }

    // The tab is named by its caption in any case as well; a word no tab has is left to the core.
    [Theory]
    [InlineData("totals", 0, "clicked totals")]
    [InlineData("NoSuchTab", 1, "0 matches: \"NoSuchTab\"")]
    public async Task ActTab_ByCaptionAnyCase_OrUnknown_AnswersAsync(string word, int code, string line)
    {
        string s = "h-act-" + word;
        await OpenAsync(s);

        HostReply act = await _lab.AskAsync(s, "act", word);

        Assert.Equal(code, act.Code);
        Assert.Equal(line, act.Line);
    }
}
