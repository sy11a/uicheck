using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The tab step of a plan: {"cmd":"tab","value":"t2"} switches the current tab and reads (it may wait with within_s);
// "value": "new" or "close" with "addr" opens a target in a new tab or closes a tab, and writes. A new tab opens only
// what an open of the plan may open. The words reach the parser and the host value first, then the address. The notes
// of the tabs at the end of an answer are never judged as the answer of the step.
public sealed class PlanTabTests
{
    // A word no refusal may show.
    private const string Planted = "Zq9planted";

    private static string Tab(string id, string value, string? addr = null, string more = "") =>
        Step(id, "tab", ",\"value\":\"" + value + "\"" + (addr is null ? string.Empty : ",\"addr\":\"" + addr + "\"") + more);

    // The three forms pass, value first, then the address.
    [Theory]
    [InlineData("t2", null, "t2")]
    [InlineData("3", null, "3")]
    [InlineData("new", "SO301000", "new|SO301000")]
    [InlineData("new", "SO301000?OrderNbr=000001", "new|SO301000?OrderNbr=000001")]
    [InlineData("new", "/__tabs", "new|/__tabs")]
    [InlineData("close", "t2", "close|t2")]
    public void Compile_TheThreeForms_PassValueFirst(string value, string? addr, string args)
    {
        FakeParser parser = new();

        CompiledPlan plan = Compile(Json(Tab("s1", value, addr)), parser: parser).Plan!;

        Assert.NotNull(plan);
        Assert.Equal(args.Split('|'), plan.Steps[0].Args);
        Assert.Equal(["tab|--|" + args], parser.Checked);
    }

    // A switch reads and writes nothing; a new tab and a close write and read nothing.
    [Theory]
    [InlineData("t2", null, true, false)]
    [InlineData("new", "SO301000", false, true)]
    [InlineData("close", "t2", false, true)]
    public void Compile_ASwitchReads_NewAndCloseWrite(string value, string? addr, bool read, bool write)
    {
        PlanStep step = Compiled(Json(Tab("s1", value, addr))).Steps[0];

        Assert.Equal((read, write), (step.IsRead, step.IsWrite));
        Assert.Equal(write, step.ChangesTabs);
    }

    // A switch may wait for its tab to come; a new tab and a close may not wait.
    [Fact]
    public void Compile_WithinOnASwitch_Passes_OnNewOrClose_IsRefused()
    {
        CompiledPlan plan = Compiled(Json(Tab("s1", "t2", more: ",\"expect\":{\"within_s\":5}")));

        Assert.Equal(5, plan.Steps[0].Expect.WithinSeconds);
        Assert.Equal(
            "plan refused: step s1: within_s is for reads only (get hover net errors find cache tab frame)",
            Refusal(Json(Tab("s1", "new", "SO301000", ",\"expect\":{\"within_s\":1}"))));
        Assert.Equal(
            "plan refused: step s1: within_s is for reads only (get hover net errors find cache tab frame)",
            Refusal(Json(Tab("s1", "close", "t2", ",\"expect\":{\"within_s\":1}"))));
    }

    // The fields: a switch takes value alone; new and close take value and addr; nothing else.
    [Theory]
    [InlineData("")]
    [InlineData(",\"addr\":\"t2\"")]
    [InlineData(",\"value\":\"t2\",\"addr\":\"x\"")]
    [InlineData(",\"value\":\"new\"")]
    [InlineData(",\"value\":\"close\"")]
    [InlineData(",\"value\":\"t2\",\"glob\":\"*\"")]
    [InlineData(",\"value\":\"new\",\"addr\":\"SO301000\",\"path\":\"p\"")]
    [InlineData(",\"value\":\"NEW\",\"addr\":\"SO301000\"")]
    public void Compile_ATabStepWithTheWrongFields_IsRefused(string fields) =>
        Assert.Equal("plan refused: step s1: tab takes value t<n>, or new or close with addr", Refusal(Json(Step("s1", "tab", fields))));

    // Words the tab command does not take refuse the plan with the usage line, never echoing the words.
    [Theory]
    [InlineData("t0", null)]
    [InlineData("tx", null)]
    [InlineData(Planted, null)]
    [InlineData("close", Planted)]
    [InlineData("close", "t0")]
    public void Compile_WordsTheTabCommandDoesNotTake_AreRefused(string value, string? addr)
    {
        string refusal = Refusal(Json(Tab("s1", value, addr)));

        Assert.Equal("plan refused: step s1: tab takes t<n>, new <target> or close t<n>", refusal);
        Assert.DoesNotContain(Planted, refusal, StringComparison.Ordinal);
    }

    // A new tab opens what an open of the plan may open: a target of the plan or a site-relative path, never an
    // absolute URL.
    [Theory]
    [InlineData("http://evil.example/x")]
    [InlineData("//evil.example/x")]
    [InlineData("SO999999")]
    [InlineData("a\\\\b")]
    [InlineData("/a://b")]
    public void Compile_ANewTabOfWhatAnOpenMayNotOpen_IsRefused(string target)
    {
        Assert.Equal(
            "plan refused: step s1: open takes a target of the plan or a site-relative path, never an absolute URL",
            Refusal(Json(Tab("s1", "new", target))));
    }

