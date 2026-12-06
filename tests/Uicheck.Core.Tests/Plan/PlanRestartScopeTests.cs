using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// A browser restart in the run of a check whose main steps switch a tab or a frame: a restart numbers the tabs from t1
// again and puts each at its top, so the step that meets it is the error restart and the main phases stop, even before
// any mark and under continue; no "restarted at" warning. A check with no tab or frame step, and a plan run that is no
// check (tab step or not), keep the warning before any mark and go on.
public sealed class PlanRestartScopeTests
{
    private const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string Restarted = "browser restarted: reopened http://h/SO301000, marks lost; p\"Open\"";
    private const string Continue = ",\"limits\":{\"on_fail\":\"continue\"}";

    // The step that switches the scope: a new tab, a switch of tab, a frame.
    public static TheoryData<string> Switches { get; } =
    [
        Step("s2", "tab", ",\"value\":\"new\",\"addr\":\"SO301000\""),
        Step("s2", "tab", ",\"value\":\"t1\""),
        Step("s2", "frame", ",\"value\":\"#x\""),
    ];

    // A check with a tab or a frame step: a restart before any mark is the error restart at the step that meets it; the
    // main phases stop there, even under continue; no warning.
    [Theory]
    [MemberData(nameof(Switches))]
    public async Task Check_ATabOrFrameStep_ARestartBeforeAnyMark_IsTheErrorRestartAndStopsAsync(string scope)
    {
        string json = Json(Open + "," + scope + "," + Get("s3") + "," + Get("s4", "Order.Total"), Continue);
        ScriptHost host = new ScriptHost().On("get Order.Status", Restarted).On("get Order.Total", "p\"Open\"");

        PlanRunResult result = await RunAsync(InCheck(json), host);

        Assert.Equal(["s1 pass", "s2 pass", "s3 error restart", "s4 skipped stopped"], Records(result));
        Assert.Empty(result.Warnings);
        Assert.DoesNotContain("get Order.Total", host.Calls, StringComparer.Ordinal);
        Assert.Equal(4, result.Exit);
    }

    // A tab or a frame step in pre makes the check scoped as one in steps does.
    [Fact]
    public async Task Check_AFrameStepInPre_ARestartInSteps_IsTheErrorRestartAsync()
    {
        string json = Json(Get("s3"), ",\"pre\":[" + Open + "," + Step("p2", "frame", ",\"value\":\"#x\"") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Status", Restarted);

        PlanRunResult result = await RunAsync(InCheck(json), host);

        Assert.Equal(["s1 pass", "p2 pass", "s3 error restart"], Records(result));
        Assert.Empty(result.Warnings);
    }

    // A check with no tab or frame step: a restart before any mark is a warning, the answer is judged, the run goes on.
    [Fact]
    public async Task Check_NoTabOrFrameStep_ARestartBeforeAnyMark_IsAWarningAsync()
    {
        string json = Json(Open + "," + Get("s2") + "," + Get("s3", "Order.Total"));
        ScriptHost host = new ScriptHost().On("get Order.Status", Restarted).On("get Order.Total", "p\"Open\"");

        PlanRunResult result = await RunAsync(InCheck(json), host);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal(["restarted at s2"], result.Warnings);
        Assert.Equal(0, result.Exit);
    }

    // A plan run that is no check, with a tab or a frame step: a restart before any mark is a warning still.
    [Theory]
    [MemberData(nameof(Switches))]
    public async Task Plan_ATabOrFrameStep_ARestartBeforeAnyMark_IsAWarningAsync(string scope)
    {
        string json = Json(Open + "," + scope + "," + Get("s3") + "," + Get("s4", "Order.Total"));
        ScriptHost host = new ScriptHost().On("get Order.Status", Restarted).On("get Order.Total", "p\"Open\"");

        PlanRunResult result = await RunAsync(Compiled(json), host);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "s4 pass"], Records(result));
        Assert.Equal(["restarted at s3"], result.Warnings);
        Assert.Equal(0, result.Exit);
    }

    // The plan compiled as the plan of attempt 1 of a check.
    private static CompiledPlan InCheck(string json) => Compiled(json).ForAttempt("check-c1-1", RunId);

    private static async Task<PlanRunResult> RunAsync(CompiledPlan plan, ScriptHost host)
    {
        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken);
        return result;
    }

    private static string Get(string id, string addr = "Order.Status") =>
        Step(id, "get", ",\"addr\":\"" + addr + "\",\"expect\":{\"value\":\"Open\"}");
}
