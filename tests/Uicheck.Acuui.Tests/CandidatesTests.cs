using System.Text;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The candidates table of the layer without a file system: the base the assembly carries, the strict reader of a
// candidates file, the builds a row holds for and the notes of the rows a read composes.
public sealed class CandidatesTests
{
    private const string File = "lab.candidates.json";

    // A file whose one row of the capability counter is on line 4.
    private static byte[] OneRow(string row) => RowFile("counter", row);

    // A file whose one row of the capability given is on line 4.
    private static byte[] RowFile(string capability, string row)
    {
        return Encoding.UTF8.GetBytes(
            "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": { \""
            + capability
            + "\": { \"rows\": [\n"
            + row
            + "\n] } }\n}");
    }

    private static string Refusal(byte[] bytes) =>
        Assert.Throws<CandidatesException>(() => CandidatesReader.Read(File, bytes)).Message;

    [Fact]
    public void Base_IsTheResourceOfTheAssembly_WithARowForEveryCapability()
    {
        CandidatesTable table = Candidates.Base;

        Assert.All(Candidates.Names, name => Assert.NotEmpty(table.Capabilities[name].Rows));
        Assert.Equal(".records-counter", table.Selector(Candidates.Counter, Candidates.RecordsCounter));
        Assert.Equal("DashboardWidget-", table.Prefix(Candidates.Widgets, Candidates.WidgetElement));
    }

    // Every row a read of the layer composes by its id is in the base, and carries the payload that read takes from it
    // (true for a prefix, false for a selector): a row taken out of the file of the base fails here.
    [Fact]
    public void Base_TheReadsFindTheirRowInTheBase_WithThePayloadTheyTake()
    {
        (string Capability, string Id, bool Prefix, string Value)[] rows =
        [
            (Candidates.ScreenReady, Candidates.ScreenContainer, false, "[wg-container]"),
            (Candidates.DashboardReady, Candidates.DashboardContainer, false, "qp-dashboard-container"),
            (Candidates.Widgets, Candidates.WidgetElement, true, "DashboardWidget-"),
            (Candidates.WidgetContent, Candidates.ContentElement, false, ".dashboard-widget"),
            (Candidates.WidgetContent, Candidates.TypeToken, true, "dashboard-widget--"),
            (Candidates.Grids, Candidates.GridElement, false, "qp-grid"),
            (Candidates.Grids, Candidates.ContentTable, false, "table.grid-content-table"),
            (Candidates.Grids, Candidates.HeaderTable, false, "table.grid-header-table"),
            (Candidates.Grids, Candidates.HeaderCell, false, "th[key]"),
            (Candidates.Grids, Candidates.DataRow, false, "tr[data-index]"),
            (Candidates.Loading, Candidates.GridLoader, false, "qp-loader-indicator"),
            (Candidates.Empty, Candidates.GridEmptyMessage, false, "qp-empty-message"),
            (Candidates.Counter, Candidates.RecordsCounter, false, ".records-counter"),
            (Candidates.Tabs, Candidates.TabElement, false, "qp-tab[id]"),
        ];

        Assert.All(rows, row => Assert.Equal(
            row.Value,
            row.Prefix
                ? Candidates.Base.Prefix(row.Capability, row.Id)
                : Candidates.Base.Selector(row.Capability, row.Id)));
    }

    [Fact]
    public void Read_ARowWithBuilds_KeepsItsIdItsPayloadAndItsBuilds()
    {
        IReadOnlyDictionary<string, CandidateCapability> read = CandidatesReader.Read(
            File,
            OneRow("{ \"id\": \"records-counter\", \"selector\": \".n\", \"builds\": [\"ab\", \"cd\"] }"));

        CandidateRow row = Assert.Single(read[Candidates.Counter].Rows);
        Assert.Equal("records-counter", row.Id);
        Assert.Equal(".n", row.Value);
        Assert.False(row.IsPrefix);
        Assert.Equal(["ab", "cd"], row.Builds);
    }

    [Theory]
    [InlineData("{ \"id\": \"a\", \"selecter\": \".n\" }", "unknown property 'selecter'")]
    [InlineData("{ \"id\": \"Records\", \"selector\": \".n\" }", "id must be 1-64 characters of a-z, 0-9 and -")]
    [InlineData("{ \"id\": \"a b\", \"selector\": \".n\" }", "id must be 1-64 characters of a-z, 0-9 and -")]
    [InlineData("{ \"selector\": \".n\" }", "id is required")]
    [InlineData("{ \"id\": \"a\" }", "a row takes a selector or a prefix")]
    [InlineData("{ \"id\": \"a\", \"selector\": \".n\", \"prefix\": \"n-\" }", "a row takes a selector or a prefix")]
    [InlineData("{ \"id\": \"a\", \"selector\": \"\" }", "selector must be 1-256 printable ASCII characters")]
    [InlineData("{ \"id\": \"a\", \"selector\": \".n\", \"builds\": \"ab\" }", "builds must be an array")]
    [InlineData("{ \"id\": \"a\", \"selector\": \".n\", \"builds\": [\"\"] }", "a build prefix must be 1-64 printable ASCII characters")]
    [InlineData("\"records-counter\"", "a row must be an object")]
    public void Read_AMalformedRow_IsRefusedWithTheFileTheReasonAndTheLine(string row, string reason) =>
        Assert.Equal(File + ": " + reason + " (line 4)", Refusal(OneRow(row)));

    [Fact]
    public void Read_TwoRowsOfOneId_AreRefused()
    {
        byte[] bytes = OneRow("{ \"id\": \"a\", \"selector\": \".n\" },\n{ \"id\": \"a\", \"selector\": \".m\" }");

        Assert.Equal(File + ": the id of a row is not unique (line 5)", Refusal(bytes));
    }

    // A row of a known id carries the payload the reads of the layer take from it: the other kind,
    // a data row that names no place for the read to write the row into, empty builds and a
    // property that is there twice are refused at the line the row is on.
    [Theory]
    [InlineData("widgets", "{ \"id\": \"widget-element\", \"selector\": \"DashboardWidget-\" }", "the row 'widget-element' takes a prefix, not a selector")]
    [InlineData("grids", "{ \"id\": \"data-row\", \"prefix\": \"tr[\" }", "the row 'data-row' takes a selector, not a prefix")]
    [InlineData("grids", "{ \"id\": \"data-row\", \"selector\": \"tr[data-index\" }", "the row 'data-row' must end in ]")]
    [InlineData("counter", "{ \"id\": \"records-counter\", \"selector\": \".n\", \"builds\": [] }", "builds must hold at least one prefix")]
    [InlineData("counter", "{ \"id\": \"a\", \"id\": \"b\", \"selector\": \".n\" }", "the property 'id' is not unique")]
    [InlineData("grids", "{ \"id\": \"data-row\", \"selector\": \"tr[data-index='0']\" }", "the row 'data-row' must name an attribute without a value: the read writes the place of the row into it")]
    [InlineData("grids", "{ \"id\": \"data-row\", \"selector\": \"tr]\" }", "the row 'data-row' must name an attribute without a value: the read writes the place of the row into it")]
    public void Read_ARowTheReadsCannotCompose_IsRefusedWithTheFileTheReasonAndTheLine(string capability, string row, string reason) =>
        Assert.Equal(File + ": " + reason + " (line 4)", Refusal(RowFile(capability, row)));

    // The mark of the byte order is not JSON: the reader refuses the file at the first line, so
    // only a file the layer strips the mark of (an overlay) is ever read with one.
    [Fact]
    public void Read_AFileThatCarriesTheMarkOfTheByteOrder_IsRefusedWithTheFileAndTheLine()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. OneRow("{ \"id\": \"a\", \"selector\": \".n\" }")];

