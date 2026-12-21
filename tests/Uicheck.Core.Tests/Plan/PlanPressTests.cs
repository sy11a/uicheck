using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The press step of a plan: "value" is the key and "addr" may name the element; the key fits the grammar of keys once
// its placeholders are filled in, else the plan is refused naming the step alone; the step reaches the parser and the
// host key first; it is a write unless a check marks it "effect": "read".
public sealed class PlanPressTests
{
    // A key no refusal may show.
    private const string Planted = "Zq9planted";

    private static string Press(string id, string key, string? addr = null, string more = "") =>
        Step(id, "press", ",\"value\":\"" + key + "\"" + (addr is null ? string.Empty : ",\"addr\":\"" + addr + "\"") + more);

    [Fact]
    public void Compile_PressWithAKeyAlone_PassesWithTheKeyAsItsOneArgument()
    {
        CompiledPlan plan = Compiled(Json(Press("s1", "Escape")));

        Assert.Equal(["Escape"], plan.Steps[0].Args);
        Assert.Equal(("press", "Escape", null), (plan.Steps[0].Command, plan.Steps[0].Value, plan.Steps[0].Addr));
    }

    // The key goes first and the address second, as the command line takes them.
    [Fact]
    public void Compile_PressWithAKeyAndAnAddress_PassesKeyFirst()
    {
        CompiledPlan plan = Compiled(Json(Press("s1", "Control+s", "css:#grid")));

        Assert.Equal(["Control+s", "css:#grid"], plan.Steps[0].Args);
    }

    [Fact]
    public void Compile_PressSteps_PassTheParserAsPressThenDashDashThenTheKeyThenTheAddress()
    {
        FakeParser parser = new();

        _ = Compile(Json(Press("s1", "Escape") + "," + Press("s2", "Enter", "Order.Lines[0].Qty")), parser: parser).Plan;

        Assert.Equal(["press|--|Escape", "press|--|Enter|Order.Lines[0].Qty"], parser.Checked);
    }

    // The key is required; the address is optional; no other field is taken.
    [Theory]
    [InlineData("")]
    [InlineData(",\"addr\":\"A\"")]
    [InlineData(",\"value\":\"Escape\",\"glob\":\"*\"")]
    [InlineData(",\"value\":\"Escape\",\"path\":\"status\"")]
    [InlineData(",\"value\":\"Escape\",\"addr\":\"A\",\"glob\":\"*\"")]
    public void Compile_PressWithoutItsKeyOrWithAFieldItDoesNotTake_IsRefused(string fields) =>
        Assert.Equal("plan refused: step s1: press takes value (the key) and maybe addr", Refusal(Json(Step("s1", "press", fields))));

    // A press is no read: it may not wait.
    [Fact]
    public void Compile_PressWithWithin_IsRefused()
    {
        string refusal = Refusal(Json(Press("s1", "Escape", more: ",\"expect\":{\"within_s\":1}")));

        Assert.Equal("plan refused: step s1: within_s is for reads only (get hover net errors find cache tab frame)", refusal);
    }

    // A key the grammar refuses refuses the whole plan, naming the step and never the key.
    [Theory]
    [InlineData("ctrl+s")]
    [InlineData("escape")]
    [InlineData("Control+Control+s")]
    [InlineData("AudioVolumeUp")]
    [InlineData("Zq9planted")]
    [InlineData("Control+Zq9planted")]
    [InlineData("Escape Zq9planted")]
    [InlineData("Zq9planted\\\"; status=200")]
    public void Compile_PressWithABadKey_IsRefusedNamingTheStepAlone(string key)
    {
        string refusal = Refusal(Json(Mark("s1") + "," + Press("s2", key, "css:#a")));

        Assert.Equal("plan refused: step s2: bad key", refusal);
        Assert.DoesNotContain(Planted, refusal, StringComparison.Ordinal);
    }

    // The bad key is refused in every phase of the plan.
    [Theory]
    [InlineData("pre")]
    [InlineData("cleanup")]
    public void Compile_PressWithABadKeyInASidePhase_IsRefused(string phase)
    {
        string refusal = Refusal(Json(Mark("s1"), ",\"" + phase + "\":[" + Press("x1", "ctrl+s") + "]"));

        Assert.Equal("plan refused: step x1: bad key", refusal);
    }

