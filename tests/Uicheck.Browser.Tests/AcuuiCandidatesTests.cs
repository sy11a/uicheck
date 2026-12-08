using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The overlay of a site over the base table of the layer, through the commands of a host. The grid Transactions of
// TS301000 has 10 data rows and a record counter that ends with 10, so the base answers "10 rows"; an overlay that
// takes the data row of place 0 alone answers 1 row. The reads of the layer take the table of one read each: the rows
// of a read are picked by the build of the page of the read, a composed row that is not there is named in the answer
// by the capability of its id, and a file of the overlay that does not load refuses the command that reads it,
// whatever command it is.
[Collection(nameof(CandidatesAlone))]
public sealed partial class AcuuiCandidatesTests(CandidatesLab fixture) : IClassFixture<CandidatesLab>
{
    // The data row of the overlay that takes the first row of the grid alone: it pins the row of place 0 by the
    // attribute the page carries a value on, and keeps the attribute of the place without one, as the row of the table
    // must (the read writes the place of the row into it).
    private const string FirstRowOnly =
        "\"grids\": { \"rows\": [ { \"id\": \"data-row\", \"selector\": \"tr[data-index='0'][data-index]\" } ] }";

    // A data row whose last attribute carries a value: the reader refuses the whole file at load, for the read writes
    // the place of the row into the attribute it names. The row is on line 4 of the file the fixture writes.
    private const string ValuedRow =
        "\"grids\": { \"rows\": [ { \"id\": \"data-row\", \"selector\": \"tr[data-index='0']\" } ] }";

    private const string ValuedRowRefusal =
        "lab.candidates.json: the row 'data-row' must name an attribute without a value: the read writes the place of the row into it (line 4)";

    // A build of a screen is hexadecimal, so no build starts with this.
    private const string NoBuild = "\"builds\": [\"zzzz\"]";