        Assert.Equal(File + ": the file is not valid JSON (line 1)", Refusal(bytes));
    }

    [Theory]
    [InlineData("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {},\n\"extra\": 1\n}", "unknown property 'extra' (line 4)")]
    [InlineData("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n\"countr\": { \"rows\": [] } } }", "unknown capability 'countr' (line 4)")]
    [InlineData("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n\"counter\": { \"row\": [] } } }", "unknown property 'row' (line 4)")]
    [InlineData("{ \"contract\": \"uicheck-candidates/2\", \"capabilities\": {} }", "contract must be uicheck-candidates/1 (line 1)")]
    [InlineData("{ \"capabilities\": {} }", "contract is required (line 1)")]
    [InlineData("", "the file is not valid JSON (line 1)")]
    [InlineData("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": oops\n}", "the file is not valid JSON (line 3)")]
    public void Read_AFileOfAnotherShapeOrBrokenJson_IsRefusedWithTheFileAndTheLine(string json, string reason) =>
        Assert.Equal(File + ": " + reason, Refusal(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("abcd1234", true)]
    [InlineData("ffab0000", false)]
    [InlineData("a", false)]
    [InlineData(null, false)]
    public void Covers_ARowWithBuilds_HoldsOnlyForABuildThatStartsWithOne(string? build, bool covers)
    {
        CandidateRow row = new("a", ["zz", "ab"], IsPrefix: false, ".n");

        Assert.Equal(covers, row.Covers(build));
    }

    [Fact]
    public void Covers_ARowWithoutBuilds_HoldsForEveryBuildAndForNone()
    {
        CandidateRow row = new("a", Builds: null, IsPrefix: false, ".n");

        Assert.True(row.Covers("abcd1234"));
        Assert.True(row.Covers(build: null));
    }

    [Fact]
    public void Notes_NameTheCapabilityOfEveryComposedRowThatIsNotThere_InTheOrderAsked()
    {
        CandidatesTable table = new(new Dictionary<string, CandidateCapability>(StringComparer.Ordinal)
        {
            [Candidates.Grids] = new(Candidates.Grids, [new("data-row", Builds: null, IsPrefix: false, ".n")]),
            [Candidates.Counter] = new(Candidates.Counter, []),
        });

        Assert.Equal(
            "; candidates stale counter; candidates stale grids",
            table.Notes(
                (Candidates.Counter, Candidates.RecordsCounter),
                (Candidates.Grids, Candidates.ContentTable),
                (Candidates.Grids, Candidates.DataRow)));
        Assert.Equal(
            "; candidates stale empty",
            table.Notes((Candidates.Empty, Candidates.GridEmptyMessage)));
        Assert.Equal(string.Empty, table.Notes((Candidates.Grids, Candidates.DataRow)));
    }

    // The name of the site of the overlay is pinned with the first call, as the origin of the layer is: a second call
    // under another name refuses, so one layer never quietly switches to the overlay of another site.
    [Fact]
    public void ForSite_TheNameIsPinnedWithTheFirstCall_ASecondNameRefuses()
    {
        Candidates candidates = new(environment: null);

        Assert.True(candidates.ForSite("lab"));
        Assert.False(candidates.ForSite("alt"));
        Assert.True(candidates.ForSite("lab"));
    }
}
