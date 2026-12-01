using System.Globalization;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The run of a compiled plan through a scripted host: the order of the phases, stop and continue, the 3-error breaker,
// the stop at exit 3, the run time and cleanup's own, within_s, a browser restart, a refused step, the severity of the
// run's exit and the warnings of evidence and cleanup.
public sealed class PlanRunnerTests
{
    private const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    [Fact]
    public async Task Run_AllPhases_RunInTheOrderPreStepsEvidenceCleanupAsync()
    {
        string json = Json(
            Open + "," + Step("s2", "get", ",\"addr\":\"Order.Status\""),
            ",\"pre\":[" + Step("p1", "mark") + "],\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"Order.Status\"")
                + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["mark", "open SO301000", "get Order.Status", "shot Order.Status", "act Cancel"], host.Calls);
        Assert.Equal(["p1 pass", "s1 pass", "s2 pass", "e1 pass", "c1 pass"], Records(result));
        Assert.Equal(0, result.Exit);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Run_StopAndAFail_SkipsTheRestOfStepsButRunsEvidenceAndCleanupAsync()
    {
        string json = Json(
            Open + "," + Get("s2", "Open") + "," + Get("s3", "Open"),
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 fail value", "s3 skipped stopped", "e1 pass", "c1 pass"], Records(result));
        Assert.Equal(["open SO301000", "get Order.Status", "shot A", "act Cancel"], host.Calls);
        Assert.Equal(1, result.Exit);
    }

    [Fact]
    public async Task Run_ContinueAndAFail_RunsTheNextStepsAsync()
    {
        string json = Json(Get("s1", "Open") + "," + Get("s2", "Open", "Order.Total"), ",\"limits\":{\"on_fail\":\"continue\"}");
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"").On("get Order.Total", "p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail value", "s2 pass"], Records(result));
        Assert.Equal(1, result.Exit);
    }

    [Fact]
    public async Task Run_PreFailsUnderContinue_StopsAsync()
    {
        string json = Json(Open, ",\"limits\":{\"on_fail\":\"continue\"},\"pre\":[" + Get("p1", "Open") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["p1 fail value", "s1 skipped stopped"], Records(result));
        Assert.Equal(["get Order.Status"], host.Calls);
    }

    // Under continue the run stops after the third error; fails do not count.
    [Fact]
    public async Task Run_ThreeErrorsUnderContinue_TripTheBreakerAsync()
    {
        string steps = Acts(6);
        ScriptHost host = new ScriptHost()
            .On("act A1", "busy", 4).On("act A2", "0 matches: \"A2\"", 1).On("act A3", "busy", 4).On("act A4", "busy", 4);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(steps, ",\"limits\":{\"on_fail\":\"continue\"}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["s1 error timeout", "s2 fail miss", "s3 error timeout", "s4 error timeout", "s5 skipped stopped", "s6 skipped stopped"],
            Records(result));
        Assert.Equal(4, host.Calls.Count);
        Assert.Equal(4, result.Exit);
    }

    [Fact]
    public async Task Run_TwoErrorsUnderContinue_GoOnAsync()
    {
        string steps = Acts(3);
        ScriptHost host = new ScriptHost().On("act A1", "busy", 4).On("act A2", "busy", 4);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(steps, ",\"limits\":{\"on_fail\":\"continue\"}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error timeout", "s2 error timeout", "s3 pass"], Records(result));
    }

    // Exit 3 stops at once, even under continue: the rest, evidence and cleanup are skipped and never sent.
    [Fact]
    public async Task Run_ExitThree_StopsEverythingAndSkipsEvidenceAndCleanupAsync()
    {
        string json = Json(
            Open + "," + Get("s2", "Open"),
            ",\"limits\":{\"on_fail\":\"continue\"},\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":["
                + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("open SO301000", "login expired: run uicheck login lab", 3);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error site", "s2 skipped stopped", "e1 skipped stopped", "c1 skipped stopped"], Records(result));
        Assert.Equal(["open SO301000"], host.Calls);
        Assert.Equal(3, result.Exit);
    }

    [Fact]
    public async Task Run_ExitThreeExpected_IsAPassAndGoesOnAsync()
    {
        string json = Json(Step("s1", "act", ",\"addr\":\"A\",\"expect\":{\"exit\":3}") + "," + Step("s2", "mark"));
        ScriptHost host = new ScriptHost().On("act A", "site unavailable", 3);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
        Assert.Equal(0, result.Exit);
    }

    // run_s up: the rest of the main phases and the evidence are skipped why=run-time, the run exits 4; cleanup still runs.
    [Fact]
    public async Task Run_RunTimeUp_SkipsTheRestWithRunTimeExitFourAndCleanupRunsAsync()
    {
        string json = Json(
            Open + "," + Step("s2", "mark") + "," + Step("s3", "mark"),
            ",\"limits\":{\"run_s\":1},\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":["
                + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new();
        host.Cost["open SO301000"] = TimeSpan.FromSeconds(2);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 skipped run-time", "s3 skipped run-time", "e1 skipped run-time", "c1 pass"], Records(result));
        Assert.Equal(["open SO301000", "act Cancel"], host.Calls);
        Assert.Equal(4, result.Exit);
    }

    [Fact]
    public async Task Run_RunTimeNotYetUp_RunsTheNextStepAsync()
    {
        ScriptHost host = new();
        host.Cost["open SO301000"] = TimeSpan.FromMilliseconds(999);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Open + "," + Step("s2", "mark"), ",\"limits\":{\"run_s\":1}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
    }

    // Cleanup has its own 60 s from its start: a cleanup step after them is skipped why=run-time, with no warning.
    [Fact]
    public async Task Run_CleanupOverItsSixtySeconds_SkipsTheRestOfCleanupAsync()
    {
        string json = Json(
            Open,
            ",\"limits\":{\"run_s\":1},\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"C1\"") + "," + Step("c2", "act", ",\"addr\":\"C2\"") + ","
                + Step("c3", "act", ",\"addr\":\"C3\"") + "]");
        ScriptHost host = new();
        host.Cost["open SO301000"] = TimeSpan.FromSeconds(5);
        host.Cost["act C1"] = TimeSpan.FromSeconds(59);
        host.Cost["act C2"] = TimeSpan.FromSeconds(2);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "c1 pass", "c2 pass", "c3 skipped run-time"], Records(result));
        Assert.Empty(result.Warnings);
        Assert.Equal(0, result.Exit);
    }

    [Fact]
    public async Task Run_ReadWithWithin_RetriesEveryQuarterSecondUntilItMatchesAsync()
    {
        ScriptHost host = new ScriptHost()
            .On("get Order.Status", "p\"On Hold\"").On("get Order.Status", "p\"On Hold\"").On("get Order.Status", "p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open", within: "1"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass"], Records(result));
        Assert.Equal(3, host.Calls.Count);
        Assert.Equal(500, result.Records[0].Ms);
    }

    [Fact]
    public async Task Run_ReadWithWithinThatNeverMatches_TriesUntilItsTimeIsUpAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open", within: "0.5"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail value"], Records(result));
        Assert.Equal(3, host.Calls.Count);
    }

    [Fact]
    public async Task Run_ReadWithoutWithin_TriesOnceAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"").On("get Order.Status", "p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail value"], Records(result));
        _ = Assert.Single(host.Calls);
    }

    [Fact]
    public async Task Run_ReadWithWithinOnExitThree_DoesNotRetryAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "site unavailable", 3);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open", within: "5"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error site"], Records(result));
        _ = Assert.Single(host.Calls);
    }

    // The run time bounds a within_s: no try starts after the deadline of the run.
    [Fact]
    public async Task Run_ReadWithWithinPastTheRunTime_StopsRetryingAtTheDeadlineAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");
        host.Cost["get Order.Status"] = TimeSpan.FromMilliseconds(250);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open", within: "30"), ",\"limits\":{\"run_s\":2}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail value"], Records(result));
        Assert.InRange(host.Calls.Count, 3, 4);
    }

    // A restart after a mark of this run: the marks are lost, the step is an error and the run stops, even under continue.
    [Fact]
    public async Task Run_RestartAfterAMark_IsAnErrorThatStopsTheRunAsync()
    {
        string json = Json(Step("s1", "mark") + "," + Get("s2", "Open") + "," + Step("s3", "mark"), ",\"limits\":{\"on_fail\":\"continue\"}");
        ScriptHost host = new ScriptHost().On("get Order.Status", "browser restarted: reopened http://h/SO301000, marks lost; p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 error restart", "s3 skipped stopped"], Records(result));
        Assert.Equal(4, result.Exit);
    }

    // Before any mark a restart is a warning; the answer behind the head of the restart is judged.
    [Fact]
    public async Task Run_RestartBeforeAnyMark_IsAWarningAndTheAnswerIsJudgedAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "page restarted: reopened http://h/SO301000, marks lost; p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open") + "," + Step("s2", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
        Assert.Equal(["restarted at s1"], result.Warnings);
        Assert.Equal(0, result.Exit);
    }

    // A mark that failed takes no mark: a later restart is a warning still.
    [Fact]
    public async Task Run_RestartAfterAFailedMark_IsAWarningAsync()
    {
        string json = Json(Step("s1", "mark", ",\"expect\":{\"exit\":1}") + "," + Get("s2", "Open"), ",\"limits\":{\"on_fail\":\"continue\"}");
        ScriptHost host = new ScriptHost().On("get Order.Status", "browser restarted: reopened x, marks lost; p\"Open\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail exit", "s2 pass"], Records(result));
        Assert.Equal(["restarted at s2"], result.Warnings);
    }

    [Fact]
    public async Task Run_HostRefusesTheWords_IsAFailUsageExitOneAsync()
    {
        ScriptHost host = new ScriptHost().On("act css:x", "bad selector: css:x", 2);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Step("s1", "act", ",\"addr\":\"css:x\""))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail usage"], Records(result));
        Assert.Equal(1, result.Exit);
    }

    // The exit of the run is the most severe of pre and steps: 3 > 4 > 1 > 0.
    [Theory]
    [InlineData(1, 4, 0, 4)]
    [InlineData(4, 1, 0, 4)]
    [InlineData(1, 1, 0, 1)]
    [InlineData(4, 4, 3, 3)]
    [InlineData(1, 3, 4, 3)]
    [InlineData(0, 0, 0, 0)]
    public async Task Run_SeveralNonPasses_ExitWithTheMostSevereAsync(int first, int second, int third, int exit)
    {
        string steps = Acts(3);
        ScriptHost host = new ScriptHost().On("act A1", "x", first).On("act A2", "x", second).On("act A3", "x", third);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(steps, ",\"limits\":{\"on_fail\":\"continue\"}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(exit, result.Exit);
    }

    // Evidence and cleanup failures are warnings: the exit stays that of pre and steps.
    [Fact]
    public async Task Run_EvidenceAndCleanupFail_AreWarningsOnlyAsync()
    {
        string json = Json(
            Open,
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + ","
                + Step("c2", "act", ",\"addr\":\"Gone\"") + "]");
        ScriptHost host = new ScriptHost().On("shot A", "not found: A", 1).On("act Cancel", "busy", 4).On("act Gone", "0 matches: \"Gone\"", 1);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "e1 fail miss", "c1 error timeout", "c2 fail miss"], Records(result));
        Assert.Equal(["evidence e1 fail miss", "cleanup c1 error timeout", "cleanup c2 fail miss"], result.Warnings);
        Assert.Equal(0, result.Exit);
    }

    [Fact]
    public async Task Run_From_SkipsPreAndTheEarlierStepsAsync()
    {
        string json = Json(Open + "," + Step("s2", "mark") + "," + Step("s3", "act", ",\"addr\":\"Save\""), ",\"pre\":[" + Step("p1", "mark") + "]");
        ScriptHost host = new();

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json, from: "s2"), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s2 pass", "s3 pass"], Records(result));
        Assert.Equal(["mark", "act Save"], host.Calls);
    }

    [Fact]
    public async Task Run_OpenNamingABuild_KeepsTheBuildAsync()
    {
        ScriptHost host = new ScriptHost().On("open SO301000", "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"51c8bbfc\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Open)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal("p\"51c8bbfc\"", result.Build);
    }

    // The core writes the build of an open before the first "; " of its answer, the notes after it: a build key past
    // that point is a note's text and names no build. The quote of a real build may itself hold "; ", and the head of a
    // restart is no part of the answer of the open.
    [Theory]
    [InlineData("opened x build=p\"24.1\"", "p\"24.1\"")]
    [InlineData("opened x build=p\"24.1\"; a note", "p\"24.1\"")]
    [InlineData("opened x status=404 kind=dash build=p\"24.1\"; a note", "p\"24.1\"")]
    [InlineData("opened x build=p\"24.1; rc\"; a note", "p\"24.1; rc\"")]
    [InlineData("browser restarted: reopened http://h/SO301000, marks lost; opened x build=p\"24.1\"", "p\"24.1\"")]
    [InlineData("page restarted: reopened http://h/SO301000, marks lost; opened x build=p\"24.1\"; a note", "p\"24.1\"")]
    [InlineData("opened x; build=p\"24.1\"", null)]
    [InlineData("opened x kind=dash; a note build=p\"24.1\"", null)]
    [InlineData("browser restarted: reopened http://h/SO301000, marks lost; opened x; build=p\"24.1\"", null)]
    [InlineData("opened x", null)]
    public void Build_OnlyAKeyBeforeTheNotes_IsTheBuild(string line, string? build) =>
        Assert.Equal(build, AnswerReading.Build(line));

    [Theory]
    [InlineData("opened http://h/SO301000; build=p\"9.9\"", null)]
    [InlineData("opened http://h/SO301000 kind=dash; note build=p\"9.9\"", null)]
    [InlineData("opened http://h/SO301000 build=p\"24.1\"; note build=p\"9.9\"", "p\"24.1\"")]
    [InlineData("browser restarted: reopened http://h/SO301000, marks lost; opened http://h/SO301000 build=p\"24.1\"", "p\"24.1\"")]
    public async Task Run_OpenWithABuildKeyInItsNote_KeepsOnlyTheBuildOfTheCoreAsync(string line, string? build)
    {
        ScriptHost host = new ScriptHost().On("open SO301000", line);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Open)), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(build, result.Build);
    }

    [Fact]
    public async Task Run_CancelledInAStep_IsAnErrorStoppedAndSkipsTheRestAsync()
    {
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        ScriptHost host = new() { During = request => cancel.CancelIf(request is "open SO301000") };
        string json = Json(Open + "," + Step("s2", "mark"), ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, cancel.Token);

        Assert.Equal(["s1 error stopped", "s2 skipped stopped", "c1 skipped stopped"], Records(result));
        Assert.Equal(["interrupted"], result.Warnings);
        Assert.Equal(4, result.Exit);
    }

    // A page value whose number overflows decimal is a fail of its step; the run goes on to evidence and ends with an
    // exit, never with an exception. No step passed and nothing was written: the cleanup is skipped, why no-pass.
    [Fact]
    public async Task Run_NumberThatOverflows_FailsTheStepAndTheRunEndsAsync()
    {
        string json = Json(
            Step("s1", "get", ",\"addr\":\"Order.Total\",\"expect\":{\"num\":79228162514264337593543950335,\"tol\":1}") + "," + Step("s2", "mark"),
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Total", "p\"-79,228,162,514,264,337,593,543,950,335\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail num", "s2 skipped stopped", "e1 pass", "c1 skipped no-pass"], Records(result));
        Assert.Equal(1, result.Exit);
    }

    // A num step on a shown percent compares the number shown: -45% passes num -45 at no tolerance.
    [Fact]
    public async Task Run_NumOnAShownPercent_PassesAsync()
    {
        string json = Json(Step("s1", "get", ",\"addr\":\"Order.Total\",\"expect\":{\"num\":-45}") + "," + Step("s2", "mark"));
        ScriptHost host = new ScriptHost().On("get Order.Total", "p\"-45%\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 pass", "s2 pass"], Records(result));
        Assert.Equal(0, result.Exit);
    }

    // Any exception out of the judgement of an answer becomes an error record of its step; the run still ends. The read
    // was no write and nothing passed: the cleanup is skipped, why no-pass.
    [Fact]
    public async Task Run_JudgementThatThrows_IsAnErrorRecordAndTheRunEndsAsync()
    {
        string json = Json(Get("s1", "Open") + "," + Step("s2", "mark"), ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("get Order.Status", null!);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error judge", "s2 skipped stopped", "c1 skipped no-pass"], Records(result));
        Assert.Equal(4, result.Exit);
    }

    // A judge error weighs as 4 even when the step expected exit 3 and the host answered 3: it never marks the site
    // gone, so cleanup still runs.
    [Fact]
    public async Task Run_JudgementThatThrowsOnExitThree_IsSeverityFourAndCleanupRunsAsync()
    {
        string json = Json(
            Step("s1", "act", ",\"addr\":\"A\",\"expect\":{\"exit\":3}") + "," + Step("s2", "mark"),
            ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("act A", null!, 3);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 error judge", "s2 skipped stopped", "c1 pass"], Records(result));
        Assert.Equal(4, result.Records[0].Severity);
        Assert.Equal(4, result.Exit);
        Assert.Equal(["act A", "act Cancel"], host.Calls);
    }

    // A lone surrogate in a page value is a plain fail of a value check, not a judge error.
    [Fact]
    public async Task Run_LoneSurrogateInAValue_IsAFailValueAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"\\ud800\"");

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Get("s1", "Open"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.Equal(["s1 fail value"], Records(result));
        Assert.Equal(1, result.Exit);
    }

    // A set on an address that looks like a secret keeps only its address in its record, never the echoed value.
    [Fact]
    public async Task Run_SetOfASecretLikeAddress_RedactsTheAnswerAsync()
    {
        string json = Json(Step("s1", "set", ",\"addr\":\"Login.Password\",\"value\":\"hunter2\",\"keep\":true") + ","
            + Step("s2", "set", ",\"addr\":\"Login.ApiToken\",\"value\":\"hunter3\""));
        ScriptHost host = new ScriptHost()
            .On("set Login.Password hunter2", "set Login.Password=p\"hunter2\"")
            .On("set Login.ApiToken hunter3", "not shown: hunter3", 1);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json, from: null), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        Assert.All(result.Records, record => Assert.DoesNotContain("hunter", record.Answer ?? string.Empty, StringComparison.Ordinal));
    }

    // N act steps s1..sN on the addresses A1..AN.
    private static string Acts(int count)
    {
        return string.Join(
            ',',
            Enumerable.Range(1, count).Select(index =>
            {
                string n = index.ToString(CultureInfo.InvariantCulture);
                return Step("s" + n, "act", ",\"addr\":\"A" + n + "\"");
            }));
    }

    private static string Get(string id, string value, string addr = "Order.Status", string? within = null)
    {
        string expect = "\"value\":\"" + value + "\"" + (within is null ? string.Empty : ",\"within_s\":" + within);
        return Step(id, "get", ",\"addr\":\"" + addr + "\",\"expect\":{" + expect + "}");
    }
}
