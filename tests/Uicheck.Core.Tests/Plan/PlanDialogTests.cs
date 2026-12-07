using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The run of a plan whose answers say a native dialog no arm answered (a note of a dialog at the end of the answer
// without " armed", or the count of the ones not shown): the step fails with the why dialog and the want no dialog,
// whatever else it expected; an error stays the error it is; and a step that waits within_s does not try again on a
// dialog. A dialog a shot of a check met is the next step's to meet (the tests of the controller).
public sealed class PlanDialogTests
{
    private const string Unarmed = "; dialog confirm t2 p\"Sure?\" dismissed";

    // A read whose answer says a native dialog no arm answered: a fail with the why dialog (the class of the why
    // prediction) and the want no dialog, though the answer itself said what the step wanted; the run exits 1.
    [Theory]
    [InlineData(Unarmed)]
    [InlineData("; dialogs +1 more")]
    public async Task Run_AReadWhoseAnswerSaysAnUnarmedDialog_FailsWithWhyDialogAsync(string note)
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"Open\"" + note);

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Step("s1", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}"))),
            host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail dialog"], Records(result));
        Assert.Equal("no dialog", result.Records[0].Want);
        Assert.Equal(ReasonClass.Prediction, Reason.ClassOf(result.Records[0].Why));
        Assert.Equal(1, result.Exit);
    }

    // An answer that said an armed dialog only is what the step wanted.
    [Fact]
    public async Task Run_AnArmedDialogInTheAnswer_IsNoFailAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"Open\"; dialog confirm t2 p\"Sure?\" accepted armed");

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Step("s1", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}"))),
            host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
        Assert.Equal(0, result.Exit);
    }

    // An error whose answer says a dialog stays the error it is: the exit of 3 and 4 decides how the run goes on.
    [Fact]
    public async Task Run_AnErrorWithAnUnarmedDialog_StaysTheErrorAsync()
    {
        ScriptHost host = new ScriptHost().On("act A", "busy" + Unarmed, 4);

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Step("s1", "act", ",\"addr\":\"A\""))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error timeout"], Records(result));
        Assert.Equal(4, result.Exit);
    }

    // A step that waits within_s does not try again on a dialog: the read was answered, the dialog came once.
    [Fact]
    public async Task Run_AStepWithWithin_DoesNotTryAgainOnADialogAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("get Order.Status", "p\"On Hold\"" + Unarmed)
            .On("get Order.Status", "p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Step("s1", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\",\"within_s\":1}"))),
            host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail dialog"], Records(result));
        _ = Assert.Single(host.Calls);
    }

    // ---- the arm of a dialog step covers the run of the step that follows it, and no more ----

    private const string Disarm = "dialog disarm";

    private static string Act(string id) => Step(id, "act", ",\"addr\":\"A\"");

    private static string Arming(string id, string word = "accept") => Step(id, "dialog", ",\"value\":\"" + word + "\"");

    private static async Task<PlanRunResult> RunAsync(ScriptHost host, string json)
    {
        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);
        return result;
    }

    // The arm is still on the session while the step after the dialog step runs, and is dropped when that run ends:
    // the runner sends `dialog disarm` once, right after the step.
    [Fact]
    public async Task Run_TheArmOfADialogStep_SurvivesTheRunOfTheNextStepAndIsDroppedAtItsEndAsync()
    {
        List<string> before = [];
        ScriptHost host = new();
        host.During = request =>
        {
            if (request is not "act A")
            {
                return;
            }

            before.AddRange(host.Calls);
        };

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2")));

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
        Assert.Equal(["dialog accept", "act A"], before);
        Assert.Equal(["dialog accept", "act A", Disarm], host.Calls);
    }

    // The step that fails still ends the arm: whatever its verdict, the run of the step is what the arm covers.
    [Fact]
    public async Task Run_ACoveredStepThatFails_StillDropsTheArmAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"Closed\"");

        PlanRunResult result = await RunAsync(
            host,
            Json(Arming("s1", "dismiss") + "," + Step("s2", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}")));

        Assert.Equal("s2", result.Records[1].Step.Id);
        Assert.NotEqual(StepStatus.Pass, result.Records[1].Status);
        Assert.Equal(["dialog dismiss", "get Order.Status", Disarm], host.Calls);
    }

    // A covered step leaves no arm behind: the step after it runs with none, and there is one drop only.
    [Fact]
    public async Task Run_AStepAfterTheCoveredOne_MeetsNoArmAndNoSecondDropAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2") + "," + Step("s3", "get", ",\"addr\":\"B\"")));

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal(["dialog accept", "act A", Disarm, "get B"], host.Calls);
    }

    // A plan with no dialog step sends no drop at all.
    [Fact]
    public async Task Run_APlanWithoutADialogStep_SendsNoDropAsync()
    {
        ScriptHost host = new();

        _ = await RunAsync(host, Json(Act("s1") + "," + Act("s2")));

        Assert.DoesNotContain(Disarm, host.Calls, StringComparer.Ordinal);
    }

    // The backstop at the end of the main phases: a dialog step that is the last of them has no step to cover; the arm
    // is dropped there, before the evidence runs.
    [Fact]
    public async Task Run_AnArmNoStepCovered_IsDroppedAtTheEndOfTheMainPhasesAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await RunAsync(
            host, Json(Act("s1") + "," + Arming("s2"), ",\"evidence\":[" + Step("e1", "mark") + "]"));

        Assert.Equal(["s1 pass", "s2 pass", "e1 pass"], Records(result));
        Assert.Equal(["act A", "dialog accept", Disarm, "mark"], host.Calls);
    }

    // The backstop at the end of the run: a dialog step that is the last of the cleanup has no step to cover either.
    [Fact]
    public async Task Run_AnArmNoStepCovered_IsDroppedAtTheEndOfTheRunAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await RunAsync(
            host, Json(Act("s1"), ",\"cleanup\":[" + Arming("c1") + "]"));

        Assert.Equal(["s1 pass", "c1 pass"], Records(result));
        Assert.Equal(["act A", "dialog accept", Disarm], host.Calls);
    }

    // A dialog step that failed armed nothing: no drop is sent for it, and the step after it covers nothing.
    [Fact]
    public async Task Run_ADialogStepThatFailed_LeavesNoPendingArmAsync()
    {
        ScriptHost host = new ScriptHost().On("dialog accept", "dialog takes accept [<text>], dismiss or nothing", 2);

        _ = await RunAsync(host, Json(Arming("s1") + "," + Act("s2")));

        Assert.DoesNotContain(Disarm, host.Calls, StringComparer.Ordinal);
    }

    // A dialog step that never ran (the step before it stopped the main phases) armed nothing: no drop either.
    [Fact]
    public async Task Run_ADialogStepThatNeverRan_LeavesNoPendingArmAsync()
    {
        ScriptHost host = new ScriptHost().On("act A", "busy", 4);

        PlanRunResult result = await RunAsync(host, Json(Act("s1") + "," + Arming("s2")));

        Assert.Equal("s1", result.Records[0].Step.Id);
        Assert.NotEqual(StepStatus.Pass, result.Records[1].Status);
        Assert.DoesNotContain("dialog accept", host.Calls, StringComparer.Ordinal);
        Assert.DoesNotContain(Disarm, host.Calls, StringComparer.Ordinal);
    }

    // An unarmed dialog whose notes ride the answer of the drop is the next step's to meet: it fails with the why
    // dialog, and is never swallowed by the drop.
    [Fact]
    public async Task Run_AnUnarmedDialogOnTheAnswerOfTheDrop_FailsTheNextStepAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "dialog not armed" + Unarmed);

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2") + "," + Act("s3")));

        Assert.Equal(["s1 pass", "s2 pass", "s3 fail dialog"], Records(result));
        Assert.Equal("no dialog", result.Records[2].Want);
        Assert.Equal(["dialog accept", "act A", Disarm, "act A"], host.Calls);
    }

    // The same dialog on an answer of the drop that came with a dialog armed only is no fail.
    [Fact]
    public async Task Run_AnArmedDialogOnTheAnswerOfTheDrop_IsNoFailAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "dialog not armed; dialog confirm t2 p\"Sure?\" accepted armed");

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2") + "," + Act("s3")));

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
    }

    // ---- the drop on every way a step ends ----

    // A host that runs the action inside the request it names, before the reply.
    private static ScriptHost Doing(string request, Action action)
    {
        return new()
        {
            During = sent =>
            {
                if (!string.Equals(sent, request, StringComparison.Ordinal))
                {
                    return;
                }

                action();
            },
        };
    }

    // A covered step whose run is stopped from outside: the drop is sent still, with a token of its own.
    [Fact]
    public async Task Run_ACoveredStepStoppedFromOutside_StillDropsTheArmAsync()
    {
        using CancellationTokenSource stop = new();
        ScriptHost host = Doing("act A", () => stop.Cancel());

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Arming("s1") + "," + Act("s2"))), host, host.Clock, asks: null, stop.Token);

        Assert.True(result.Records[1].Interrupted);
        Assert.Equal(["dialog accept", "act A", Disarm], host.Calls);
    }

    // A dialog step stopped after its send may have set the arm: it is dropped.
    [Fact]
    public async Task Run_ADialogStepStoppedAfterItsSend_DropsTheArmItMayHaveSetAsync()
    {
        using CancellationTokenSource stop = new();
        ScriptHost host = Doing("dialog accept", () => stop.Cancel());

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Arming("s1") + "," + Act("s2"))), host, host.Clock, asks: null, stop.Token);

        Assert.True(result.Records[0].Interrupted);
        Assert.Equal(["dialog accept", Disarm], host.Calls);
    }

    // A send that throws in a way nobody foresaw: the exception goes on, and the arm is dropped still.
    [Fact]
    public async Task Run_AnExceptionOutOfAStepsSend_StillDropsTheArmAsync()
    {
        ScriptHost host = Doing("act A", () => throw new InvalidOperationException("send failed"));

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await RunAsync(host, Json(Arming("s1") + "," + Act("s2"))));

        Assert.Equal(["dialog accept", "act A", Disarm], host.Calls);
    }

    // A drop when there is no host: the reply is the one of no host (exit 0), and it changes nothing. The drop is one
    // send of dialog disarm, which the senders of the executable never answer with a start.
    [Fact]
    public async Task Run_ADropWithNoHost_IsHarmlessAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "no host");

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2") + "," + Act("s3")));

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Empty(result.Warnings);
        Assert.Equal(["dialog accept", "act A", Disarm, "act A"], host.Calls);
        Assert.Equal(0, result.Exit);
    }

    // A covered step that ends exit 3 (the site is lost): the run sends no drop to a host that holds no arm.
    [Fact]
    public async Task Run_ACoveredStepEndingExit3_SendsNoDropAsync()
    {
        ScriptHost host = new ScriptHost().On("act A", "site gone", 3);

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2")));

        Assert.Equal(3, result.Exit);
        Assert.Equal(["dialog accept", "act A"], host.Calls);
    }

    // A restart the answer of the drop says is the next step's to meet, as a restart on any answer.
    [Fact]
    public async Task Run_ARestartOnTheAnswerOfTheDrop_IsMetByTheNextStepAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "browser restarted: reopened http://h/SO301000, marks lost; dialog not armed");

        PlanRunResult result = await RunAsync(host, Json(Arming("s1") + "," + Act("s2") + "," + Act("s3")));

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal(["restarted at s3"], result.Warnings);
    }

    // An unarmed dialog on the answer of the backstop drop at the end of the main phases is a warning of the run.
    [Fact]
    public async Task Run_AnUnarmedDialogOnTheBackstopDropOfTheMainPhases_IsAWarningAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "dialog not armed" + Unarmed);

        PlanRunResult result = await RunAsync(host, Json(Act("s1") + "," + Arming("s2")));

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
        Assert.Contains("dialog unarmed at end of main", result.Warnings, StringComparer.Ordinal);
    }

    // The same at the end of the run, after the cleanup.
    [Fact]
    public async Task Run_AnUnarmedDialogOnTheBackstopDropOfTheRun_IsAWarningAsync()
    {
        ScriptHost host = new ScriptHost().On(Disarm, "dialog not armed" + Unarmed);

        PlanRunResult result = await RunAsync(host, Json(Act("s1"), ",\"cleanup\":[" + Arming("c1") + "]"));

        Assert.Equal(["s1 pass", "c1 pass"], Records(result));
        Assert.Contains("dialog unarmed at end of run", result.Warnings, StringComparer.Ordinal);
    }
}
