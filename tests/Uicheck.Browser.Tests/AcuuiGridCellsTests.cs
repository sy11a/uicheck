using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #147: View[row].Field on a grid with a header table of its own is the cell of the row tr[data-index=row-1] of
// the grid's own content table, at the place of the header th whose key is the field name (exact, else in any case),
// a row selector counted on both sides. GR301000 of the fixture has the markup of the stock qp-grid: the header order
// (Description, InventoryID, uom, Qty, Notes) is not the wrapper order, no cell has a data-field, and two grids inside
// RgLines (one ahead of its header, one in the Notes cell of row 1) have headers with the same keys in other places
// and 4 data rows each. Without the header path every cell of RgLines is not found.
public sealed partial class AcuuiGridCellsTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^\S+ (?<w>\d+)x(?<h>\d+) tokens=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ShotLine { get; }

    private async Task OpenAsync(string session, string screen = "GR301000")
    {
        HostReply open = await _lab.AskAsync(session, "open", screen);
        Assert.Equal(0, open.Code);
    }

    // The first and the last row, columns in other places than in the wrapper; row 2 of Description is the input of
    // its open editor. A grid inside RgLines picked for its header or its rows gives another text.
    [Theory]
    [InlineData("RgLines[1].InventoryID", "AACOMPUT01")]
    [InlineData("RgLines[3].InventoryID", "CABLE02")]
    [InlineData("RgLines[1].Description", "Widget, blue")]
    [InlineData("RgLines[3].Description", "Cable, 2 m")]
    [InlineData("RgLines[2].Description", "Gadget, red")]
    [InlineData("RgLines[3].Qty", "40.00")]
    public async Task Get_ACellOfARealShapedGrid_ReadsTheCellUnderItsHeaderAsync(string address, string value)
    {
        string s = "gc-get-" + address[8] + "-" + address[11..];
        await OpenAsync(s);

        HostReply get = await _lab.AskAsync(s, "get", address);

        Assert.Equal(0, get.Code);
        Assert.Equal("p\"" + value + "\"", get.Line);
    }

    // The grids inside RgLines have rows with the same data-index and headers with the same keys, ahead of the
    // cells of RgLines in the page: none of their cells is the answer.
    [Theory]
    [InlineData("RgLines[2].InventoryID", "AALEGO500")]
    [InlineData("RgLines[3].Description", "Cable, 2 m")]
    public async Task Get_ACellOfAGridWithGridsInside_NeverPicksTheirCellsAsync(string address, string value)
    {
        string s = "gc-nested-" + address[8];
        await OpenAsync(s);

        HostReply get = await _lab.AskAsync(s, "get", address);
        HostReply filters = await _lab.AskAsync(s, "get", "css:#grid-RgFilters table.grid-content-table > tbody > tr[data-index=\"1\"] > td:nth-child(4)");
        HostReply splits = await _lab.AskAsync(s, "get", "css:#grid-RgSplits table.grid-content-table > tbody > tr[data-index=\"2\"] > td:nth-child(3)");

        Assert.Equal(0, get.Code);
        Assert.Equal("p\"" + value + "\"", get.Line);
        Assert.Equal("p\"filter InventoryID 2\"", filters.Line);
        Assert.Equal("p\"split Description 3\"", splits.Line);
    }

    // The header key is uom, the field name of the wrapper UOM.
    [Fact]
    public async Task Get_AColumnWhoseHeaderKeyDiffersInCase_ReadsItsCellAsync()
    {
        await OpenAsync("gc-case");

        HostReply get = await _lab.AskAsync("gc-case", "get", "RgLines[2].UOM");

        Assert.Equal(0, get.Code);
        Assert.Equal("p\"BOX\"", get.Line);
    }

    // Row 2 is the active row: its Description cell holds the input of the open editor, and set writes that input.
    [Fact]
    public async Task Set_ACellWithItsEditorOpen_WritesTheInputOfThatCellAsync()
    {
        await OpenAsync("gc-set");

        HostReply set = await _lab.AskAsync("gc-set", "set", "RgLines[2].Description", "Gadget, green");
        HostReply input = await _lab.AskAsync("gc-set", "get", "css:#grid-RgLines_Description_cell input");
        HostReply get = await _lab.AskAsync("gc-set", "get", "RgLines[2].Description");
        HostReply other = await _lab.AskAsync("gc-set", "get", "RgLines[1].Description");

        Assert.Equal(0, set.Code);
        Assert.Equal("set RgLines[2].Description=\"Gadget, green\"", set.Line);
        Assert.Equal("p\"Gadget, green\"", input.Line);
        Assert.Equal("p\"Gadget, green\"", get.Line);
        Assert.Equal("p\"Widget, blue\"", other.Line);
    }

    // Each column has its width (InventoryID 130 px, Qty 90 px), each cell is 32 px high: the shot is of that cell.
    [Theory]
    [InlineData("RgLines[1].InventoryID", "130x32")]
    [InlineData("RgLines[3].Qty", "90x32")]
    public async Task Shot_ACellOfARealShapedGrid_ShowsThatCellAsync(string address, string size)
    {
        string s = "gc-shot-" + address[8];
        await OpenAsync(s);

        HostReply shot = await _lab.AskAsync(s, "shot", address);

        Assert.Equal(0, shot.Code);
        Match match = ShotLine.Match(shot.Line);
        Assert.True(match.Success, shot.Line);
        Assert.Equal(size, match.Groups["w"].Value + "x" + match.Groups["h"].Value);
    }

    // LotSerialNbr is a column of the wrapper the grid has no header for (the grids inside RgLines have one).
    [Theory]
    [InlineData("get")]
    [InlineData("shot")]
    public async Task Command_AColumnWithoutAHeader_IsColumnNotShown_Exit1Async(string command)
    {
        string s = "gc-hidden-" + command;
        await OpenAsync(s);

        HostReply reply = await _lab.AskAsync(s, command, "RgLines[1].LotSerialNbr");

        Assert.Equal(1, reply.Code);
        Assert.Equal("column not shown: RgLines[1].LotSerialNbr", reply.Line);
    }

    // RgLines renders 3 data rows; the grids inside it have a fourth (data-index 3), which is not a row of RgLines.
    [Fact]
    public async Task Get_ARowPastTheRenderedRows_IsNotFound_Exit1Async()
    {
        await OpenAsync("gc-past");

        HostReply last = await _lab.AskAsync("gc-past", "get", "RgLines[3].InventoryID");
        HostReply past = await _lab.AskAsync("gc-past", "get", "RgLines[4].InventoryID");

        Assert.Equal(0, last.Code);
        Assert.Equal("p\"CABLE02\"", last.Line);
        Assert.Equal(1, past.Code);
        Assert.Equal("not found: RgLines[4].InventoryID", past.Line);
    }

    // The grids of the fixture without a header table keep their cells by data-field (FV301000 FvLines, SO301000
    // Details). This guards the old path; it does not depend on the header path.
    [Theory]
    [InlineData("FV301000", "FvLines[2].Memo", "p\"memo two\"")]
    [InlineData("SO301000", "Details[3].Quantity", "p\"37.50\"")]
    public async Task Get_ACellOfAGridWithoutAHeaderTable_StillReadsByDataFieldAsync(string screen, string address, string value)
    {
        string s = "gc-flat-" + screen;
        await OpenAsync(s, screen);

        HostReply get = await _lab.AskAsync(s, "get", address);

        Assert.Equal(0, get.Code);
        Assert.Equal(value, get.Line);
    }
}
