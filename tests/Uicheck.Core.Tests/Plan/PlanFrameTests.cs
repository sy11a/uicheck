using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The frame step of a plan: {"cmd":"frame","value":"#x"} makes a frame the current one and reads (it may wait with
// within_s); value is required, nothing else is taken. Its words are those of the frame command, checked once the
// placeholders are filled in and never echoed. The answers of the steps in a frame are classed as any other: a frame
// that went is frame-gone, a frame that never came is a miss.
public sealed class PlanFrameTests
{
    // A word no refusal may show.
    private const string Planted = "Zq9planted";

    private const string FieldsLine = "plan refused: step s1: frame takes value (top, #<id> or a frame name)";

    private const string WordsLine = "plan refused: step s1: frame takes top, #<id> or a frame name";

    private static string Frame(string id, string value, string more = "") =>
        Step(id, "frame", ",\"value\":\"" + value + "\"" + more);

    // The three forms pass as the one word of the step, through the parser of the command line.
    [Theory]
    [InlineData("top")]
    [InlineData("#x")]
    [InlineData("#a_b-c:d.e")]
    [InlineData("main")]
    public void Compile_TheThreeForms_PassAsTheOneWord(string value)
    {
        FakeParser parser = new();

        CompiledPlan plan = Compile(Json(Frame("s1", value)), parser: parser).Plan!;

        Assert.NotNull(plan);
        Assert.Equal([value], plan.Steps[0].Args);
        Assert.Equal(["frame|--|" + value], parser.Checked);
    }

    // A switch of the frame reads and writes nothing, and changes no tab.
    [Fact]
    public void Compile_AFrameStep_IsAReadThatWritesNothing()
    {
        PlanStep step = Compiled(Json(Frame("s1", "#x"))).Steps[0];

        Assert.Equal((true, false, false), (step.IsRead, step.IsWrite, step.ChangesTabs));
    }

    // A switch may wait for its frame to come.
    [Fact]
    public void Compile_WithinOnAFrameStep_Passes()
    {
        CompiledPlan plan = Compiled(Json(Frame("s1", "#x", ",\"expect\":{\"within_s\":5}")));

        Assert.Equal(5, plan.Steps[0].Expect.WithinSeconds);
    }

    // An empty value is refused as any empty value of a plan.
    [Fact]
    public void Compile_AnEmptyValue_IsRefused() =>
        Assert.Equal("plan refused: step s1: value takes 1 to 256 characters", Refusal(Json(Frame("s1", string.Empty))));

    // The fields: value alone; no value, an address, a glob or a path refuse the plan.
    [Theory]
    [InlineData("")]
    [InlineData(",\"addr\":\"#x\"")]
    [InlineData(",\"value\":\"#x\",\"addr\":\"css:#x\"")]
    [InlineData(",\"value\":\"#x\",\"glob\":\"*\"")]
    [InlineData(",\"value\":\"#x\",\"path\":\"p\"")]
    public void Compile_AFrameStepWithTheWrongFields_IsRefused(string fields) =>
        Assert.Equal(FieldsLine, Refusal(Json(Step("s1", "frame", fields))));

    // Words the frame command does not take refuse the plan with the usage line, never echoing the words.
    [Theory]
    [InlineData("#")]
    [InlineData("# x")]
    [InlineData("#x y")]
    [InlineData("#x\\\"")]
    [InlineData("Top")]
    [InlineData(Planted)]
    [InlineData("#" + Planted + "]")]
    public void Compile_WordsTheFrameCommandDoesNotTake_AreRefused(string value)
    {
        string refusal = Refusal(Json(Frame("s1", value)));

        Assert.Equal(WordsLine, refusal);
        Assert.DoesNotContain(Planted, refusal, StringComparison.Ordinal);
    }

    // The words are checked once the placeholders are filled in, in every phase (a value of the data holds no #, so an
    // id comes as #{key}).
    [Fact]
    public void Compile_FrameWordsFromData_AreCheckedOnceFilledIn()
    {
        CompiledPlan good = Compiled(Json(Frame("s1", "#{f}") + "," + Frame("s2", "{n}"), ",\"data\":{\"f\":\"x\",\"n\":\"main\"}"));
        string bad = Refusal(Json(Frame("s1", "{f}"), ",\"data\":{\"f\":\"" + Planted + "\"}"));
        string spaced = Refusal(Json(Frame("s1", "#{f}"), ",\"data\":{\"f\":\"a b\"}"));
        string cleanup = Refusal(Json(Step("s1", "mark"), ",\"cleanup\":[" + Frame("c1", "a b") + "]"));

        Assert.Equal(["#x"], good.Steps[0].Args);
        Assert.Equal(["main"], good.Steps[1].Args);
        Assert.Equal(WordsLine, bad);
        Assert.Equal(WordsLine, spaced);
        Assert.DoesNotContain(Planted, bad, StringComparison.Ordinal);
        Assert.Equal("plan refused: step c1: frame takes top, #<id> or a frame name", cleanup);
    }

    // The list of the frames is no command of a plan.
    [Fact]
    public void Compile_AFramesStep_IsOffTheAllowList()
    {
        Assert.Equal(
            "plan refused: step s1: cmd frames is not allowed (open get set act press hover tab frame dialog mark net errors find cache shot)",
            Refusal(Json(Step("s1", "frames"))));
    }

    // A frame step takes no expectation of a value, and in a check no effect.
    [Fact]
    public void Compile_AFrameStepWithAValueExpectationOrAnEffect_IsRefused()
    {
        string value = Refusal(Json(Frame("s1", "#x", ",\"expect\":{\"value\":\"x\"}")));
        string effect = CheckKit.Refusal(CheckKit.Doc(plan: CheckKit.PlanOf(CheckKit.Open + "," + Frame("s2", "#x", ",\"effect\":\"read\""))));

        Assert.StartsWith("plan refused: step s1 expect", value, StringComparison.Ordinal);
        Assert.Equal("check refused: step s2: effect is for an act or a press only", effect);
    }

    // The run sends the word, and a switch that answered exit 0 passes; the steps after it go to the host as before.
    [Fact]
    public async Task Run_FrameSteps_ReachTheHostAndPassAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("frame #x", "frame #x http://h/x")
            .On("get Order.Status", "p\"Open\"")
            .On("frame top", "frame top http://h/");
        string json = Json(
            Frame("s1", "#x") + "," + Step("s2", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}") + "," + Frame("s3", "top"));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["frame #x", "get Order.Status", "frame top"], host.Calls);
        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal([false, false, false], result.Records.Select(record => record.WriteRan));
    }

    // A frame that has not come is a read that may wait: within_s tries it again until the frame came.
    [Fact]
    public async Task Run_ASwitchWithWithin_TriesAgainUntilTheFrameCameAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("frame #late", "no frame #late", 1)
            .On("frame #late", "frame #late http://h/late");

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Frame("s1", "#late", ",\"expect\":{\"within_s\":15}"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
        Assert.Equal(["frame #late", "frame #late"], host.Calls);
    }

    // The failures of a frame step and of a step in a frame that went, as the reason table classes them: no frame is a
    // miss, a frame that went is frame-gone, another origin and a frame the tool cannot read are the site's.
    [Theory]
    [InlineData("frame #x", "no frame #x", 1, "s1 fail miss")]
    [InlineData("frame #x", "frame #x cross-origin", 3, "s1 error site")]
    [InlineData("frame #x", "frame #x unreadable", 3, "s1 error site")]
    [InlineData("get Order.Status", "frame gone: Order.Status", 1, "s2 fail frame-gone")]
    [InlineData("get Order.Status", "frame gone: get", 1, "s2 fail frame-gone")]
    public async Task Run_AFailureInAFrame_HasItsWordAsync(string request, string line, int code, string record)
    {
        ScriptHost host = new ScriptHost().On(request, line, code);
        string json = Json(Frame("s1", "#x") + "," + Step("s2", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}"));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Contains(record, Records(result), StringComparer.Ordinal);
    }

    // A step that wants its element absent (exit 1, or a find of no match) never passes on an answer of a frame that
    // went: it fails as frame-gone. A switch answered no frame still meets its exit 1.
    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"exit\":1}}", "get Order.Status", "frame gone: Order.Status")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"Save\",\"expect\":{\"exit\":1}}", "act Save", "frame gone: act")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"find\",\"value\":\"Save\",\"expect\":{\"count\":0}}", "find Save", "frame gone: Save")]
    public async Task Run_ANegativeStepAnsweredFrameGone_FailsAsFrameGoneAsync(string step, string request, string line)
    {
        ScriptHost host = new ScriptHost().On(request, line, 1);

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Frame("s1", "#x") + "," + step)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 fail frame-gone"], Records(result));
    }

    [Fact]
    public async Task Run_ASwitchThatExpectsNoFrame_PassesOnNoFrameAsync()
    {
        ScriptHost host = new ScriptHost().On("frame #x", "no frame #x", 1);

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Frame("s1", "#x", ",\"expect\":{\"exit\":1}"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
    }

    // In a check the same answers are grounding failures of the step, never a prediction.
    [Theory]
    [InlineData("frame gone: Order.Status", "s2 fail frame-gone")]
    [InlineData("frame gone: get", "s2 fail frame-gone")]
    public async Task CheckRun_AStepInAFrameThatWent_IsFrameGoneAsync(string line, string record)
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", line, 1);
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(CheckKit.GreenSteps))).Plan;

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(record, Records(result)[1]);
        Assert.Equal(ReasonClass.Grounding, Reason.ClassOf("frame-gone"));
    }
}