    // The grammar reads the key after its placeholders are filled in: a placeholder may carry a good key, and a bad one
    // is refused as a bad key without its value.
    [Fact]
    public void Compile_PressKeyFromData_IsCheckedOnceFilledIn()
    {
        CompiledPlan good = Compiled(Json(Press("s1", "{k}"), ",\"data\":{\"k\":\"Escape\"}"));
        string bad = Refusal(Json(Press("s1", "{k}"), ",\"data\":{\"k\":\"Zq9planted\"}"));
        string nonce = Refusal(Json(Press("s1", "{nonce}")));

        Assert.Equal(["Escape"], good.Steps[0].Args);
        Assert.Equal("plan refused: step s1: bad key", bad);
        Assert.Equal("plan refused: step s1: bad key", nonce);
        Assert.DoesNotContain(Planted, bad, StringComparison.Ordinal);
    }

    // The key is not refused for the '+' of a chord or the character itself.
    [Theory]
    [InlineData("Control++")]
    [InlineData("+")]
    [InlineData("Alt+Control+ControlOrMeta+Meta+Shift+s")]
    public void Compile_PressWithAChordOrThePlusCharacter_Passes(string key) =>
        Assert.Equal([key], Compiled(Json(Press("s1", key))).Steps[0].Args);

    // A press in a plan run writes; "effect" is a key of a check's plan alone.
    [Fact]
    public void Compile_PressInAPlanRun_IsAWrite_AndEffectIsAnUnknownKey()
    {
        CompiledPlan plan = Compiled(Json(Press("s1", "Escape") + "," + Press("s2", "Tab", "css:#a")));

        Assert.All(plan.Steps, step => Assert.True(step.IsWrite, step.Id));
        Assert.All(plan.Steps, step => Assert.False(step.IsRead, step.Id));
        Assert.Equal(
            "plan refused: step s1: unknown key effect",
            Refusal(Json(Press("s1", "Tab", more: ",\"effect\":\"read\""))));
    }

    // In a check's plan the author may mark a press "effect": "read" (Tab, an arrow, F2): it is no write then. Unmarked,
    // it is one: the effect is never inferred from the key.
    [Theory]
    [InlineData("Tab", "", true)]
    [InlineData("ArrowDown", "", true)]
    [InlineData("Tab", ",\"effect\":\"read\"", false)]
    [InlineData("Control+s", ",\"effect\":\"read\"", false)]
    [InlineData("Escape", "", true)]
    public void Compile_PressInACheck_IsAWriteUnlessMarkedRead(string key, string effect, bool write)
    {
        string press = Press("s2", key, more: effect);

        PlanStep step = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(CheckKit.Open + "," + press))).Plan.Steps[1];

        Assert.Equal(write, step.IsWrite);
        Assert.Equal(effect.Length > 0 ? "read" : null, step.Effect);
    }

    // A press sent that failed may have landed: the cleanup runs, as for an act or a set.
    [Fact]
    public async Task Cleanup_APressSentThatFailed_RunsAsync()
    {
        ScriptHost host = new ScriptHost().On("press Control+s", "busy: the host runs another command", 4);
        string json = Json(Press("s1", "Control+s"), ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}]");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error timeout", "c1 pass"], Records(result));
        Assert.Equal(["press Control+s", "act Cancel"], host.Calls);
    }

    // A press marked "effect": "read" in a check is no write: with nothing passed the cleanup is skipped.
    [Theory]
    [InlineData(false, "c1 pass")]
    [InlineData(true, "c1 skipped no-pass")]
    public async Task Cleanup_InACheck_FollowsAPressThatWasSentAsync(bool markedRead, string cleanup)
    {
        ScriptHost host = new ScriptHost().On("press Tab", "busy: the host runs another command", 4);
        string press = Press("s1", "Tab", more: markedRead ? ",\"effect\":\"read\"" : string.Empty);
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(press, ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}]"))).Plan;

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error busy", cleanup], Records(result));
    }

    // The run sends the key first, then the address, as the command line takes them.
    [Fact]
    public async Task Run_PressSteps_ReachTheHostKeyFirstAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("press Escape", "pressed Escape on focused p\"textbox Name\"")
            .On("press Enter css:#grid", "pressed Enter on css:#grid");

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Press("s1", "Escape") + "," + Press("s2", "Enter", "css:#grid"))),
            host,
            host.Clock,
            asks: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(["press Escape", "press Enter css:#grid"], host.Calls);
        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
    }

    private static string Mark(string id) => Step(id, "mark");
}
