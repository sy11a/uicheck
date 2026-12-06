using Uicheck.Core.Check;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The screen of a fact in the fact index: the last open that ran in the tab its step reads in, up to its '?'. A read in
// one tab is never filed under the screen another tab opened; a tab with no open of its own gives an empty screen. A
// check with no tab step keeps the plan's last open before the step, as does the screen of a step with no tabs given.
public sealed class FactIndexScreenTests
{
    private const string OpenA = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    // A read in t1 after a new tab opened another screen takes the screen t1 opened; a read in the new tab after its own
    // open takes that open's screen. The open of t1 may be in pre.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FactsOf_AReadBackInT1_TakesTheScreenOfT1_AReadInTheNewTab_TakesItsOwn(bool openInPre)
    {
        string steps = string.Join(
            ',',
            NewTab("s2", "SO302000"),
            OpenOf("s3", "SO302000?OrderNbr=1"),
            Read("s4"),
            Tab("s5", "t1"),
            Read("s6"));
        string plan = openInPre ? PlanOf(steps, ",\"pre\":[" + OpenA + "]") : PlanOf(OpenA + "," + steps);

        IReadOnlyList<FactIndex.Fact> facts = FactIndex.FactsOf(CheckRunKit.Compiled(Doc(plan: plan), "n1"));

        Assert.Equal(["s4", "s6"], facts.Select(fact => fact.Step), StringComparer.Ordinal);
        Assert.Equal(["SO302000", "SO301000"], facts.Select(fact => fact.Screen), StringComparer.Ordinal);
    }

    // A read in a new tab that no open of the plan ran in has an empty screen, not the screen of the tab it left.
    [Fact]
    public void FactsOf_AReadInATabWithNoOpen_HasAnEmptyScreen()
    {
        string plan = PlanOf(OpenA + "," + NewTab("s2", "SO302000") + "," + Read("s3"));

        FactIndex.Fact fact = Assert.Single(FactIndex.FactsOf(CheckRunKit.Compiled(Doc(plan: plan), "n1")));

        Assert.Equal(("s3", string.Empty), (fact.Step, fact.Screen));
    }

    // A check with no tab step: each read takes the last open before it, as the screen of the plan without tabs says.
    [Fact]
    public void FactsOf_NoTabStep_TakesTheLastOpenBeforeTheRead()
    {
        string plan = PlanOf(OpenA + "," + Read("s2") + "," + OpenOf("s3", "SO302000?OrderNbr=1") + "," + Read("s4"));
        CompiledCheck check = CheckRunKit.Compiled(Doc(plan: plan), "n1");

        IReadOnlyList<FactIndex.Fact> facts = FactIndex.FactsOf(check);

        Assert.Equal(["SO301000", "SO302000"], facts.Select(fact => fact.Screen), StringComparer.Ordinal);
        Assert.Equal(
            facts.Select(fact => fact.Screen),
            facts.Select(fact => PlanRunner.ScreenOf(check.Plan, check.Plan.Steps.Single(step => step.Id == fact.Step))),
            StringComparer.Ordinal);
    }

    // The screen of a step with no tabs given is the plan's last open before it whatever its tab (the key of an ask); with
    // the tabs of the check, only an open of the step's own tab counts.
    [Fact]
    public void ScreenOf_WithoutTabs_TakesTheLastOpen_WithTabs_OnlyAnOpenOfItsTab()
    {
        string plan = PlanOf(OpenA + "," + NewTab("s2", "SO302000") + "," + Read("s3") + "," + Tab("s4", "t1") + "," + Read("s5"));
        CompiledCheck check = CheckRunKit.Compiled(Doc(plan: plan), "n1");
        PlanStep inNew = check.Plan.Steps[2];
        PlanStep backInT1 = check.Plan.Steps[4];
        IReadOnlyList<string> tabs = CheckValidator.Tabs(check);

        Assert.Equal(("SO301000", "SO301000"), (PlanRunner.ScreenOf(check.Plan, inNew), PlanRunner.ScreenOf(check.Plan, backInT1)));
        Assert.Equal((string.Empty, "SO301000"), (PlanRunner.ScreenOf(check.Plan, inNew, tabs), PlanRunner.ScreenOf(check.Plan, backInT1, tabs)));
        Assert.Equal(5, tabs.Count);
        Assert.Equal(("t1", "t1"), (tabs[0], tabs[4]));
        Assert.NotEqual("t1", tabs[2], StringComparer.Ordinal);
    }

    // A plan whose targets are SO301000 and SO302000, with the steps given and more keys.
    private static string PlanOf(string steps, string more = "")
    {
        return "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\",\"SO302000\"]" + more
            + ",\"steps\":[" + steps + "]}";
    }

    private static string OpenOf(string id, string addr) => "{\"id\":\"" + id + "\",\"cmd\":\"open\",\"addr\":\"" + addr + "\"}";

    private static string Read(string id) => Get(id, "Order.Status", "Open");

    private static string Tab(string id, string value) => "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"" + value + "\"}";

    private static string NewTab(string id, string addr) =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"" + addr + "\"}";
}
