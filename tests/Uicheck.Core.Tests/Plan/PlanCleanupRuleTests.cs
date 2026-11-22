using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The cleanup rule (docs/cases/0003-feedback-loop, section 2.1 and D4, as corrected): cleanup is skipped, why no-pass,
// only when no step of pre and steps passed AND no write step (a set, or an act not marked "effect": "read") was sent. A
// write that was sent and failed may have landed: the cleanup runs. A step that passed: the cleanup runs.
public sealed class PlanCleanupRuleTests
{
    private const string CleanupCancel = ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}]";

    [Fact]
    public async Task Cleanup_NothingPassedAndNoWriteSent_IsSkippedNoPassAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        PlanRunResult result = await RunAsync(Json(CheckKit.Get("s1", "Order.Status", "Open"), CleanupCancel), host);

        Assert.Equal(["s1 fail value", "c1 skipped no-pass"], Records(result));
        Assert.DoesNotContain("act Cancel", host.Calls, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Cleanup_AStepPassed_RunsAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        PlanRunResult result = await RunAsync(Json(CheckKit.Open + "," + CheckKit.Get("s2", "Order.Status", "Open"), CleanupCancel), host);

        Assert.Equal(["s1 pass", "s2 fail value", "c1 pass"], Records(result));
        Assert.Contains("act Cancel", host.Calls, StringComparer.Ordinal);
    }

    // A save that was sent and answered an error, nothing passed: it may have landed, so the cleanup runs.
    [Fact]
    public async Task Cleanup_AnActSentThatFailed_RunsAsync()
    {
        ScriptHost host = new ScriptHost().On("act Save", "busy: the host runs another command", 4);

        PlanRunResult result = await RunAsync(Json(Step("s1", "act", ",\"addr\":\"Save\""), CleanupCancel), host);

        Assert.Equal(["s1 error timeout", "c1 pass"], Records(result));
        Assert.Contains("act Cancel", host.Calls, StringComparer.Ordinal);
    }

    // A set is a write: sent and failed, the cleanup runs.
    [Fact]
    public async Task Cleanup_ASetSentThatFailed_RunsAsync()
    {
        ScriptHost host = new ScriptHost().On("set Order.Description x", "busy: the host runs another command", 4);

        PlanRunResult result = await RunAsync(Json(Step("s1", "set", ",\"addr\":\"Order.Description\",\"value\":\"x\""), CleanupCancel), host);

        Assert.Equal(["s1 error timeout", "c1 pass"], Records(result));
    }

    // The same rule inside a check: a write sent and failed runs the cleanup; an act marked "effect": "read" is no write,
    // so with nothing passed the cleanup is skipped.
    [Theory]
    [InlineData(false, "c1 pass")]
    [InlineData(true, "c1 skipped no-pass")]
    public async Task Cleanup_InACheck_FollowsTheWritesThatWereSentAsync(bool markedRead, string cleanup)
    {
        ScriptHost host = new ScriptHost().On("act Shipping", "busy: the host runs another command", 4);
        string act = CheckKit.Act("s1", "Shipping", markedRead ? ",\"effect\":\"read\"" : string.Empty);
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(act, CleanupCancel))).Plan;

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error busy", cleanup], Records(result));
    }

    // The run of a plan run's plan through the host; every record of a step that ran has its answer.
    private static async Task<PlanRunResult> RunAsync(string json, ScriptHost host)
    {
        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);
        Assert.All(result.Records, record => Assert.Equal(record.Status is StepStatus.Skipped, record.Answer is null));
        return result;
    }
}
