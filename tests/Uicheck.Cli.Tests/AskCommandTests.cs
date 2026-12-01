using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck asks` and `uicheck answer` through the entry point: the listing, the usage errors with exit 2, accept,
// decline and cancel with exit 0 and the state of the file, a missing or answered ask with exit 1, the entry refused by
// the plan schema's rule or by the layer of the site; and `plan run` filing an ask only when the profile says "ask":
// true.
[Collection("console")]
public sealed class AskCommandTests
{
    private const string Usage = "answer takes <q> and exactly one of <entry.json>, --none, --cancel\n";
    private const string BadId = "bad ask id: answer takes q<n> with 1 to 6 digits\n";

    [Fact]
    public void Asks_NoAsks_IsNoOpenAsksExitZero()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");

        (int code, string output, string error) = sandbox.Run("asks", "--site", "lab");

        Assert.Equal((0, "no open asks\n", string.Empty), (code, output, error));
    }

    [Fact]
    public async Task Asks_OpenAsks_AreListedOneLineEachExitZeroAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        await SeedAsync(sandbox, addr: "CurrentDocument.ShipTerms", step: "s5");

        (int code, string output, _) = sandbox.Run("asks", "--site", "lab");

        Assert.Equal(
            (0, "q1 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss\nq2 plan so-x s5 get CurrentDocument.ShipTerms screen SO301000 miss\n"),
            (code, output));
    }

    [Theory]
    [InlineData("answer", "q1")]
    [InlineData("answer", "q1", "ENTRY", "--none")]
    [InlineData("answer", "q1", "ENTRY", "--cancel")]
    [InlineData("answer", "q1", "--none", "--cancel")]
    [InlineData("answer", "q1", "ENTRY", "--none", "--cancel")]
    public async Task Answer_NotExactlyOneForm_IsUsageExitTwoAndChangesNothingAsync(params string[] arguments)
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        string entry = WriteEntry(sandbox, "{\"addr\":\"Document.ShipVia\"}");
        byte[] before = await File.ReadAllBytesAsync(AskPath(sandbox, 1), TestContext.Current.CancellationToken);

        (int code, string output, _) = sandbox.Run([.. arguments.Select(word => word is "ENTRY" ? entry : word), "--site", "lab"]);

        Assert.Equal((2, Usage), (code, output));
        Assert.Equal(before, await File.ReadAllBytesAsync(AskPath(sandbox, 1), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("q")]
    [InlineData("Q1")]
    [InlineData("q-1")]
    [InlineData("q1a")]
    [InlineData("q1234567")]
    [InlineData("../q1")]
    public async Task Answer_BadAskId_IsUsageExitTwoAsync(string id)
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", id, "--none", "--site", "lab");

        Assert.Equal((2, BadId), (code, output));
        Assert.Equal("open", State(sandbox, 1));
    }

    [Fact]
    public async Task Answer_Entry_AcceptsTheAskExitZeroAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        string entry = WriteEntry(sandbox, "{\"addr\":\"Document.ShipVia\"}");

        (int code, string output, _) = sandbox.Run("answer", "q1", entry, "--site", "lab");

        Assert.Equal((0, "q1 accepted\n"), (code, output));
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(AskPath(sandbox, 1), TestContext.Current.CancellationToken));
        Assert.Equal("accepted", document.RootElement.GetProperty("state").GetString());
        Assert.Equal("{\"addr\":\"Document.ShipVia\"}", document.RootElement.GetProperty("answer").GetRawText());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(AskPath(sandbox, 1)));
        }

        Assert.Equal((0, "no open asks\n"), Pick(sandbox.Run("asks", "--site", "lab")));
    }

    [Fact]
    public async Task Answer_None_DeclinesTheAskExitZeroAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", "--none", "--site", "lab");

        Assert.Equal((0, "q1 declined\n"), (code, output));
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(AskPath(sandbox, 1), TestContext.Current.CancellationToken));
        Assert.Equal("declined", document.RootElement.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("answer").ValueKind);
    }

    [Fact]
    public async Task Answer_Cancel_DeletesTheAskExitZeroAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", "--cancel", "--site", "lab");

        Assert.Equal((0, "q1 cancelled\n"), (code, output));
        Assert.False(File.Exists(AskPath(sandbox, 1)));
    }

    [Theory]
    [InlineData("--none")]
    [InlineData("--cancel")]
    [InlineData("ENTRY")]
    public async Task Answer_MissingAsk_IsNoAskExitOneAsync(string form)
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        string word = form is "ENTRY" ? WriteEntry(sandbox, "{\"addr\":\"Document.ShipVia\"}") : form;

        (int code, string output, _) = sandbox.Run("answer", "q9", word, "--site", "lab");

        Assert.Equal((1, "no ask q9\n"), (code, output));
    }

    [Fact]
    public async Task Answer_AskAlreadyAccepted_IsExitOneAndKeepsTheAnswerAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        string entry = WriteEntry(sandbox, "{\"addr\":\"Document.ShipVia\"}");
        _ = sandbox.Run("answer", "q1", entry, "--site", "lab");

        (int code, string output, _) = sandbox.Run("answer", "q1", "--none", "--site", "lab");

        Assert.Equal((1, "q1 is accepted\n"), (code, output));
        Assert.Equal("accepted", State(sandbox, 1));
    }

    [Theory]
    [InlineData("{\"addr\":\"Document.ShipVia\",\"why\":\"x\"}")]
    [InlineData("{\"addr\":7}")]
    [InlineData("{\"addr\":\"@/etc/passwd\"}")]
    [InlineData("not json")]
    public async Task Answer_EntryThatIsNoFlatAddr_IsRefusedExitTwoAndTheAskStaysOpenAsync(string json)
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, json), "--site", "lab");

        Assert.Equal(2, code);
        Assert.StartsWith("entry refused: ", output, StringComparison.Ordinal);
        Assert.Equal("open", State(sandbox, 1));
    }

    [Fact]
    public async Task Answer_EntryOverOneKilobyte_IsRefusedExitTwoAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);
        string entry = WriteEntry(sandbox, "{\"addr\":\"Document.ShipVia\"}" + new string(' ', 1024));

        (int code, string output, _) = sandbox.Run("answer", "q1", entry, "--site", "lab");

        Assert.Equal((2, "entry refused: the entry is over 1 KB\n"), (code, output));
        Assert.Equal("open", State(sandbox, 1));
    }

    // The layer of the site has the last word on an address: acuui refuses a CSS selector a site without a layer takes.
    [Fact]
    public async Task Answer_EntryTheAcuuiLayerRefuses_IsRefusedExitTwoAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites("\"layer\": \"acuui\", "));
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, "{\"addr\":\"css:.ship-via\"}"), "--site", "lab");

        Assert.Equal(2, code);
        Assert.StartsWith("entry refused: ", output, StringComparison.Ordinal);
        Assert.Equal("open", State(sandbox, 1));
    }

    [Fact]
    public async Task Answer_EntryTheAcuuiLayerTakes_IsAcceptedAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites("\"layer\": \"acuui\", "));
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, "{\"addr\":\"Transactions[2].InventoryID\"}"), "--site", "lab");

        Assert.Equal((0, "q1 accepted\n"), (code, output));
    }

    // A widget of a dashboard answers an ask by its GUID, its caption or a cell of it.
    [Theory]
    [InlineData("{\"addr\":\"Widget[#0f8fad5b-d9cb-469f-a165-70867728950e]\"}")]
    [InlineData("{\"addr\":\"Widget['Recent Bills']\"}")]
    [InlineData("{\"addr\":\"Widget[\\\"Recent Bills\\\"][1].Amount@title\"}")]
    public async Task Answer_EntryAWidgetAddressOfTheAcuuiLayer_IsAcceptedAsync(string json)
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites("\"layer\": \"acuui\", "));
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, json), "--site", "lab");

        Assert.Equal((0, "q1 accepted\n"), (code, output));
        Assert.Equal("accepted", State(sandbox, 1));
    }

    // A text that starts as a widget address and breaks its grammar is no answer.
    [Theory]
    [InlineData("{\"addr\":\"Widget['Recent Bills']x\"}")]
    [InlineData("{\"addr\":\"Widget[#1234]\"}")]
    [InlineData("{\"addr\":\"Widget['a'][1].X@class\"}")]
    public async Task Answer_EntryAMalformedWidgetAddress_IsRefusedExitTwoAsync(string json)
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites("\"layer\": \"acuui\", "));
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, json), "--site", "lab");

        Assert.Equal(
            (2, "entry refused: acuui takes View.Field, View[n].Field, Widget[...], a grid name or an action name\n"),
            (code, output));
        Assert.Equal("open", State(sandbox, 1));
    }

    [Fact]
    public async Task Answer_SiteWithoutALayer_TakesAnyAddressOfThePlanSchemaAsync()
    {
        using CliSandbox sandbox = new();
        await SeedAsync(sandbox);

        (int code, string output, _) = sandbox.Run("answer", "q1", WriteEntry(sandbox, "{\"addr\":\"css:.ship-via\"}"), "--site", "lab");

        Assert.Equal((0, "q1 accepted\n"), (code, output));
    }

    // plan run with "ask": true files the ask of a missed step; the line ends with it, and asks lists it.
    [Fact]
    public async Task PlanRun_AskOnAndAMiss_FilesTheAskAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites("\"ask\": true, "));
        sandbox.MakeStateDirectory("lab");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        host.Opens["/missing"] = new Answer("not found: /missing", ExitCode.CheckFalse);

        (int code, string output, _) = sandbox.Run("plan", "run", WritePlan(sandbox));

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1, code);
        Assert.EndsWith("; asked q1", lines[1], StringComparison.Ordinal);
        Assert.True(File.Exists(AskPath(sandbox, 1)));
        Assert.Equal((0, "q1 plan p1 s2 open /missing screen SO301000 miss\n"), Pick(sandbox.Run("asks", "--site", "lab")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"ask\": false, ")]
    public async Task PlanRun_AskOffAndAMiss_FilesNothingAsync(string ask)
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(ask));
        sandbox.MakeStateDirectory("lab");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        host.Opens["/missing"] = new Answer("not found: /missing", ExitCode.CheckFalse);

        (int code, string output, _) = sandbox.Run("plan", "run", WritePlan(sandbox));

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1, code);
        Assert.Matches(@"^s2 open /missing fail miss: want ""exit 0"" got not found: /missing \d+\.\ds$", lines[1]);
        Assert.False(Directory.Exists(Path.Combine(sandbox.StateOf("lab"), "asks")));
    }

    private static (int Code, string Out) Pick((int Code, string Out, string Error) run) => (run.Code, run.Out);

    private static string Sites(string more)
    {
        return "{ \"sites\": { \"lab\": { \"baseUrl\": \"http://127.0.0.1:5000/\", " + more
            + "\"loginProbe\": { \"url\": \"/p\", \"selector\": \"#x\" } } } }";
    }

    private static string WritePlan(CliSandbox sandbox)
    {
        string file = Path.Combine(sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(
            file,
            "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"steps\":["
                + "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000?OrderNbr=1\"},{\"id\":\"s2\",\"cmd\":\"open\",\"addr\":\"/missing\"}]}");
        return file;
    }

    private static string WriteEntry(CliSandbox sandbox, string json)
    {
        string file = Path.Combine(sandbox.Root, "entry-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, json);
        return file;
    }

    private static string AskPath(CliSandbox sandbox, int number) =>
        Path.Combine(sandbox.StateOf("lab"), "asks", "q-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");

    private static string? State(CliSandbox sandbox, int number)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(AskPath(sandbox, number)));
        return document.RootElement.GetProperty("state").GetString();
    }

    // An open ask of the site lab, filed through the queue as a plan run files it.
    private static async Task SeedAsync(CliSandbox sandbox, string addr = "CurrentDocument.ShipVia", string step = "s4")
    {
        sandbox.MakeStateDirectory("lab");
        AskOutcome outcome = await new AskStore(sandbox.StateOf("lab"), TimeProvider.System).FileAsync(
            new AskRequest
            {
                Plan = "so-x",
                PlanSha256 = new string('a', 64),
                Run = "r-1",
                Step = step,
                Command = "get",
                Addr = addr,
                Screen = "SO301000",
                Why = "miss",
            },
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);
        Assert.Equal(AskOutcomeKind.Asked, outcome.Kind);
    }
}
