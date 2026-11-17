using System.Diagnostics;
using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #126: get <grid> counts only the data rows of the grid's own table. TS301000 of the fixture has the shapes of a
// real screen: Transactions (tab Details, open) is a Modern UI grid (table.grid-content-table, rows tr[data-index])
// with buffers, a new row, a row template and a footer table besides its 10 data rows; Lines is the generic shape (a
// group row of th, a nested grid, a tfoot row besides its 4 data rows); Packages is on the closed tab Shipping, Taxes
// and Discounts both on the closed tab Totals; Allocations reloads itself on a button.
public sealed class AcuuiGridRowsTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "TS301000");
        Assert.Equal(0, open.Code);
    }

    [Fact]
    public async Task Get_ARealShapedGrid_CountsOnlyItsDataRowsAsync()
    {
        await OpenAsync("g-modern");

        HostReply get = await _lab.AskAsync("g-modern", "get", "Transactions");

        Assert.Equal(0, get.Code);
        Assert.Equal("10 rows", get.Line);
    }

    [Fact]
    public async Task Get_AGenericGrid_CountsTheRowsWithACellOfItsOwnTableOnlyAsync()
    {
        await OpenAsync("g-generic");

        HostReply get = await _lab.AskAsync("g-generic", "get", "Lines");

        Assert.Equal(0, get.Code);
        Assert.Equal("4 rows", get.Line);
    }

    // Details is the tab of the view Transactions: get on the tab gives the rows of its one grid.
    [Fact]
    public async Task Get_TheLabelOfATab_GivesTheRowsOfItsGridAsync()
    {
        await OpenAsync("g-tab");

        HostReply tab = await _lab.AskAsync("g-tab", "get", "Details");

        Assert.Equal(0, tab.Code);
        Assert.Equal("10 rows", tab.Line);
    }

    [Fact]
    public async Task Get_ATabWithTwoGrids_NamesThem_Exit2Async()
    {
        await OpenAsync("g-two");

        HostReply tab = await _lab.AskAsync("g-two", "get", "Totals");

        Assert.Equal(2, tab.Code);
        Assert.Equal("2 grids in tab Totals: Taxes, Discounts (get <view>)", tab.Line);
    }

    [Theory]
    [InlineData("Packages")]
    [InlineData("Shipping")]
    public async Task Get_AGridOnAClosedTab_IsNotShownWithItsTab_Exit1Async(string word)
    {
        string s = "g-closed-" + word;
        await OpenAsync(s);

        HostReply get = await _lab.AskAsync(s, "get", word);

        Assert.Equal(1, get.Code);
        Assert.Equal("not shown: " + word + " on tab p\"Shipping\" (act Shipping)", get.Line);
    }

    // Once its tab is open, the grid is counted; the grid of the tab that closed is not shown any more.
    [Fact]
    public async Task Get_AfterActTab_CountsTheGridAndTheOtherTabIsClosedAsync()
    {
        await OpenAsync("g-switch");

        HostReply act = await _lab.AskAsync("g-switch", "act", "Shipping");
        HostReply packages = await _lab.AskAsync("g-switch", "get", "Packages");
        HostReply details = await _lab.AskAsync("g-switch", "get", "Details");

        Assert.Equal(0, act.Code);
        Assert.Equal("3 rows", packages.Line);
        Assert.Equal(1, details.Code);
        Assert.Equal("not shown: Details on tab p\"Details\" (act Details)", details.Line);
    }

    // The grid reloads for 3 s, with its loader shown or with no row and no empty message: get waits for the rows.
    [Theory]
    [InlineData("reload-loading")]
    [InlineData("reload-pending")]
    public async Task Get_AGridThatStillLoads_WaitsForItsRowsAsync(string button)
    {
        string s = "g-" + button;
        await OpenAsync(s);
        HostReply before = await _lab.AskAsync(s, "get", "Allocations");

        HostReply reload = await _lab.AskAsync(s, "act", "css:#" + button);
        HostReply after = await _lab.AskAsync(s, "get", "Allocations");

        Assert.Equal("2 rows", before.Line);
        Assert.Equal(0, reload.Code);
        Assert.Equal(0, after.Code);
        Assert.Equal("6 rows", after.Line);
    }

    // A loader that never goes: the wait ends after 5 s with the rows it has and a timeout.
    [Fact]
    public async Task Get_AGridThatNeverStopsLoading_IsATimeoutAfterFiveSecondsAsync()
    {
        await OpenAsync("g-stuck");
        _ = await _lab.AskAsync("g-stuck", "act", "css:#reload-stuck");
        Stopwatch watch = Stopwatch.StartNew();

        HostReply get = await _lab.AskAsync("g-stuck", "get", "Allocations");
        TimeSpan took = watch.Elapsed;

        Assert.Equal(4, get.Code);
        Assert.Equal("0 rows (still loading after 5s)", get.Line);
        Assert.True(
            took >= TimeSpan.FromSeconds(4.5),
            "the get took " + took.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }

    // An empty grid that shows its empty message is not loading: no rows, at once.
    [Fact]
    public async Task Get_AnEmptyGridWithItsMessage_IsZeroRowsAsync()
    {
        await OpenAsync("g-empty");
        _ = await _lab.AskAsync("g-empty", "act", "css:#reload-empty");

        HostReply get = await _lab.AskAsync("g-empty", "get", "Allocations");

        Assert.Equal(0, get.Code);
        Assert.Equal("0 rows", get.Line);
    }
}
