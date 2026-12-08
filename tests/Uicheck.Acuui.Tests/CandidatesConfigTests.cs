using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The facade of the config of the candidates table: the reads of the merge, the writes of one row into the overlay of
// a site, and their refusals. The stub environment names a config directory of the test.
public sealed class CandidatesConfigTests : IDisposable
{
    private const string FileName = "lab.candidates.json";

    // A file the reader refuses: a property it does not know, on line 4.
    private const string Broken =
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {},\n\"extra\": 1\n}";

    private const string BrokenLine = FileName + ": unknown property 'extra' (line 4)";

    private readonly string _directory = Directory.CreateTempSubdirectory("uct-config-").FullName;

    // The environment of a user whose config directory is the folder the test made.
    private sealed class EnvironmentOf(string directory) : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) =>
            string.Equals(name, SitePaths.ConfigDirectoryVariable, StringComparison.Ordinal) ? directory : null;
    }

    private string OverlayFile => Path.Combine(_directory, FileName);

    private CandidatesConfig Config() => new(new EnvironmentOf(_directory), "lab");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CandidateRow Selector(string id, string value, params string[] builds) =>
        new(id, builds.Length is 0 ? null : builds, IsPrefix: false, value);

    private static CandidateRow Prefix(string id, string value) => new(id, Builds: null, IsPrefix: true, value);

    private static void AssertAnswer(string line, ExitCode code, Answer answer)
    {
        Assert.Equal(line, answer.Line);
        Assert.Equal(code, answer.Code);
    }

    // The files of the config directory of the test, by name.
    private string?[] Files() => [.. Directory.GetFileSystemEntries(_directory).Select(path => Path.GetFileName(path))];

    [Fact]
    public void Capabilities_AreTheNamesOfTheBaseInItsOrder()
    {
        Assert.Equal(
            ["screen-ready", "dashboard-ready", "widgets", "widget-content", "grids", "loading", "empty", "counter", "tabs"],
            CandidatesConfig.Capabilities);
        AssertAnswer(
            "candidates capabilities 9: screen-ready, dashboard-ready, widgets, widget-content, grids, loading, empty, counter, tabs",
            ExitCode.Ok,
            Config().List());
    }

    [Fact]
    public void Reads_WithoutAnOverlay_AnswerTheBaseAndMakeNoFile()
    {
        CandidatesConfig config = Config();

        AssertAnswer(
            "candidates rows widget-content 2: content-element (base), type-token (base)",
            ExitCode.Ok,
            config.List("widget-content"));
        AssertAnswer(
            "candidates row widgets widget-element: prefix DashboardWidget- every build (base)",
            ExitCode.Ok,
            config.Get("widgets", "widget-element"));
        AssertAnswer("no candidates row: widgets absent", ExitCode.CheckFalse, config.Get("widgets", "absent"));
        Assert.Empty(Files());
    }

    [Fact]
    public void Reads_OfAHandWrittenOverlay_CarryTheMergeAndTheOrigins()
    {
        File.WriteAllText(
            OverlayFile,
            """
            {
              "contract": "uicheck-candidates/1",
              "capabilities": {
                "widget-content": { "rows": [
                  { "id": "lab-token", "selector": ".lab-token" },
                  { "id": "type-token", "builds": [ "24.", "25.1" ], "prefix": "dashboard-widget--site" }
                ] }
              }
            }
            """);
        CandidatesConfig config = Config();

        AssertAnswer(
            "candidates rows widget-content 3: content-element (base), type-token (overlay), lab-token (overlay)",
            ExitCode.Ok,
            config.List("widget-content"));
        AssertAnswer(
            "candidates row widget-content type-token: prefix dashboard-widget--site builds 24.,25.1 (overlay)",
            ExitCode.Ok,
            config.Get("widget-content", "type-token"));
    }

    [Fact]
    public void Add_WithoutAnOverlay_CreatesTheFileWithTheContractAndTheOneRow()
    {
        CandidatesConfig config = Config();

        AssertAnswer("candidates row added: tabs lab-tab", ExitCode.Ok, config.Add("tabs", Selector("lab-tab", ".lab-tab")));

        Assert.Equal([FileName], Files());
        Assert.Equal(
            """
            {
              "contract": "uicheck-candidates/1",
              "capabilities": {
                "tabs": {
                  "rows": [
                    {
                      "id": "lab-tab",
                      "selector": ".lab-tab"
                    }
                  ]
                }
              }
            }
            """.ReplaceLineEndings("\n"),
            File.ReadAllText(OverlayFile).ReplaceLineEndings("\n"));
        AssertAnswer("candidates rows tabs 2: tab-element (base), lab-tab (overlay)", ExitCode.Ok, config.List("tabs"));
    }

    [Theory]
    [InlineData("tabs", "tab-element")]
    [InlineData("tabs", "lab-tab")]
    public void Add_OfAnIdOfTheMerge_IsRefusedAndTheFileStays(string capability, string id)
    {
        CandidatesConfig config = Config();
        _ = config.Add("tabs", Selector("lab-tab", ".lab-tab"));
        byte[] before = File.ReadAllBytes(OverlayFile);

        AssertAnswer(
            "candidates row exists: " + capability + " " + id + " (patch it)",
            ExitCode.Usage,
            config.Add(capability, Selector(id, ".other")));

        Assert.Equal(before, File.ReadAllBytes(OverlayFile));
    }

    [Fact]
    public void Patch_OfAnIdThatIsNowhere_IsAMissAndMakesNoFile()
    {
        AssertAnswer(
            "no candidates row: tabs absent",
            ExitCode.CheckFalse,
            Config().Patch("tabs", Selector("absent", ".absent")));

        Assert.Empty(Files());
    }

    [Fact]
    public void Patch_OfABaseRow_PutsTheRowInItsPlaceAndKeepsEveryOtherRow()
    {
        CandidatesConfig config = Config();
        _ = config.Add("widget-content", Selector("lab-token", ".lab-token"));

        AssertAnswer(
            "candidates row patched: widget-content content-element",
            ExitCode.Ok,
            config.Patch("widget-content", Selector("content-element", ".site-widget")));

        AssertAnswer(
            "candidates rows widget-content 3: content-element (overlay), type-token (base), lab-token (overlay)",
            ExitCode.Ok,
            config.List("widget-content"));
        Candidates candidates = new(new EnvironmentOf(_directory));
        Assert.True(candidates.ForSite("lab"));
        (IPage page, WatchBag bag) = WatchBag.Make<IPage>();
        _ = bag.Set("Url", "http://lab/first");
        CandidatesTable table = candidates.Load(page);
        Assert.Equal(
            [".site-widget", "dashboard-widget--", ".lab-token"],
            [.. table.Capabilities[Candidates.WidgetContent].Rows.Select(row => row.Value)]);
        Assert.Equal(5, table.Capabilities[Candidates.Grids].Rows.Count);
        Assert.Equal([FileName], Files());
    }

    [Fact]
    public void Patch_ReplacesThePayloadAndTheBuildsAndKeepsTheOtherRowsOfTheOverlay()
    {
        CandidatesConfig config = Config();
        _ = config.Add("tabs", Selector("lab-tab", ".lab-tab", "24."));
        _ = config.Add("tabs", Selector("next-tab", ".next-tab"));
        _ = config.Add("counter", Selector("lab-counter", ".lab-counter"));

        AssertAnswer("candidates row patched: tabs lab-tab", ExitCode.Ok, config.Patch("tabs", Prefix("lab-tab", "lab-")));

        AssertAnswer("candidates row tabs lab-tab: prefix lab- every build (overlay)", ExitCode.Ok, config.Get("tabs", "lab-tab"));
        AssertAnswer(
            "candidates rows tabs 3: tab-element (base), lab-tab (overlay), next-tab (overlay)",
            ExitCode.Ok,
            config.List("tabs"));
        AssertAnswer(
            "candidates rows counter 2: records-counter (base), lab-counter (overlay)",
            ExitCode.Ok,
            config.List("counter"));
    }

    [Fact]
    public void Write_OfAHandEditedFile_DropsItsCommentsAndTrailingCommas()
    {
        File.WriteAllText(
            OverlayFile,
            """
            {
              // a note of the site
              "contract": "uicheck-candidates/1",
              "capabilities": {
                "tabs": { "rows": [ { "id": "lab-tab", "selector": ".lab-tab", }, ], },
              },
            }
            """);

        AssertAnswer(
            "candidates row added: tabs next-tab",
            ExitCode.Ok,
            Config().Add("tabs", Selector("next-tab", ".next-tab", "24.", "25.")));

        Assert.Equal(
            """
            {
              "contract": "uicheck-candidates/1",
              "capabilities": {
                "tabs": {
                  "rows": [
                    {
                      "id": "lab-tab",
                      "selector": ".lab-tab"
                    },
                    {
                      "id": "next-tab",
                      "builds": [
                        "24.",
                        "25."
                      ],
                      "selector": ".next-tab"
                    }
                  ]
                }
              }
            }
            """.ReplaceLineEndings("\n"),
            File.ReadAllText(OverlayFile).ReplaceLineEndings("\n"));
    }

    // The line of a refusal is the line of the file the write would have made.
    [Theory]
    [InlineData("tabs", "Bad", false, ".x", "id must be 1-64 characters of a-z, 0-9 and - (line 9)")]
    [InlineData("tabs", "lab-tab", false, "tabé", "selector must be 1-256 printable ASCII characters (line 8)")]
    [InlineData("grids", "data-row", true, "row-", "the row 'data-row' takes a selector, not a prefix (line 9)")]
    [InlineData("grids", "data-row", false, "tr.row", "the row 'data-row' must end in ] (line 9)")]
    [InlineData(
        "grids",
        "data-row",
        false,
        "tr[data-index=\"1\"]",
        "the row 'data-row' must name an attribute without a value: the read writes the place of the row into it (line 9)")]
    [InlineData("widgets", "widget-element", false, ".x", "the row 'widget-element' takes a prefix, not a selector (line 9)")]
    public void Patch_OrAdd_OfARowTheReaderRefuses_AnswersTheLineOfTheReaderAndMakesNoFile(
        string capability, string id, bool prefix, string value, string reason)
    {
        CandidatesConfig config = Config();
        CandidateRow row = new(id, Builds: null, prefix, value);

        Answer answer = config.Get(capability, id).Code is ExitCode.Ok ? config.Patch(capability, row) : config.Add(capability, row);

        AssertAnswer(FileName + ": " + reason, ExitCode.Usage, answer);
        Assert.Empty(Files());
    }

    [Theory]
    [InlineData("", "a build prefix must be 1-64 printable ASCII characters (line 18)")]
    [InlineData("25.é", "a build prefix must be 1-64 printable ASCII characters (line 18)")]
    public void Add_OfABuildTheReaderRefuses_LeavesTheOldFile(string build, string reason)
    {
        CandidatesConfig config = Config();
        _ = config.Add("counter", Selector("lab-counter", ".lab-counter"));
        byte[] before = File.ReadAllBytes(OverlayFile);

        AssertAnswer(
            FileName + ": " + reason,
            ExitCode.Usage,
            config.Add("tabs", Selector("lab-tab", ".lab-tab", "24.", build)));

        Assert.Equal(before, File.ReadAllBytes(OverlayFile));
        Assert.Equal([FileName], Files());
    }

    [Fact]
    public void Add_WithNoBuildsInTheList_IsRefusedByTheReader()
    {
        AssertAnswer(
            FileName + ": builds must hold at least one prefix (line 8)",
            ExitCode.Usage,
            Config().Add("tabs", new CandidateRow("lab-tab", [], IsPrefix: false, ".lab-tab")));

        Assert.Empty(Files());
    }

    [Fact]
    public void Add_WhenTheFileCannotTakeItsPlace_SaysSoAndLeavesNoTemporaryFile()
    {
        _ = Directory.CreateDirectory(OverlayFile);

        AssertAnswer(
            FileName + ": the file could not be written",
            ExitCode.Usage,
            Config().Add("tabs", Selector("lab-tab", ".lab-tab")));

        Assert.Equal([FileName], Files());
    }

    [Fact]
    public void EveryCall_OverABrokenOverlay_AnswersTheLineOfTheReaderAndLeavesTheFile()
    {
        File.WriteAllText(OverlayFile, Broken);
        CandidatesConfig config = Config();

        AssertAnswer(BrokenLine, ExitCode.Usage, config.List());
        AssertAnswer(BrokenLine, ExitCode.Usage, config.List("tabs"));
        AssertAnswer(BrokenLine, ExitCode.Usage, config.Get("tabs", "tab-element"));
        AssertAnswer(BrokenLine, ExitCode.Usage, config.Add("tabs", Selector("lab-tab", ".lab-tab")));
        AssertAnswer(BrokenLine, ExitCode.Usage, config.Patch("tabs", Selector("tab-element", ".x")));
        Assert.Equal(BrokenLine, Assert.Throws<CandidatesException>(() => config.Rows("tabs")).Message);
        Assert.Equal(Broken, File.ReadAllText(OverlayFile));
        Assert.Equal([FileName], Files());
    }

    [Fact]
    public void AnUnknownCapability_HasNoRowsAndIsRefused()
    {
        CandidatesConfig config = Config();
        CandidateRow row = Selector("lab-tab", ".lab-tab");

        Assert.Null(config.Rows("Tabs"));
        Assert.Null(config.Row("Tabs", "tab-element"));
        Assert.Equal("capability", Assert.Throws<ArgumentException>(() => config.List("Tabs")).ParamName);
        Assert.Equal("capability", Assert.Throws<ArgumentException>(() => config.Get("Tabs", "tab-element")).ParamName);
        Assert.Equal("capability", Assert.Throws<ArgumentException>(() => config.Add("Tabs", row)).ParamName);
        Assert.Equal("capability", Assert.Throws<ArgumentException>(() => config.Patch("Tabs", row)).ParamName);
        Assert.Empty(Files());
    }
}
