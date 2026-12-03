using System.Text.Json;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The asks of a plan run: a step of pre or steps whose final verdict is miss or hidden asks the queue once, after its
// within_s retries, with the screen of the plan's last open before it; evidence, cleanup and other non-passes never
// ask; the stdout line ends with what the queue did and the result file names it.
public sealed class AskRunnerTests
{
    private const string Path = "/state/lab/plans/results/p1-20260101-120000000-abc123.json";
    private const string Miss = "unknown field: Order.Status";

    [Fact]
    public async Task Run_MissAfterWithinRetries_AsksOnceWithTheFactsOfTheStepAsync()
    {
        CompiledPlan plan = Compiled(Json(
            Step("s1", "open", ",\"addr\":\"SO301000?OrderNbr=SO1\"") + "," + Get("s2", within: "0.5"),
            ",\"briefKey\":\"bk-1\""));
        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1);
        FakeAsks asks = new();

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 fail miss"], Records(result));
        Assert.Equal(3, host.Calls.Count(call => call is "get Order.Status"));
        AskRequest request = Assert.Single(asks.Requests);
        Assert.True(asks.Waits[0] > TimeSpan.Zero);
        Assert.Equal(
            new AskRequest
            {
                Plan = "p1",
                PlanSha256 = plan.Sha256,
                Run = RunId,
                Step = "s2",
                Command = "get",
                Addr = "Order.Status",
                Screen = "SO301000",
                BriefKey = "bk-1",
                Why = "miss",
            },
            request);
    }

    [Fact]
    public async Task Run_Hidden_AsksWithWhyHiddenAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "not shown: Order.Status on tab b\"Shipping\"", 1);
        FakeAsks asks = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail hidden"], Records(result));
        Assert.Equal("hidden", Assert.Single(asks.Requests).Why);
    }

    // A press step whose element does not hold the focus fails hidden and asks with why hidden, as a step whose element
    // is not shown.
    [Theory]
    [InlineData("no focus: Order.Status")]
    [InlineData("not shown: Order.Status")]
    public async Task Run_PressThatTakesNoFocus_AsksWithWhyHiddenAsync(string line)
    {
        ScriptHost host = new ScriptHost().On("press Enter Order.Status", line, 1);
        FakeAsks asks = new();
        string json = Json(Step("s1", "press", ",\"value\":\"Enter\",\"addr\":\"Order.Status\""));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail hidden"], Records(result));
        AskRequest request = Assert.Single(asks.Requests);
        Assert.Equal(("hidden", "press", "Order.Status"), (request.Why, request.Command, request.Addr));
    }

    [Theory]
    [InlineData("not found: Order.Status")]
    [InlineData("0 matches: \"Order.Status\"")]
    public async Task Run_OtherMissLines_AskAsync(string line)
    {
        FakeAsks asks = new();

        ScriptHost host = new ScriptHost().On("get Order.Status", line, 1);
        _ = await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal("miss", Assert.Single(asks.Requests).Why);
    }

    [Fact]
    public async Task Run_MissInPre_AsksAsync()
    {
        FakeAsks asks = new();
        string json = Json(Step("s1", "mark"), ",\"pre\":[" + Get("p1") + "]");

        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1);
        _ = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal("p1", Assert.Single(asks.Requests).Step);
    }

    // The screen is the last open before the step in pre and steps, cut at '?'; an open after the step is not it.
    [Fact]
    public async Task Run_SeveralOpens_TheScreenIsTheLastOneBeforeTheStepCutAtTheQueryAsync()
    {
        string json = Screens(
            Step("s1", "open", ",\"addr\":\"SO302000\"") + "," + Step("s2", "open", ",\"addr\":\"SO301000?OrderType=SO&OrderNbr=1\"") + ","
                + Get("s3") + "," + Step("s4", "open", ",\"addr\":\"AR301000\"") + "," + Get("s5", addr: "Order.Total"),
            ",\"limits\":{\"on_fail\":\"continue\"},\"pre\":[" + Step("p1", "open", ",\"addr\":\"IN202500\"") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1).On("get Order.Total", "unknown field: Order.Total", 1);
        FakeAsks asks = new();

        _ = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s3 SO301000", "s5 AR301000"], asks.Requests.Select(request => request.Step + " " + request.Screen), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Run_OpenOnlyInPre_IsTheScreenOfAStepAsync()
    {
        string json = Json(Get("s1"), ",\"pre\":[" + Step("p1", "open", ",\"addr\":\"SO301000?x=1\"") + "]");
        FakeAsks asks = new();

        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1);
        _ = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal("SO301000", Assert.Single(asks.Requests).Screen);
    }

    [Fact]
    public async Task Run_NoOpenBeforeTheStep_TheScreenIsEmptyAsync()
    {
        string json = Json(Get("s1") + "," + Step("s2", "open", ",\"addr\":\"SO301000\""), ",\"limits\":{\"on_fail\":\"continue\"}");
        FakeAsks asks = new();

        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1);
        _ = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, Assert.Single(asks.Requests).Screen);
    }

    // The screen is plan text: the page the open landed on (its answer) never becomes the screen.
    [Fact]
    public async Task Run_OpenThatLandedElsewhere_TheScreenIsStillThePlansAsync()
    {
        string json = Json(Step("s1", "open", ",\"addr\":\"SO301000\"") + "," + Get("s2"));
        ScriptHost host = new ScriptHost()
            .On("open SO301000", "opened http://h/Main?ScreenId=AR301000 title=p\"Invoices\"").On("get Order.Status", Miss, 1);
        FakeAsks asks = new();

        _ = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal("SO301000", Assert.Single(asks.Requests).Screen);
    }

    [Fact]
    public async Task Run_EvidenceAndCleanupMisses_NeverAskAsync()
    {
        string json = Json(
            Step("s1", "mark"),
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"Order.Status\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Gone\"") + ","
                + Step("c2", "get", ",\"addr\":\"Order.Total\"") + "]");
        ScriptHost host = new ScriptHost()
            .On("shot Order.Status", "not found: Order.Status", 1).On("act Gone", "0 matches: \"Gone\"", 1)
            .On("get Order.Total", "not shown: Order.Total", 1);
        FakeAsks asks = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "e1 fail miss", "c1 fail miss", "c2 fail hidden"], Records(result));
        Assert.Empty(asks.Requests);
    }

    [Theory]
    [InlineData("p\"On Hold\"", 0)]
    [InlineData("busy", 4)]
    [InlineData("site unavailable", 3)]
    [InlineData("bad selector: x", 2)]
    public async Task Run_NonPassThatIsNoMiss_NeverAsksAsync(string line, int code)
    {
        FakeAsks asks = new();

        ScriptHost host = new ScriptHost().On("get Order.Status", line, code);
        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.NotEqual(StepStatus.Pass, result.Records[0].Status);
        Assert.Empty(asks.Requests);
        Assert.Null(result.Records[0].Ask);
    }

    // A miss that turns into a pass within its within_s asks nothing.
    [Fact]
    public async Task Run_MissThenPassWithinRetries_NeverAsksAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1).On("get Order.Status", "p\"Open\"");
        FakeAsks asks = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", within: "1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
        Assert.Empty(asks.Requests);
    }

    [Fact]
    public async Task Run_AsksOff_NamesNoAskAndEndsTheLineWithItsTimeAsync()
    {
        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Get("s1"))), new ScriptHost().On("get Order.Status", Miss, 1), new AutoClock(), asks: null, TestContext.Current.CancellationToken);

        Assert.Null(result.Records[0].Ask);
        Assert.Equal("s1 get Order.Status fail miss: want \"Open\" got unknown field: Order.Status 0.0s", PlanStdout.Lines(result, Path)[1]);
    }

    [Theory]
    [InlineData(AskOutcomeKind.Asked, 7, null, "; asked q7")]
    [InlineData(AskOutcomeKind.AlreadyAsked, 7, null, "; asked q7")]
    [InlineData(AskOutcomeKind.Answered, 7, "Document.ShipVia", "; answered q7: Document.ShipVia")]
    [InlineData(AskOutcomeKind.Declined, 7, null, "; declined q7")]
    [InlineData(AskOutcomeKind.Busy, 0, null, "; ask queue busy")]
    [InlineData(AskOutcomeKind.Full, 0, null, "; ask queue full")]
    public async Task Lines_MissThatAsked_EndWithWhatTheQueueDidAsync(AskOutcomeKind kind, int number, string? addr, string suffix)
    {
        FakeAsks asks = new() { Outcome = new AskOutcome(kind, number, addr) };

        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1);
        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        Assert.Equal("s1 get Order.Status fail miss: want \"Open\" got unknown field: Order.Status 0.0s" + suffix, PlanStdout.Lines(result, Path)[1]);
    }

    // A long page answer is cut so the line keeps its suffix within 300 characters.
    [Theory]
    [InlineData(AskOutcomeKind.Asked, "; asked q123456")]
    [InlineData(AskOutcomeKind.Busy, "; ask queue busy")]
    public async Task Lines_LongAnswerThatAsked_StayWithinThreeHundredAndKeepTheSuffixAsync(AskOutcomeKind kind, string suffix)
    {
        FakeAsks asks = new() { Outcome = new AskOutcome(kind, kind is AskOutcomeKind.Asked ? 123456 : 0) };
        ScriptHost host = new ScriptHost().On("get Order.Status", "not found: " + new string('x', 2000), 1);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks, TestContext.Current.CancellationToken);

        string line = PlanStdout.Lines(result, Path)[1];
        Assert.InRange(line.Length, 250, 300);
        Assert.EndsWith(suffix, line, StringComparison.Ordinal);
    }

    // The orchestrator's answer echoed in the suffix is its own text: a long one does not push the line past 300.
    [Fact]
    public async Task Lines_LongAnswerAndLongAnsweredAddr_StayWithinThreeHundredAsync()
    {
        string addr = new('A', 256);
        FakeAsks asks = new() { Outcome = new AskOutcome(AskOutcomeKind.Answered, 999_999, addr) };
        string json = Json(Step("s1", "get", ",\"addr\":\"" + new string('B', 256) + "\""));
        ScriptHost host = new ScriptHost().On("get " + new string('B', 256), "not found: " + new string('x', 2000), 1);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken);

        string line = PlanStdout.Lines(result, Path)[1];
        Assert.InRange(line.Length, 1, 300);
        Assert.Contains("; answered q999999: ", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AskOutcomeKind.Asked, 7, "q7")]
    [InlineData(AskOutcomeKind.AlreadyAsked, 7, "q7")]
    [InlineData(AskOutcomeKind.Answered, 7, "q7")]
    [InlineData(AskOutcomeKind.Declined, 7, "q7")]
    [InlineData(AskOutcomeKind.Busy, 0, null)]
    [InlineData(AskOutcomeKind.Full, 0, null)]
    public async Task ResultFile_MissThatAsked_HoldsTheAskIdAsync(AskOutcomeKind kind, int number, string? id)
    {
        FakeAsks asks = new() { Outcome = new AskOutcome(kind, number, kind is AskOutcomeKind.Answered ? "Document.ShipVia" : null) };
        string json = Json(Get("s1") + "," + Get("s2", addr: "Order.Total"), ",\"limits\":{\"on_fail\":\"continue\"}");
        ScriptHost host = new ScriptHost().On("get Order.Status", Miss, 1).On("get Order.Total", "p\"On Hold\"");

        using JsonDocument document = JsonDocument.Parse(PlanResultFile.Bytes(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks, TestContext.Current.CancellationToken)));

        JsonElement[] steps = [.. document.RootElement.GetProperty("steps").EnumerateArray()];
        Assert.Equal(id, Ask(steps[0]));
        Assert.Equal(id is null ? JsonValueKind.Null : JsonValueKind.String, steps[0].GetProperty("ask").ValueKind);
        Assert.Equal(JsonValueKind.Null, steps[1].GetProperty("ask").ValueKind);
    }

    // The real queue under a run: the ask file holds plan text only, never the page's answer.
    [Fact]
    public async Task Run_WithTheRealQueue_FilesAnAskWithoutPageTextAsync()
    {
        using TempDirectory temp = new();
        _ = Directory.CreateDirectory(temp.Path);
        AutoClock clock = new();
        ScriptHost host = new ScriptHost(clock).On("get Order.Status", "not found: Order.Status near p\"PAGE-SECRET-42\"", 1);
        string json = Json(Step("s1", "open", ",\"addr\":\"SO301000\"") + "," + Get("s2"));

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(json), host, clock, new AskStore(temp.Path, clock), TestContext.Current.CancellationToken);

        Assert.Equal("q1", result.Records[1].Ask);
        Assert.EndsWith("; asked q1", PlanStdout.Lines(result, Path)[1], StringComparison.Ordinal);
        string file = await File.ReadAllTextAsync(System.IO.Path.Combine(temp.Path, "asks", "q-1.json"), TestContext.Current.CancellationToken);
        Assert.Contains("\"addr\":\"Order.Status\"", file, StringComparison.Ordinal);
        Assert.DoesNotContain("PAGE-SECRET-42", file, StringComparison.Ordinal);
    }

    // A plan of several screens: each may be opened.
    private static string Screens(string steps, string more)
    {
        return "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\",\"SO302000\",\"AR301000\",\"IN202500\"]"
            + more + ",\"steps\":[" + steps + "]}";
    }

    private static string Get(string id, string addr = "Order.Status", string? within = null)
    {
        string expect = "\"value\":\"Open\"" + (within is null ? string.Empty : ",\"within_s\":" + within);
        return Step(id, "get", ",\"addr\":\"" + addr + "\",\"expect\":{" + expect + "}");
    }

    private static string? Ask(JsonElement step) =>
        step.TryGetProperty("ask", out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // An ask queue that records every request and answers with one outcome.
    private sealed class FakeAsks : IAskStore
    {
        public List<AskRequest> Requests { get; } = [];

        public AskOutcome Outcome { get; init; } = new(AskOutcomeKind.Asked, 1);

        // The waits the run offered for the lock, one per request.
        public List<TimeSpan> Waits { get; } = [];

        public Task<AskOutcome> FileAsync(AskRequest request, TimeSpan wait, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Waits.Add(wait);
            return Task.FromResult(Outcome);
        }
    }
}
