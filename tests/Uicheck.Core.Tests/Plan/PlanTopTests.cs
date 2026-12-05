using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Check;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The top of the current tab of the session of a plan: a run from its first step asks the host for it before pre and
// steps; a resumed run (--from) goes on in the frame the session is in and does not ask there. The evidence and the
// cleanup each ask first in every run, resumed or not, when they have steps. The request is no step: no record.
// A top that failed fails closed: in the main phases no step is sent, the first one is an error with the reply of the
// top as its answer and the reason a step with that reply would get, whatever it expects, and the others are stopped; in
// the evidence or the cleanup every step of the phase is stopped, with a warning each. A stop of the run while the
// request is out stops the run.
public sealed class PlanTopTests
{
    private const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    private const string Busy = "busy: the host runs another command";

    private static string Steps => Open + "," + Step("s2", "frame", ",\"value\":\"#x\"") + "," + Step("s3", "get", ",\"addr\":\"css:#who\"");

    private static string Sides
    {
        get
        {
            return ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"css:#who\"") + "]"
                + ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]";
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_FromItsFirstStep_AsksForTheTopOnceBeforeTheFirstRequestAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps)), host, host.Clock, asks: null, Ct);

        Assert.Equal([0], host.Tops);
        Assert.Equal(["s1 pass", "s2 pass", "s3 pass"], Records(result));
        Assert.Equal(["open SO301000", "frame #x", "get css:#who"], host.Calls);
    }

    // Before pre, before the evidence and before the cleanup: three requests, each right before the first request of its
    // phase.
    [Fact]
    public async Task Run_WithPreEvidenceAndCleanup_AsksBeforeTheMainPhasesTheEvidenceAndTheCleanupAsync()
    {
        string more = ",\"pre\":[" + Step("p1", "mark") + "]" + Sides;
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, more)), host, host.Clock, asks: null, Ct);

        Assert.Equal(["mark", "open SO301000", "frame #x", "get css:#who", "shot css:#who", "act Cancel"], host.Calls);
        Assert.Equal([0, 4, 5], host.Tops);
        Assert.Equal(["p1 pass", "s1 pass", "s2 pass", "s3 pass", "e1 pass", "c1 pass"], Records(result));
        Assert.Empty(result.Warnings);
    }

    // A resumed run reads in the tab and the frame the session is in: no request before its steps.
    [Fact]
    public async Task Run_From_NeverAsksBeforeItsStepsAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps), from: "s3"), host, host.Clock, asks: null, Ct);

        Assert.Empty(host.Tops);
        Assert.Equal(["s3 pass"], Records(result));
        Assert.Equal(["get css:#who"], host.Calls);
    }

    // A resumed run still asks before its evidence and before its cleanup.
    [Fact]
    public async Task Run_From_AsksBeforeTheEvidenceAndTheCleanupAsync()
    {
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, Sides), from: "s3"), host, host.Clock, asks: null, Ct);

        Assert.Equal(["get css:#who", "shot css:#who", "act Cancel"], host.Calls);
        Assert.Equal([1, 2], host.Tops);
        Assert.Equal(["s3 pass", "e1 pass", "c1 pass"], Records(result));
    }

    // ---- a top that failed, before the main phases ----

    // The reply of a host that could not set the session at the top: no main step is sent; the first one is an error with
    // that reply as its answer and the reason a step answered so would get; the others are stopped; the run fails.
    [Theory]
    [InlineData(Busy, 4)]
    [InlineData("browser closed: run the command again", 3)]
    [InlineData("login expired: run uicheck login lab", 3)]
    [InlineData("top takes no arguments", 2)]
    public async Task Run_ATopThatAnswersAnotherExit_SendsNoMainStep_TheFirstIsAnErrorAsync(string line, int code)
    {
        ScriptHost host = new() { TopReply = new HostReply(line, code) };
        ScriptHost sent = new ScriptHost().On("open SO301000", line, code);
        StepRecord answered = (await PlanRunner.RunAsync(Compiled(Json(Steps)), sent, sent.Clock, asks: null, Ct)).Records[0];

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps)), host, host.Clock, asks: null, Ct);

        Assert.DoesNotContain(host.Calls, call => call is "open SO301000" or "frame #x" or "get css:#who");
        StepRecord first = result.Records[0];
        Assert.Equal(("s1", StepStatus.Error, line), (first.Step.Id, first.Status, first.Answer));
        Assert.Equal(answered.Why, first.Why);
        Assert.Equal(["s2 skipped stopped", "s3 skipped stopped"], Records(result)[1..]);
        Assert.NotEqual(0, result.Exit);
    }

    // A busy host in a check names the step busy, as a step that answered busy.
    [Fact]
    public async Task Run_InACheck_ABusyTop_IsTheErrorBusyAsync()
    {
        ScriptHost host = new() { TopReply = new HostReply(Busy, 4) };
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(Steps))).Plan;

        PlanRunResult result = await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, Ct);

        Assert.Equal(["s1 error busy", "s2 skipped stopped", "s3 skipped stopped"], Records(result));
        Assert.Empty(host.Calls);
    }

    // A first step that expects the exit of a busy host does not pass on a busy top: nothing was read.
    [Fact]
    public async Task Run_AStepThatExpectsExitFour_DoesNotPassOnABusyTopAsync()
    {
        string steps = Step("s1", "get", ",\"addr\":\"css:#who\",\"expect\":{\"exit\":4}") + "," + Step("s2", "get", ",\"addr\":\"css:#who\"");
        ScriptHost host = new() { TopReply = new HostReply(Busy, 4) };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(steps)), host, host.Clock, asks: null, Ct);

        Assert.Equal(StepStatus.Error, result.Records[0].Status);
        Assert.Equal(Busy, result.Records[0].Answer);
        Assert.Equal("s2 skipped stopped", Records(result)[1]);
        Assert.Empty(host.Calls);
    }

    // A request that failed (no stop of the run): the first step is an error of a command that failed, exit 3, site;
    // nothing is sent.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_AHostThatFailsTheTop_SendsNoStep_AndTheFirstIsACommandThatFailedAsync(bool io)
    {
        ScriptHost host = new() { TopFailure = io ? new IOException("pipe broke") : new InvalidOperationException("no host") };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps)), host, host.Clock, asks: null, Ct);

        Assert.Equal([0], host.Tops);
        Assert.Empty(host.Calls);
        Assert.Equal(["s1 error site", "s2 skipped stopped", "s3 skipped stopped"], Records(result));
        Assert.Equal("command failed: top", result.Records[0].Answer);
        Assert.NotEqual(0, result.Exit);
    }

    // A cancellation of the request alone, while the run goes on, is a failure of the request like any other.
    [Fact]
    public async Task Run_ATopCancelledWhileTheRunGoesOn_FailsClosedAsync()
    {
        using CancellationTokenSource other = new();
        await other.CancelAsync();
        ScriptHost host = new() { TopFailure = new OperationCanceledException(other.Token) };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps)), host, host.Clock, asks: null, Ct);

        Assert.Empty(host.Calls);
        Assert.Equal(["s1 error site", "s2 skipped stopped", "s3 skipped stopped"], Records(result));
    }

    // The run is stopped while the request is out: no step is sent; the first main step is interrupted (an error, stopped,
    // never sent), the others, the evidence and the cleanup are stopped; the run ends with the interrupted warning and no
    // further request, its result whole.
    [Fact]
    public async Task Run_StoppedDuringTheTop_InterruptsTheFirstStep_AndSendsNothingAsync()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        ScriptHost host = new()
        {
            DuringTop = () => stop.Cancel(),
            TopFailure = new OperationCanceledException(stop.Token),
        };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, Sides)), host, host.Clock, asks: null, stop.Token);

        Assert.Equal([0], host.Tops);
        Assert.Empty(host.Calls);
        Assert.Equal(["s1 error stopped", "s2 skipped stopped", "s3 skipped stopped", "e1 skipped stopped", "c1 skipped stopped"], Records(result));
        StepRecord first = result.Records[0];
        Assert.True(first.Interrupted);
        Assert.Equal(0, first.Polls);
        Assert.Null(first.Answer);
        Assert.Contains("interrupted", result.Warnings, StringComparer.Ordinal);
    }

    // The run is stopped while the evidence's request is out: the first evidence step is an error, stopped, the second
    // is stopped, a warning each; nothing of the evidence or the cleanup is sent.
    [Fact]
    public async Task Run_StoppedDuringTheTopOfTheEvidence_StopsThePhaseAsync()
    {
        string sides = ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"css:#who\"") + "," + Step("e2", "shot", ",\"addr\":\"css:#box\"") + "]"
            + ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]";
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int tops = 0;
        ScriptHost host = new()
        {
            DuringTop = () =>
            {
                if (++tops is not 2)
                {
                    return;
                }

                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, sides)), host, host.Clock, asks: null, stop.Token);

        Assert.Equal(["open SO301000", "frame #x", "get css:#who"], host.Calls);
        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "e1 error stopped", "e2 skipped stopped"], Records(result).Take(5), StringComparer.Ordinal);
        Assert.Contains("evidence e1 error stopped", result.Warnings, StringComparer.Ordinal);
        Assert.Contains("evidence e2 skipped stopped", result.Warnings, StringComparer.Ordinal);
        Assert.Equal("c1 skipped stopped", Records(result)[^1]);
    }

    // A second route stopped while its request is out: its first step is interrupted, the others are stopped; none is
    // sent.
    [Fact]
    public async Task SecondRoute_StoppedDuringTheTop_InterruptsItsFirstStepAsync()
    {
        CompiledPlan plan = Compiled(Json(Steps));
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        ScriptHost host = new()
        {
            DuringTop = () => stop.Cancel(),
            TopFailure = new OperationCanceledException(stop.Token),
        };

        IReadOnlyList<StepRecord> records = await PlanRunner.For(plan, host, host.Clock).SecondRouteAsync(plan.Steps, stop.Token);

        Assert.Empty(host.Calls);
        Assert.Equal(
            ["s1 error stopped", "s2 skipped stopped", "s3 skipped stopped"],
            records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status) + " " + record.Why),
            StringComparer.Ordinal);
        Assert.True(records[0].Interrupted);
    }

    // A second route whose top answers another exit sends none of its steps: its first step is an error with that reply as
    // its answer and the reason a step answered so would get, the others are stopped.
    [Theory]
    [InlineData(Busy, 4)]
    [InlineData("browser closed: run the command again", 3)]
    [InlineData("top takes no arguments", 2)]
    public async Task SecondRoute_ATopThatAnswersAnotherExit_TheFirstStepIsAnErrorWithThatReplyAsync(string line, int code)
    {
        CompiledPlan plan = Compiled(Json(Steps));
        ScriptHost sent = new ScriptHost().On("open SO301000", line, code);
        StepRecord answered = (await PlanRunner.RunAsync(plan, sent, sent.Clock, asks: null, Ct)).Records[0];
        ScriptHost host = new() { TopReply = new HostReply(line, code) };

        IReadOnlyList<StepRecord> records = await PlanRunner.For(plan, host, host.Clock).SecondRouteAsync(plan.Steps, Ct);

        Assert.Equal([0], host.Tops);
        Assert.Empty(host.Calls);
        StepRecord first = records[0];
        Assert.Equal(("s1", StepStatus.Error, line), (first.Step.Id, first.Status, first.Answer));
        Assert.Equal(answered.Why, first.Why);
        Assert.False(first.Interrupted);
        Assert.Equal(["s2 skipped stopped", "s3 skipped stopped"], Lines(records)[1..]);
    }

    // In a check, a second route whose top is busy names its first step busy, as a step that answered busy.
    [Fact]
    public async Task SecondRoute_InACheck_ABusyTop_IsTheErrorBusyAsync()
    {
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(Steps))).Plan;
        ScriptHost host = new() { TopReply = new HostReply(Busy, 4) };

        IReadOnlyList<StepRecord> records = await PlanRunner.For(plan, host, host.Clock).SecondRouteAsync(plan.Steps, Ct);

        Assert.Equal(["s1 error busy", "s2 skipped stopped", "s3 skipped stopped"], Lines(records));
        Assert.Equal(Busy, records[0].Answer);
        Assert.Empty(host.Calls);
    }

    // A route of one step whose top is busy: that step is the error, nothing is stopped.
    [Fact]
    public async Task SecondRoute_OneStep_ABusyTop_IsThatStepsErrorAsync()
    {
        CompiledPlan plan = CheckKit.Compiled(CheckKit.Doc(plan: CheckKit.PlanOf(Steps))).Plan;
        ScriptHost host = new() { TopReply = new HostReply(Busy, 4) };

        IReadOnlyList<StepRecord> records = await PlanRunner.For(plan, host, host.Clock).SecondRouteAsync([plan.Steps[2]], Ct);

        Assert.Equal(["s3 error busy"], Lines(records));
        Assert.Empty(host.Calls);
    }

    // A route with no step has no record, whatever the top answers.
    [Theory]
    [InlineData("top", 0)]
    [InlineData(Busy, 4)]
    public async Task SecondRoute_NoStep_HasNoRecordAsync(string line, int code)
    {
        CompiledPlan plan = Compiled(Json(Steps));
        ScriptHost host = new() { TopReply = new HostReply(line, code) };

        IReadOnlyList<StepRecord> records = await PlanRunner.For(plan, host, host.Clock).SecondRouteAsync([], Ct);

        Assert.Empty(records);
        Assert.Empty(host.Calls);
    }

    // A write as the first step after a failed top was never sent: it is no write that ran, so the cleanup is not run for
    // it.
    [Fact]
    public async Task Run_AWriteAfterAFailedTop_IsNoWriteThatRan_TheCleanupIsNotRunAsync()
    {
        string steps = Step("s1", "act", ",\"addr\":\"Save\"") + "," + Step("s2", "get", ",\"addr\":\"css:#who\"");
        string cleanup = ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]";
        ScriptHost host = new() { TopReply = new HostReply(Busy, 4) };

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(steps, cleanup)), host, host.Clock, asks: null, Ct);

        Assert.Equal(StepStatus.Error, result.Records[0].Status);
        Assert.Equal(0, result.Records[0].Polls);
        Assert.Equal("c1 skipped no-pass", Records(result)[^1]);
        Assert.Empty(host.Calls);
    }

    // ---- a top that failed, before the evidence or the cleanup ----

    // The evidence's top is busy: its step is stopped with a warning and never sent; the cleanup asks on its own and runs.
    [Fact]
    public async Task Run_ABusyTopBeforeTheEvidence_StopsItsSteps_TheCleanupRunsAsync()
    {
        ScriptHost host = new();
        host.TopReplies.Enqueue(new HostReply("top", 0));
        host.TopReplies.Enqueue(new HostReply(Busy, 4));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, Sides)), host, host.Clock, asks: null, Ct);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "e1 skipped stopped", "c1 pass"], Records(result));
        Assert.Equal(["evidence e1 skipped stopped"], result.Warnings);
        Assert.DoesNotContain("shot css:#who", host.Calls, StringComparer.Ordinal);
        Assert.Contains("act Cancel", host.Calls, StringComparer.Ordinal);
        Assert.Equal(3, host.Tops.Count);
    }

    // The cleanup's top failed: its steps are stopped with a warning each and never sent.
    [Fact]
    public async Task Run_AFailedTopBeforeTheCleanup_StopsItsStepsAsync()
    {
        string cleanup = ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "," + Step("c2", "mark") + "]";
        ScriptHost host = new();
        host.TopReplies.Enqueue(new HostReply("top", 0));
        host.TopReplies.Enqueue(new HostReply("browser closed: run the command again", 3));

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, cleanup)), host, host.Clock, asks: null, Ct);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "c1 skipped stopped", "c2 skipped stopped"], Records(result));
        Assert.Equal(["cleanup c1 skipped stopped", "cleanup c2 skipped stopped"], result.Warnings);
        Assert.Equal(["open SO301000", "frame #x", "get css:#who"], host.Calls);
    }

    // ---- a host without a top of its own ----

    // A host that knows no top (the default of the interface, top exit 0) runs the plan as before.
    [Fact]
    public async Task Run_AHostWithoutTheTop_RunsThePlanAsync()
    {
        PlainHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Steps, Sides)), host, new AutoClock(), asks: null, Ct);

        Assert.Equal(["s1 pass", "s2 pass", "s3 pass", "e1 pass", "c1 pass"], Records(result));
        Assert.Equal(5, host.Requests);
    }

    // The records of a route as "id status why", in order.
    private static string[] Lines(IReadOnlyList<StepRecord> records) =>
        [.. records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status) + (record.Why is null ? string.Empty : " " + record.Why))];

    // A host of the interface alone: every request answers ok, exit 0.
    private sealed class PlainHost : IPlanHost
    {
        public int Requests { get; private set; }

        public Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HostReply("ok", 0));
        }
    }
}