    // A file of the overlay that is not valid JSON, and the line it refuses with.
    private const string Broken = "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": oops\n}";

    private const string Refusal = "lab.candidates.json: the file is not valid JSON (line 3)";

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("build=p\"(?<build>[0-9a-f]{8})\"", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex BuildOfOpen { get; }

    // Opens a screen with no overlay and gives the line of the open.
    private async Task<string> OpenAsync(string session, string screen = "TS301000")
    {
        fixture.Remove();
        HostReply open = await _lab.AskAsync(session, "open", screen);
        Assert.Equal(0, open.Code);
        return open.Line;
    }

    private async Task<HostReply> RowsAsync(string session)
    {
        HostReply get = await _lab.AskAsync(session, "get", "Transactions");
        return get;
    }

    [Fact]
    public async Task Get_WithNoOverlay_AnswersByTheEmbeddedBaseAsync()
    {
        _ = await OpenAsync("cand-base");

        HostReply get = await RowsAsync("cand-base");

        Assert.Equal(0, get.Code);
        Assert.Equal("10 rows", get.Line);
    }

    [Fact]
    public async Task Get_AnOverlayRowOfABaseId_AnswersByTheOverlaySelectorAsync()
    {
        _ = await OpenAsync("cand-replace");
        try
        {
            fixture.Write(FirstRowOnly);

            HostReply get = await RowsAsync("cand-replace");

            Assert.Equal(0, get.Code);
            Assert.StartsWith("1 rows", get.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("stale", get.Line, StringComparison.Ordinal);
        }
        finally
        {
            fixture.Remove();
        }
    }

    [Fact]
    public async Task Get_TheOverlayChangedBetweenTwoReads_ChangesTheSecondAnswerAsync()
    {
        _ = await OpenAsync("cand-fresh");

        HostReply before = await RowsAsync("cand-fresh");
        try
        {
            fixture.Write(FirstRowOnly);
            HostReply written = await RowsAsync("cand-fresh");
            fixture.Remove();
            HostReply removed = await RowsAsync("cand-fresh");

            Assert.Equal("10 rows", before.Line);
            Assert.StartsWith("1 rows", written.Line, StringComparison.Ordinal);
            Assert.Equal("10 rows", removed.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // The replaced row of the base holds for no build, so the row the read of the counter composes
    // is not there: the note is written, and a row of a new id beside it, one no read composes,
    // does not silence it.
    [Fact]
    public async Task Get_AnOverlayRowOfANewId_DoesNotSilenceTheNoteOfTheComposedRowAsync()
    {
        _ = await OpenAsync("cand-append");
        const string pinned = "{ \"id\": \"records-counter\", \"selector\": \".records-counter\", " + NoBuild + " }";
        try
        {
            fixture.Write("\"counter\": { \"rows\": [ " + pinned + " ] }");
            HostReply alone = await RowsAsync("cand-append");
            fixture.Write("\"counter\": { \"rows\": [ " + pinned + ", { \"id\": \"site-counter\", \"selector\": \".n\" } ] }");
            HostReply appended = await RowsAsync("cand-append");

            Assert.Equal(0, alone.Code);
            Assert.Equal("10 rows; candidates stale counter", alone.Line);
            Assert.Equal(0, appended.Code);
            Assert.Equal("10 rows; candidates stale counter", appended.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // An overlay that pins the data row alone, one row of the grids the read of the rows composes:
    // the other rows of the capability still cover, yet the note names the capability, for the note
    // follows the rows the read composes by id. The read answers as it answers a page that shows no
    // data rows.
    [Fact]
    public async Task Get_ThePinnedDataRowAlone_AnswersWithTheNoteOfItsCapabilityAsync()
    {
        _ = await OpenAsync("cand-data-row", "SO301000");
        try
        {
            fixture.Write("\"grids\": { \"rows\": [ { \"id\": \"data-row\", \"selector\": \"tr[data-index]\", " + NoBuild + " } ] }");

            HostReply get = await _lab.AskAsync("cand-data-row", "get", "Details");

            Assert.Equal(0, get.Code);
            Assert.Equal("0 rows; candidates stale grids", get.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // The data row of the place must name an attribute without a value: the read writes the place of the row into it,
    // and a row whose last attribute already carries one is refused at load, with the row named and the line it is on,
    // exit 2. The refusal is the file's, so every command that reads the overlay answers it: the cell of a row as the
    // rows of the grid alike.
    [Fact]
    public async Task Get_ACellOnADataRowWhoseLastAttributeCarriesAValue_IsRefusedWithTheRowNamedAsync()
    {
        _ = await OpenAsync("cand-valued-row", "GR301000");
        try
        {
            fixture.Write(ValuedRow);

            HostReply cell = await _lab.AskAsync("cand-valued-row", "get", "RgLines[1].InventoryID");
            HostReply rows = await _lab.AskAsync("cand-valued-row", "get", "RgLines");

            Assert.Equal(2, cell.Code);
            Assert.Equal(ValuedRowRefusal, cell.Line);
            Assert.Equal(2, rows.Code);
            Assert.Equal(ValuedRowRefusal, rows.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // An overlay whose file carries the mark of the byte order reads as the file of the sites does:
    // the layer strips the mark before it reads the file, and the overlay answers.
    [Fact]
    public async Task Get_AnOverlayWithAMarkOfTheByteOrder_AnswersByItAsync()
    {
        _ = await OpenAsync("cand-mark");
        try
        {
            fixture.WriteMarkedText("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n" + FirstRowOnly + "\n}\n}");

            HostReply get = await RowsAsync("cand-mark");

            Assert.Equal(0, get.Code);
            Assert.StartsWith("1 rows", get.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("stale", get.Line, StringComparison.Ordinal);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // SO301000 carries a build, and its grid Details has 25 rows and no record counter. A counter row that takes its
    // cells gives the answer a counter to show, when the row holds for the build.
    [Fact]
    public async Task Get_ARowWithBuilds_AppliesOnlyWhenOneOfThemPrefixesTheBuildAsync()
    {
        string line = await OpenAsync("cand-builds", "SO301000");
        Match build = BuildOfOpen.Match(line);
        Assert.True(build.Success, line);
        const string row = "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \"td\", \"builds\": [\"zzzz\"";

        HostReply matched;
        HostReply skipped;
        try
        {
            fixture.Write(row + ", \"" + build.Groups["build"].Value[..4] + "\"] } ] }");
            matched = await _lab.AskAsync("cand-builds", "get", "Details");
            fixture.Write(row + "] } ] }");
            skipped = await _lab.AskAsync("cand-builds", "get", "Details");
        }
        finally
        {
            fixture.Remove();
        }

        Assert.StartsWith("25 rows (p\"", matched.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("stale", matched.Line, StringComparison.Ordinal);
        Assert.Equal("25 rows; candidates stale counter", skipped.Line);
    }

    // The base rows are replaced by rows of no build: the read goes on without them and names each capability.
    [Fact]
    public async Task Get_CapabilitiesWhoseEveryRowIsFilteredOut_AnswerWithTheirStaleNotesAsync()
    {
        _ = await OpenAsync("cand-stale");
        try
        {
            fixture.Write(
                "\"empty\": { \"rows\": [ { \"id\": \"grid-empty-message\", \"selector\": \"qp-empty-message\", " + NoBuild + " } ] },\n"
                + "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \".records-counter\", " + NoBuild + " } ] }");

            HostReply get = await RowsAsync("cand-stale");

            Assert.Equal(0, get.Code);
            Assert.Equal("10 rows; candidates stale empty; candidates stale counter", get.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    [Theory]
    [InlineData(
        "unknown",
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {},\n\"extra\": true\n}",
        "lab.candidates.json: unknown property 'extra' (line 4)")]
    [InlineData(
        "broken",
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": oops\n}",
        "lab.candidates.json: the file is not valid JSON (line 3)")]
    [InlineData(
        "id",
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": { \"counter\": { \"rows\": [\n{ \"id\": \"A\", \"selector\": \".n\" }\n] } }\n}",
        "lab.candidates.json: id must be 1-64 characters of a-z, 0-9 and - (line 4)")]
    public async Task Get_AnOverlayThatDoesNotLoad_IsRefusedWithItsFileAndLine_Exit2Async(string name, string overlay, string refusal)
    {
        string session = "cand-refuse-" + name;
        _ = await OpenAsync(session);
        try
        {
            fixture.WriteText(overlay);

            HostReply get = await RowsAsync(session);

            Assert.Equal(2, get.Code);
            Assert.Equal(refusal, get.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // A payload key of a row that is there with a null is a malformed row, not an absent one: the load refuses the
    // file on the line of the null, with the payload named, exit 2 — the refusal every command that reads the
    // overlay answers, whatever command it is.
    [Theory]
    [InlineData(
        "selector",
        "\"grids\": { \"rows\": [ { \"id\": \"data-row\", \"selector\": null } ] }",
        "lab.candidates.json: selector must be a text (line 4)")]
    [InlineData(
        "prefix",
        "\"widgets\": { \"rows\": [ { \"id\": \"widget-element\", \"prefix\": null } ] }",
        "lab.candidates.json: prefix must be a text (line 4)")]
    public async Task Get_ARowWithANullPayload_IsRefusedOnTheLineOfTheNull_Exit2Async(string name, string overlay, string refusal)
    {
        string session = "cand-null-" + name;
        _ = await OpenAsync(session);
        try
        {
            fixture.Write(overlay);

            HostReply get = await RowsAsync(session);

            Assert.Equal(2, get.Code);
            Assert.Equal(refusal, get.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // A file of the overlay that is there but cannot be read refuses the command with the file and the reason, exit 2:
    // nothing was read, so the refusal names no line. The rights of the file are taken away (Unix), as a file of a
    // site the user cannot read stands.
    [Fact]
    public async Task Get_AnOverlayThatCannotBeRead_IsRefusedWithItsFile_Exit2Async()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        const string session = "cand-unreadable";
        _ = await OpenAsync(session);
        fixture.WriteText("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {}\n}");
        fixture.MakeUnreadable();
        try
        {
            HostReply get = await RowsAsync(session);

            Assert.Equal(2, get.Code);
            Assert.Equal("lab.candidates.json: the file could not be read", get.Line);
        }
        finally
        {
            fixture.MakeReadable();
            fixture.Remove();
        }
    }

    // The build of a page filters the rows of its own page alone: a row pinned to the build of the screen of the first
    // open holds there, is skipped on the next screen of the session (its page tells another build) and on the page of
    // the dashboards it opens (that page tells no build at all). The answers name the skip; on the dashboards the wait
    // is left without a row for the widgets of the page, so the open and the read answer not ready with the note.
    [Fact]
    public async Task Get_ThePagesOfOneSession_EachReadsAtItsOwnBuildAsync()
    {
        const string session = "cand-build-page";
        string line = await OpenAsync(session, "SO301000");
        Match build = BuildOfOpen.Match(line);
        Assert.True(build.Success, line);
        string order = build.Groups["build"].Value[..4];
        const string head = "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \".records-counter\", \"builds\": [\"";
        const string widgets = "\"widgets\": { \"rows\": [ { \"id\": \"widget-element\", \"prefix\": \"DashboardWidget-\", \"builds\": [\"";

        HostReply onOrder;
        HostReply onScreen;
        HostReply onBoard;
        try
        {
            fixture.Write(head + order + "\"] } ] },\n" + widgets + order + "\"] } ] }");
            onOrder = await _lab.AskAsync(session, "get", "Details");
            HostReply openScreen = await _lab.AskAsync(session, "open", "TS301000");
            Assert.Equal(0, openScreen.Code);
            onScreen = await _lab.AskAsync(session, "get", "Transactions");
            await _lab.Fixture.ResetSwitchesAsync();
            await _lab.Fixture.SetDashboardDelayAsync(TimeSpan.Zero);
            HostReply openBoard = await _lab.AskAsync(session, "open", DashboardLab.CustomerViewId);
            Assert.Equal(4, openBoard.Code);
            Assert.EndsWith(
                "screen not ready: " + DashboardLab.CustomerViewId + " after 20s; candidates stale widgets",
                openBoard.Line,
                StringComparison.Ordinal);
            onBoard = await _lab.AskAsync(session, "get", "Widget['No Such Tile']");
        }
        finally
        {
            fixture.Remove();
        }

        Assert.Equal("25 rows", onOrder.Line);
        Assert.Equal("10 rows; candidates stale counter", onScreen.Line);
        Assert.Equal(
            new HostReply("screen not ready: " + DashboardLab.CustomerViewId + " after 20s; candidates stale widgets", 4),
            onBoard);
    }

    // A screen that never builds itself answers its wait with the note of the capability whose every row the overlay
    // pinned to builds that hold for none.
    [Fact]
    public async Task Open_AScreenThatNeverBuilds_AnswersItsWaitWithTheStaleNoteAsync()
    {
        const string session = "cand-ready-stale";
        _ = await OpenAsync(session);
        try
        {
            fixture.Write("\"screen-ready\": { \"rows\": [ { \"id\": \"screen-container\", \"selector\": \"[wg-container]\", " + NoBuild + " } ] }");

            HostReply open = await _lab.AskAsync(session, "open", "LD302000");

            Assert.Equal(4, open.Code);
            Assert.Equal("opened LD302000; screen not ready: LD302000 after 20s; candidates stale screen-ready", open.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // The pin to a real build: the scan of an open reads the build of the page it opened again, so a screen-container
    // row pinned to the build the first open reported holds on the second open of that screen, and the open answers
    // cleanly, without the note of the capability, and with the same build as the first open. A scan that lost the
    // build would leave the pinned row out and the wait would answer the note after its bound. The screen is one whose
    // page carries the bundle the scan reads the build from.
    [Fact]
    public async Task Open_AScreenContainerPinnedToTheBuildOfThePage_OpensWithoutTheNoteAsync()
    {
        const string session = "cand-ready-pin";
        string line = await OpenAsync(session, "SO301000");
        Match build = BuildOfOpen.Match(line);
        Assert.True(build.Success, line);
        try
        {
            fixture.Write("\"screen-ready\": { \"rows\": [ { \"id\": \"screen-container\", \"selector\": \"[wg-container]\", \"builds\": [\""
                + build.Groups["build"].Value[..4] + "\"] } ] }");

            HostReply open = await _lab.AskAsync(session, "open", "SO301000");

            Assert.Equal(0, open.Code);
            Assert.Equal("opened SO301000 build=p\"" + build.Groups["build"].Value + "\"", open.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // A broken overlay refuses the open itself at its wait for the screen: exit 2 with the file, the reason and the line.
    [Fact]
    public async Task Open_ABrokenOverlay_IsRefusedWithItsFile_Exit2Async()
    {
        const string session = "cand-refuse-open";
        _ = await OpenAsync(session);
        try
        {
            fixture.WriteText(Broken);

            HostReply open = await _lab.AskAsync(session, "open", "TS301000");

            Assert.Equal(2, open.Code);
            Assert.Equal("opened TS301000; " + Refusal, open.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // A broken overlay refuses a widget address on a dashboard as well: exit 2 with the file, the reason and the line.
    // The test does not open a screen first (the only place the overlay is removed), so it clears the file itself
    // before the open and after its own overlay, and a file left behind never reaches another test.
    [Fact]
    public async Task Get_AWidgetAddressOnABrokenOverlay_IsRefusedWithItsFile_Exit2Async()
    {
        const string session = "cand-refuse-widget";
        fixture.Remove();
        await _lab.Fixture.ResetSwitchesAsync();
        await _lab.Fixture.SetDashboardDelayAsync(TimeSpan.Zero);
        HostReply open = await _lab.AskAsync(session, "open", DashboardLab.CustomerViewId);
        Assert.True(open.Code is 0, open.Line);
        try
        {
            fixture.WriteText(Broken);

            HostReply get = await _lab.AskAsync(session, "get", "Widget['Revenue']");

            Assert.Equal(2, get.Code);
            Assert.Equal(Refusal, get.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }

    // A find whose hidden matches name the tabs that hold them reads the table: a broken overlay refuses it with the
    // one line of the refusal, exit 2 (the refusal the layer carries through its exception).
    [Fact]
    public async Task Find_AHiddenMatchOnABrokenOverlay_IsRefusedWithItsFile_Exit2Async()
    {
        const string session = "cand-refuse-find";
        _ = await OpenAsync(session);
        try
        {
            fixture.WriteText(Broken);

            HostReply find = await _lab.AskAsync(session, "find", "Ship Via");

            Assert.Equal(2, find.Code);
            Assert.Equal(Refusal, find.Line);
        }
        finally
        {
            fixture.Remove();
        }
    }
}
