using Xunit;

namespace Uicheck.Cli.Tests;

// The candidates command through the entry point, in a sandbox: no host, no browser. The console and the environment
// are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class CandidatesCommandTests
{
    private const string Capabilities =
        "screen-ready, dashboard-ready, widgets, widget-content, grids, loading, empty, counter, tabs";

    private const string ListUsage = "usage: uicheck candidates [--site <site>] list [<capability>]";
    private const string GetUsage = "usage: uicheck candidates [--site <site>] get <capability> <id>";

    private const string AddUsage =
        "usage: uicheck candidates [--site <site>] add <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]";

    private const string PatchUsage =
        "usage: uicheck candidates [--site <site>] patch <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]";

    private const string FamilyUsage =
        "usage: uicheck candidates [--site <site>] list [<capability>] | get <capability> <id>"
        + " | add|patch <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]";

    // A file the reader refuses: a property it does not know, on line 4.
    private const string Broken =
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {},\n\"extra\": 1\n}";

    private const string Sites =
        "{ \"sites\": { "
        + "\"default\": { \"baseUrl\": \"http://127.0.0.1:1/\", \"loginUrl\": \"/login\", "
        + "\"loginProbe\": { \"url\": \"/\", \"selector\": \"#in\" } }, "
        + "\"lab\": { \"baseUrl\": \"http://127.0.0.1:1/\", \"loginUrl\": \"/login\", "
        + "\"loginProbe\": { \"url\": \"/\", \"selector\": \"#in\" } } } }";

    private static CliSandbox Sandbox()
    {
        CliSandbox sandbox = new();
        sandbox.WriteSites(Sites);
        return sandbox;
    }

    private static string Overlay(CliSandbox sandbox, string site = "default") =>
        Path.Combine(sandbox.ConfigPath, site + ".candidates.json");

    // A run that answers one line on stdout.
    private static void AssertAnswers(CliSandbox sandbox, int code, string line, params string[] arguments)
    {
        (int exitCode, string output, string error) = sandbox.Run(arguments);
        Assert.Equal(line + "\n", output);
        Assert.Equal(string.Empty, error);
        Assert.Equal(code, exitCode);
    }

    // A run that answers one usage line on stderr.
    private static void AssertUsage(CliSandbox sandbox, string line, params string[] arguments)
    {
        (int exitCode, string output, string error) = sandbox.Run(arguments);
        Assert.Equal(line + "\n", error);
        Assert.Equal(string.Empty, output);
        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void List_AnswersTheCapabilitiesAndTheRowsOfOne()
    {
        using CliSandbox sandbox = Sandbox();

        AssertAnswers(sandbox, 0, "candidates capabilities 9: " + Capabilities, "candidates", "list");
        AssertAnswers(
            sandbox,
            0,
            "candidates rows widget-content 2: content-element (base), type-token (base)",
            "candidates", "list", "widget-content");
    }

    // No row of the base is ever removed, so an overlay with no rows leaves the rows of the base.
    [Fact]
    public void List_OfACapabilityTheOverlayLeavesEmpty_AnswersTheRowsOfTheBase()
    {
        using CliSandbox sandbox = Sandbox();
        File.WriteAllText(
            Overlay(sandbox),
            "{ \"contract\": \"uicheck-candidates/1\", \"capabilities\": { \"tabs\": { \"rows\": [] } } }");

        AssertAnswers(sandbox, 0, "candidates rows tabs 1: tab-element (base)", "candidates", "list", "tabs");
    }

    [Fact]
    public void Get_AnswersTheRowOrTheMiss()
    {
        using CliSandbox sandbox = Sandbox();

        AssertAnswers(
            sandbox,
            0,
            "candidates row tabs tab-element: selector qp-tab[id] every build (base)",
            "candidates", "get", "tabs", "tab-element");
        AssertAnswers(sandbox, 1, "no candidates row: tabs absent", "candidates", "get", "tabs", "absent");
    }

    [Fact]
    public void Add_WritesTheRowAndRefusesAnIdThatExists()
    {
        using CliSandbox sandbox = Sandbox();

        AssertAnswers(
            sandbox,
            0,
            "candidates row added: tabs lab-tab",
            "candidates", "add", "tabs", "lab-tab", "selector=a[x=y]", "builds", "24.,25.1");
        AssertAnswers(
            sandbox,
            0,
            "candidates row tabs lab-tab: selector a[x=y] builds 24.,25.1 (overlay)",
            "candidates", "get", "tabs", "lab-tab");
        AssertAnswers(
            sandbox,
            2,
            "candidates row exists: tabs lab-tab (patch it)",
            "candidates", "add", "tabs", "lab-tab", "selector=.other");
        AssertAnswers(
            sandbox,
            2,
            "candidates row exists: tabs tab-element (patch it)",
            "candidates", "add", "tabs", "tab-element", "selector=.other");
    }

    [Fact]
    public void Patch_WritesTheRowAndRefusesAnIdThatIsNowhere()
    {
        using CliSandbox sandbox = Sandbox();

        AssertAnswers(sandbox, 1, "no candidates row: tabs absent", "candidates", "patch", "tabs", "absent", "selector=.x");
        Assert.False(File.Exists(Overlay(sandbox)));
        AssertAnswers(
            sandbox,
            0,
            "candidates row patched: widgets widget-element",
            "candidates", "patch", "widgets", "widget-element", "prefix=SiteWidget-");
        AssertAnswers(
            sandbox,
            0,
            "candidates row widgets widget-element: prefix SiteWidget- every build (overlay)",
            "candidates", "get", "widgets", "widget-element");
    }

    [Fact]
    public void Add_OfARowTheReaderRefuses_AnswersTheLineOfTheReader()
    {
        using CliSandbox sandbox = Sandbox();

        AssertAnswers(
            sandbox,
            2,
            "default.candidates.json: id must be 1-64 characters of a-z, 0-9 and - (line 9)",
            "candidates", "add", "tabs", "Bad", "selector=.x");
        Assert.False(File.Exists(Overlay(sandbox)));
    }

    [Theory]
    [InlineData(FamilyUsage)]
    [InlineData(FamilyUsage, "remove")]
    [InlineData(ListUsage, "list", "tabs", "more")]
    [InlineData(GetUsage, "get")]
    [InlineData(GetUsage, "get", "tabs")]
    [InlineData(GetUsage, "get", "tabs", "tab-element", "more")]
    [InlineData(AddUsage, "add")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", ".x")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", "selector=")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", "prefix=")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", "selector=.x", "builds")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", "selector=.x", "build", "24.")]
    [InlineData(AddUsage, "add", "tabs", "lab-tab", "selector=.x", "builds", "")]
    [InlineData(PatchUsage, "patch")]
    [InlineData(PatchUsage, "patch", "tabs", "tab-element")]
    [InlineData(PatchUsage, "patch", "tabs", "tab-element", "value=.x")]
    [InlineData(PatchUsage, "patch", "tabs", "tab-element", "selector=.x", "builds", "")]
    public void AWrongShape_AnswersTheUsageLine(string usage, params string[] words)
    {
        using CliSandbox sandbox = Sandbox();

        AssertUsage(sandbox, usage, ["candidates", .. words]);
        Assert.False(File.Exists(Overlay(sandbox)));
    }

    [Theory]
    [InlineData(ListUsage, "list", "nope")]
    [InlineData(GetUsage, "get", "nope", "tab-element")]
    [InlineData(AddUsage, "add", "nope", "lab-tab", "selector=.x")]
    [InlineData(PatchUsage, "patch", "nope", "tab-element", "selector=.x")]
    public void AnUnknownCapability_AnswersTheUsageLineWithTheCapabilities(string usage, params string[] words)
    {
        using CliSandbox sandbox = Sandbox();

        AssertUsage(sandbox, usage + "; capabilities: " + Capabilities, ["candidates", .. words]);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("list", "tabs")]
    [InlineData("get", "tabs", "tab-element")]
    [InlineData("add", "tabs", "lab-tab", "selector=.x")]
    [InlineData("patch", "tabs", "tab-element", "selector=.x")]
    public void ABrokenOverlay_RefusesWithItsLineAndStays(params string[] words)
    {
        using CliSandbox sandbox = Sandbox();
        File.WriteAllText(Overlay(sandbox), Broken);

        AssertAnswers(
            sandbox,
            2,
            "default.candidates.json: unknown property 'extra' (line 4)",
            ["candidates", .. words]);
        Assert.Equal(Broken, File.ReadAllText(Overlay(sandbox)));
    }

    [Theory]
    [InlineData("list")]
    [InlineData("list", "tabs")]
    [InlineData("get", "tabs", "tab-element")]
    [InlineData("add", "tabs", "lab-tab", "selector=.x")]
    [InlineData("patch", "tabs", "tab-element", "selector=.x")]
    public void WithoutTheSite_AnswersTheWordsOfLoginWithExit3(params string[] words)
    {
        using CliSandbox sandbox = new();

        AssertAnswers(sandbox, 3, "no sites.json: " + sandbox.SitesFile, ["candidates", .. words]);

        sandbox.WriteSites(Sites);
        AssertAnswers(sandbox, 3, "unknown site: nope", ["candidates", "--site", "nope", .. words]);
        Assert.False(File.Exists(Overlay(sandbox)));
        Assert.False(File.Exists(Overlay(sandbox, "nope")));
    }

    [Fact]
    public void WithoutAHome_SaysSoWithExit3()
    {
        // The config directory of Windows comes from the application data, which no variable of the run takes away.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the home is not read from the environment on Windows");
        using CliSandbox sandbox = Sandbox();
        sandbox.Variables["UICHECK_CONFIG_DIR"] = null;
        sandbox.Variables["XDG_CONFIG_HOME"] = null;
        sandbox.Variables["HOME"] = null;

        AssertAnswers(
            sandbox,
            3,
            "no home directory: set UICHECK_CONFIG_DIR and UICHECK_STATE_DIR",
            "candidates", "list");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Site_NamesTheOverlayBeforeOrAfterTheCommand(bool before)
    {
        using CliSandbox sandbox = Sandbox();
        string[] add = ["add", "tabs", "lab-tab", "selector=.x"];

        AssertAnswers(
            sandbox,
            0,
            "candidates row added: tabs lab-tab",
            before ? ["--site", "lab", "candidates", .. add] : ["candidates", .. add, "--site", "lab"]);

        Assert.True(File.Exists(Overlay(sandbox, "lab")));
        Assert.False(File.Exists(Overlay(sandbox)));
        AssertAnswers(sandbox, 1, "no candidates row: tabs lab-tab", "candidates", "get", "tabs", "lab-tab");
    }

    [Fact]
    public void Site_NamesTheOverlayTheReadsTake()
    {
        using CliSandbox sandbox = Sandbox();
        File.WriteAllText(Overlay(sandbox, "lab"), Broken);

        AssertAnswers(sandbox, 2, "lab.candidates.json: unknown property 'extra' (line 4)", "candidates", "--site", "lab", "list");
        AssertAnswers(sandbox, 0, "candidates capabilities 9: " + Capabilities, "candidates", "list");
    }
}