    // The words are checked once the placeholders are filled in, in every phase.
    [Fact]
    public void Compile_TabWordsFromData_AreCheckedOnceFilledIn()
    {
        CompiledPlan good = Compiled(Json(Tab("s1", "{t}") + "," + Tab("s2", "new", "{target}"), ",\"data\":{\"t\":\"t2\",\"target\":\"SO301000\"}"));
        string bad = Refusal(Json(Tab("s1", "{t}"), ",\"data\":{\"t\":\"" + Planted + "\"}"));
        string far = Refusal(Json(Tab("s1", "new", "{target}"), ",\"data\":{\"target\":\"http://evil.example/\"}"));
        string cleanup = Refusal(Json(Step("s1", "mark"), ",\"cleanup\":[" + Tab("c1", "close", "tx") + "]"));

        Assert.Equal(["t2"], good.Steps[0].Args);
        Assert.Equal(["new", "SO301000"], good.Steps[1].Args);
        Assert.Equal("plan refused: step s1: tab takes t<n>, new <target> or close t<n>", bad);
        Assert.Equal("plan refused: step s1: open takes a target of the plan or a site-relative path, never an absolute URL", far);
        Assert.Equal("plan refused: step c1: tab takes t<n>, new <target> or close t<n>", cleanup);
    }

    // A tab step takes no expectation of a value: only the keys of any step.
    [Fact]
    public void Compile_ATabStepWithAValueExpectation_IsRefused()
    {
        string refusal = Refusal(Json(Tab("s1", "t2", more: ",\"expect\":{\"value\":\"x\"}")));

        Assert.StartsWith("plan refused: step s1 expect", refusal, StringComparison.Ordinal);
    }

    // In a check "effect" is for an act or a press only: a tab step that carries it is refused, so a new tab or a close
    // can never be marked as no write.
    [Theory]
    [InlineData("new", "SO301000")]
    [InlineData("close", "t2")]
    [InlineData("t2", null)]
    public void Compile_ATabStepInACheckWithAnEffect_IsRefused(string value, string? addr)
    {
        string tab = Tab("s2", value, addr, ",\"effect\":\"read\"");

        string refusal = CheckKit.Refusal(CheckKit.Doc(plan: CheckKit.PlanOf(CheckKit.Open + "," + tab)));

        Assert.Equal("check refused: step s2: effect is for an act or a press only", refusal);
    }

    // The run sends the value first, then the address, and a switch that answered exit 0 passes.
    [Fact]
    public async Task Run_TabSteps_ReachTheHostValueFirstAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("tab new SO301000", "new tab t2: opened http://h/SO301000")
            .On("tab t1", "switched to t1 http://h/SO301000")
            .On("tab close t2", "closed tab t2; current t1");
        string json = Json(Tab("s1", "new", "SO301000") + "," + Tab("s2", "t1") + "," + Tab("s3", "close", "t2"));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["tab new SO301000", "tab t1", "tab close t2"], host.Calls);
        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal([true, false, true], result.Records.Select(record => record.WriteRan));
    }

    // A switch to a tab that is not there yet is a read that may wait: within_s tries it again until the tab came.
    [Fact]
    public async Task Run_ASwitchWithWithin_TriesAgainUntilTheTabCameAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("tab t2", "no tab t2: open tabs t1", 2)
            .On("tab t2", "switched to t2 http://h/x");

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Tab("s1", "t2", more: ",\"expect\":{\"within_s\":5}"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
        Assert.Equal(["tab t2", "tab t2"], host.Calls);
    }

    // The notes of the tabs at the end of an answer are the session's: a get is judged on its own answer.
    [Theory]
    [InlineData("p\"Open\"; opened tab t2 http://h/x", "pass")]
    [InlineData("p\"Open\"; opened tab t2 http://h/x loading; closed tab t3 (cap); +2 more tab notes: tabs", "pass")]
    [InlineData("p\"Open\"; 2 other tabs lost", "pass")]
    [InlineData("page restarted: reopened http://h/x, marks lost; p\"Open\"; 1 other tab lost", "pass")]
    [InlineData("p\"Open; opened tab t2 http://h/x\"", "fail")]
    [InlineData("p\"Open\\\"; opened tab t2 http://h/x\"", "fail")]
    public async Task Run_AGetWithTabNotes_IsJudgedOnItsOwnAnswerAsync(string answer, string status)
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", answer);
        string get = Step("s1", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(get)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.StartsWith("s1 " + status, Records(result)[0], StringComparison.Ordinal);
    }

    // The same for a net with a path: a note after its matches is no match.
    [Fact]
    public async Task Run_ANetWithTabNotes_IsJudgedOnItsOwnAnswerAsync()
    {
        ScriptHost host = new ScriptHost().On(
            "net *save* status",
            "1 match: POST /api/save 200 12 B status=p\"Saved\"; opened tab t2 http://h/x; closed tab t2");
        string net = Step("s1", "net", ",\"glob\":\"*save*\",\"path\":\"status\",\"expect\":{\"count\":1,\"value\":\"Saved\"}");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(net)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
    }

    // A plan reads the net of its current tab only: a glob that is the option of every tab is refused.
    [Fact]
    public void Compile_ANetWhoseGlobIsTheOptionOfEveryTab_IsRefused()
    {
        string refusal = Refusal(Json(Step("s1", "net", ",\"glob\":\"--all-tabs\"")));
        CompiledPlan plan = Compiled(Json(Step("s1", "net", ",\"glob\":\"*all-tabs*\"")));

        Assert.Equal("plan refused: step s1: the glob --all-tabs is refused", refusal);
        Assert.Equal(["*all-tabs*"], plan.Steps[0].Args);
    }
}
