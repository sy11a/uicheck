using Uicheck.Core.Check;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The rules of a check beyond its schema: each breach refuses the whole check with one "check refused: " line; the
// before-read rule refuses nothing, it caps the best verdict at no-before, and "before": "none" lifts the cap.
public sealed class CheckValidatorTests
{
    private const string P1 = "\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"code\",\"src\":\"\"}]";

    // A find that any number of matches meets, and a get that any number of rows meets.
    private const string FindMinZero = "{\"id\":\"v1\",\"cmd\":\"find\",\"value\":\"Open\",\"expect\":{\"min\":0}}";
    private const string GetMinRowsZero = "{\"id\":\"v3\",\"cmd\":\"get\",\"addr\":\"Order.Lines\",\"expect\":{\"min_rows\":0}}";

    [Fact]
    public void Validate_StepPremiseNamingNoPremise_IsRefused()
    {
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", "Open", ",\"premise\":\"p9\""));

        Assert.Equal("check refused: step s2: premise p9 names no premise of the check", Refusal(Doc(P1, plan)));
    }

    [Fact]
    public void Validate_StepPremiseNamingAPremise_Passes()
    {
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", "Open", ",\"premise\":\"p1\""));

        Assert.Equal("p1", Compiled(Doc(P1, plan)).Plan.Steps[1].Premise);
    }

    [Fact]
    public void Validate_VerifyForNamingNoStep_IsRefused()
    {
        string json = Doc("\"verify\":[" + Route("s9", "net", RouteRead()) + "]");

        Assert.Equal("check refused: verify 1: for s9 names no main step with an expectation", Refusal(json));
    }

    // s1 is the open: a step with no expectation has nothing a second route could agree with.
    [Fact]
    public void Validate_VerifyForNamingAStepWithoutAnExpectation_IsRefused()
    {
        string json = Doc("\"verify\":[" + Route("s1", "field", RouteRead()) + "]");

        Assert.Equal("check refused: verify 1: for s1 names no main step with an expectation", Refusal(json));
    }

    // Verify steps are reads only: an act, a set, a press, a new tab and a closed tab write.
    [Theory]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"act\",\"addr\":\"save\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"press\",\"value\":\"Escape\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"x\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t1\"}")]
    public void Validate_VerifyStepThatWrites_IsRefused(string step)
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", step) + "]");

        Assert.Equal("check refused: verify 1: step v1 is not a read (get hover net errors find cache tab frame)", Refusal(json));
    }

    // A write anywhere in a route refuses it, also behind a read.
    [Fact]
    public void Validate_VerifyRouteWithAWriteAfterARead_IsRefused()
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", RouteRead() + "," + Act("v2")) + "]");

        Assert.Equal("check refused: verify 1: step v2 is not a read (get hover net errors find cache tab frame)", Refusal(json));
    }

    // A route whose steps hold no expectation (any exit 0 agrees), only an exit, or compare only errors or cache says
    // nothing of the fact: refused with its line, so it can never stand for a verified-pass.
    [Theory]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"X\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"exit\":0}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"net\",\"glob\":\"*SO301000*\",\"path\":\"Document.Status.value\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"errors\",\"expect\":{\"console\":0}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"errors\",\"expect\":{\"console\":0,\"page\":0}},{\"id\":\"v2\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}},{\"id\":\"v3\",\"cmd\":\"get\",\"addr\":\"Order.Status\"}")]
    public void Validate_ARouteThatComparesNoAnswerOfTheFact_IsRefused(string steps)
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", steps) + "]");

        Assert.Equal("check refused: verify 1: no step compares an answer of the fact (errors and cache do not count)", Refusal(json));
    }

    // An expectation every answer meets (a find of at least 0 matches, a get of at least 0 rows) compares nothing:
    // alone on its route it is refused with the same line, exit 2 (a refusal of the check file).
    [Theory]
    [InlineData(FindMinZero)]
    [InlineData(GetMinRowsZero)]
    [InlineData(FindMinZero + "," + GetMinRowsZero)]
    public void Validate_ARouteOfOnlyAnAlwaysMetExpectation_IsRefused(string steps)
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", steps) + "]");

        Assert.Equal("check refused: verify 1: no step compares an answer of the fact (errors and cache do not count)", Refusal(json));
    }

    // The same step beside a step that compares is accepted, and so is a find of at least 1 match or a get of at least 1 row
    // alone: the rule refuses only what no answer can fail.
    [Theory]
    [InlineData(FindMinZero + ",{\"id\":\"v2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}")]
    [InlineData(GetMinRowsZero + ",{\"id\":\"v2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"find\",\"value\":\"Open\",\"expect\":{\"min\":1}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Lines\",\"expect\":{\"min_rows\":1}}")]
    public void Validate_ARouteWithAStepSomeAnswerCanFail_IsAccepted(string steps)
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", steps) + "]");

        _ = Assert.Single(Compiled(json).Routes);
    }

    // The rule names the route that breaks it, and a route with one compared read among errors and cache passes.
    [Fact]
    public void Validate_TheSecondRouteComparesNothing_IsRefusedAsVerifyTwo_OneComparedReadSuffices()
    {
        string compared = "{\"id\":\"v1\",\"cmd\":\"errors\",\"expect\":{\"console\":0}}," + RouteRead("v2");
        string json = Doc("\"verify\":[" + Route("s2", "field", compared) + "," + Route("s2", "net", "{\"id\":\"v3\",\"cmd\":\"get\",\"addr\":\"X\"}") + "]");

        Assert.Equal("check refused: verify 2: no step compares an answer of the fact (errors and cache do not count)", Refusal(json));
        _ = Assert.Single(Compiled(Doc("\"verify\":[" + Route("s2", "field", compared) + "]")).Routes);
    }

    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"effect\":\"read\"}", "check refused: step s2: effect is for an act or a press only")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"x\",\"effect\":\"read\"}", "check refused: step s2: effect is for an act or a press only")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"save\",\"effect\":\"write\"}", "check refused: step s2: effect takes read")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"save\",\"effect\":\"none\"}", "check refused: step s2: effect takes read")]
    public void Validate_EffectOnANonActOrOtherThanRead_IsRefused(string step, string expected) =>
        Assert.Equal(expected, Refusal(Doc(plan: PlanOf(Open + "," + step))));

    // A press takes "effect": "read" as an act does, and nothing else.
    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Tab\",\"effect\":\"read\"}")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"ArrowDown\",\"addr\":\"Order.Lines\",\"effect\":\"read\"}")]
    public void Validate_EffectReadOnAPress_IsAccepted(string step) =>
        Assert.Equal("read", Compiled(Doc(plan: PlanOf(Open + "," + step))).Plan.Steps[1].Effect);

    [Theory]
    [InlineData("write")]
    [InlineData("none")]
    [InlineData("Read")]
    public void Validate_EffectOtherThanReadOnAPress_IsRefused(string effect)
    {
        string press = "{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Tab\",\"effect\":\"" + effect + "\"}";

        Assert.Equal("check refused: step s2: effect takes read", Refusal(Doc(plan: PlanOf(Open + "," + press))));
    }

    [Fact]
    public void Validate_DuplicatePremiseIds_AreRefused()
    {
        string json = Doc("\"premises\":[" + Premise("p1") + "," + Premise("p2") + "," + Premise("p1", text: "other") + "]");

        Assert.Equal("check refused: premise p1 is there twice", Refusal(json));
    }

    [Fact]
    public void Validate_DuplicateVerifyStepIds_AreRefused()
    {
        string json = Doc("\"verify\":[" + Route("s2", "net", RouteRead()) + "," + Route("s2", "field", RouteRead()) + "]");

        Assert.Equal("check refused: verify step v1 is there twice", Refusal(json));
    }

    [Fact]
    public void Validate_DuplicateVerifyStepIdsInOneRoute_AreRefused()
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", RouteRead() + "," + RouteRead()) + "]");

        Assert.Equal("check refused: verify step v1 is there twice", Refusal(json));
    }

    [Fact]
    public void Validate_VerifyStepIdEqualToAPlanStepId_IsRefused()
    {
        string json = Doc("\"verify\":[" + Route("s2", "field", RouteRead("s2")) + "]");

        Assert.Equal("check refused: verify step s2 is there twice", Refusal(json));
    }

    // The before-read rule: a step with an expectation after a write, with no read of its address before the first
    // write whose expectation differs, caps the best verdict at no-before.
    [Fact]
    public void Cap_WriteThenAssertedReadWithNoEarlierRead_IsNoBefore()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s3"), (check.Cap, check.CapStep));
    }

    [Fact]
    public void Cap_EarlierReadOfTheSameAddressWithADifferentExpectation_IsNone()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.Status", "On Hold") + "," + Act("s3") + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
        Assert.Null(check.CapStep);
    }

    [Fact]
    public void Cap_EarlierReadWithTheSameExpectation_IsNoBefore()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.Status", "Open") + "," + Act("s3") + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s4"), (check.Cap, check.CapStep));
    }

    [Fact]
    public void Cap_EarlierReadOfAnotherAddress_IsNoBefore()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.CurrencyID", "EUR") + "," + Act("s3") + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s4"), (check.Cap, check.CapStep));
    }

    // The differing read must come before the first write: one after it is no before-read.
    [Fact]
    public void Cap_DifferingReadPlacedAfterTheFirstWrite_IsNoBefore()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "On Hold") + "," + Act("s4") + "," + Get("s5", "Order.Status", "Open"))));

        Assert.Equal("no-before", check.Cap);
    }

    // A judged step after a second write is covered by a differing read before the first write.
    [Fact]
    public void Cap_DifferingReadBeforeTheFirstWriteCoversAReadAfterASecondWrite()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.Status", "On Hold") + "," + Act("s3") + "," + Act("s4", "release") + "," + Get("s5", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
    }

    [Fact]
    public void Cap_BeforeNone_LiftsIt()
    {
        CompiledCheck check = Compiled(Doc(
            "\"before\":\"none\"", PlanOf(Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
        Assert.Null(check.CapStep);
    }

    // An act marked "effect": "read" changes nothing on the server: no write, no before-read needed.
    [Fact]
    public void Cap_ActMarkedEffectReadBetween_IsNoWriteAndNeedsNoBeforeRead()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Act("s2", "tab:Details", ",\"effect\":\"read\"") + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
    }

    // The effect is never inferred: the same act unmarked is a write.
    [Fact]
    public void Cap_UnmarkedActBetween_IsAWrite()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Act("s2", "tab:Details") + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s3"), (check.Cap, check.CapStep));
    }

    // A press is a write for the before-read rule: a read after it with no read before it caps the check, with or
    // without an address.
    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Control+s\"}")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Escape\",\"addr\":\"Order.Description\"}")]
    public void Cap_PressThenAssertedReadWithNoEarlierRead_IsNoBefore(string press)
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(Open + "," + press + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s3"), (check.Cap, check.CapStep));
    }

    // A press marked "effect": "read" (Tab, an arrow, F2) is no write: no before-read needed.
    [Fact]
    public void Cap_PressMarkedEffectReadBetween_IsNoWriteAndNeedsNoBeforeRead()
    {
        const string press = "{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Tab\",\"effect\":\"read\"}";

        CompiledCheck check = Compiled(Doc(plan: PlanOf(Open + "," + press + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
        Assert.Null(check.CapStep);
    }

    // A differing read before the press covers the read after it, as before an act.
    [Fact]
    public void Cap_DifferingReadBeforeAPress_IsNone()
    {
        const string press = "{\"id\":\"s3\",\"cmd\":\"press\",\"value\":\"Control+s\"}";

        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.Status", "On Hold") + "," + press + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
    }

    // A plan with reads alone writes nothing: no cap.
    [Fact]
    public void Cap_PlanWithNoWrite_IsNone() => Assert.Null(Compiled(Doc()).Cap);

    // Pinned: the wait of an expectation is not part of the fact it states, so two reads that differ only in within_s
    // state the same fact and the earlier one is no before-read.
    [Fact]
    public void Cap_EarlierReadDifferingOnlyInItsWait_IsNoBefore()
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open
            + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\",\"within_s\":2}}"
            + "," + Act("s3") + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s4"), (check.Cap, check.CapStep));
    }

    // A new tab and a close are writes for the before-read rule: a judged read after one, with no differing read of its
    // address before it, caps the check at no-before. A switch of the tab is no write: nothing is capped.
    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}", "no-before")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t1\"}", "no-before")]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"t2\"}", null)]
    public void Cap_ANewTabOrACloseBeforeAnyRead_IsNoBefore_ASwitchIsNot(string tab, string? cap)
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(Open + "," + tab + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Equal(cap, check.Cap);
        Assert.Equal(cap is null ? null : "s3", check.CapStep);
    }

    // A switch of the frame is no write: a judged read after it is not capped.
    [Fact]
    public void Cap_AFrameSwitchBeforeTheRead_IsNoWrite()
    {
        const string frame = "{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"}";

        CompiledCheck check = Compiled(Doc(plan: PlanOf(Open + "," + frame + "," + Get("s3", "Order.Status", "Open"))));

        Assert.Null(check.Cap);
        Assert.Null(check.CapStep);
    }

    // A differing read before the new tab was taken in t1; the read after it runs in the new tab: it is no before-read of
    // it, and the read is capped.
    [Fact]
    public void Cap_ADifferingReadBeforeTheNewTab_IsNoBeforeForAReadInTheNewTab()
    {
        const string tab = "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}";

        CompiledCheck check = Compiled(Doc(plan: PlanOf(
            Open + "," + Get("s2", "Order.Status", "On Hold") + "," + tab + "," + Get("s4", "Order.Status", "Open"))));

        Assert.Equal(("no-before", "s4"), (check.Cap, check.CapStep));
    }

    // A verify route may switch the tab before its read; a route of a switch alone compares nothing of the fact.
    [Fact]
    public void Validate_ARouteThatSwitchesTheTabThenReads_IsAccepted_ASwitchAloneIsRefused()
    {
        const string tab = "{\"id\":\"v1\",\"cmd\":\"tab\",\"value\":\"t2\"}";

        CompiledCheck check = Compiled(Doc("\"verify\":[" + Route("s2", "field", tab + "," + RouteRead("v2")) + "]"));
        string alone = Refusal(Doc("\"verify\":[" + Route("s2", "field", tab) + "]"));

        Assert.Equal(["t2"], Assert.Single(check.Routes).Steps[0].Args);
        Assert.Equal("check refused: verify 1: no step compares an answer of the fact (errors and cache do not count)", alone);
    }

    // A verify route may switch the frame before its read; a route of a switch alone compares nothing of the fact.
    [Fact]
    public void Validate_ARouteThatSwitchesTheFrameThenReads_IsAccepted_ASwitchAloneIsRefused()
    {
        const string frame = "{\"id\":\"v1\",\"cmd\":\"frame\",\"value\":\"#x\"}";

        CompiledCheck check = Compiled(Doc("\"verify\":[" + Route("s2", "field", frame + "," + RouteRead("v2")) + "]"));
        string alone = Refusal(Doc("\"verify\":[" + Route("s2", "field", frame) + "]"));

        Assert.Equal(["#x"], Assert.Single(check.Routes).Steps[0].Args);
        Assert.Equal("check refused: verify 1: no step compares an answer of the fact (errors and cache do not count)", alone);
    }
}
