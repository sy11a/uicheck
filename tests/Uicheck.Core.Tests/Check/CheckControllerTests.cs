using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Check;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The controller of check run through scripted hosts, one per session, a clock that moves only by its waits and a delay
// that never sleeps: the attempts and their backoff with a fixed jitter, the end of every attempt's session, the write
// guard, the triage of a prediction miss, the exit codes and line 1, and the lock of a check id.
public sealed partial class CheckControllerTests : IDisposable
{
    private const string OpenOk = "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"b1\"";
    private const string Stalled = "site timeout: http://h/SO301000";
    private const string LoginLost = "login expired: run uicheck login lab";
    private const string Open500 = "opened http://h/SO301000 status=500";
    private const string Status = "get Order.Status";
    private const string Shown = "p\"Open\"";
    private const string Other = "p\"On Hold\"";

    // A set and a save, the writes of a plan.
    private const string SetDesc = "{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"x\"}";
    private const string Cancel = "{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}";

    private readonly TempDirectory _state = new();

    public CheckControllerTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // ---- attempts and backoff ----

    // A stall in attempt 1: attempt 2 runs in its own session after backoff_s * 2^0 plus the jitter, and passes.
    [Theory]
    [InlineData(0d, 5000)]
    [InlineData(0.5d, 5500)]
    [InlineData(1d, 6000)]
    public async Task Attempts_StallInTheFirst_TheSecondPassesAfterTheBackoffAsync(double jitter, long waitMs)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("open SO301000", Stalled, 4);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", null, null, "single-route", "2", "human"), Line(ran.First));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        Assert.Equal([TimeSpan.FromMilliseconds(waitMs)], hosts.Delays.Backoffs);
        JsonElement[] attempts = Attempts(ran);
        Assert.Equal("site-timeout", attempts[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
        Assert.Equal(waitMs, attempts[1].GetProperty("waitMs").GetInt64());
        Assert.Equal(0, attempts[0].GetProperty("waitMs").GetInt64());
    }

    // The backoff doubles per attempt: backoff_s * 2^(n-1), plus 0-20 % of it.
    [Theory]
    [InlineData(0d, 3, 3000, 6000)]
    [InlineData(1d, 3, 3600, 7200)]
    [InlineData(0.25d, 1, 1050, 2100)]
    public async Task Attempts_StallTwice_TheBackoffDoublesWithItsJitterAsync(double jitter, int backoff, long first, long second)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("open SO301000", Stalled, 4);
        _ = hosts["check-c1-2"].On("open SO301000", Stalled, 4);

        using Ran ran = await RunAsync(Doc(Limits(3, backoff)), hosts, jitter);

        Assert.Equal(("unverified", null, null, "single-route", "3", "human"), Line(ran.First));
        Assert.Equal([TimeSpan.FromMilliseconds(first), TimeSpan.FromMilliseconds(second)], hosts.Delays.Backoffs);
    }

    // Stalled in every attempt: unverified site-down, next=wait, exit 4; no backoff after the last attempt.
    [Fact]
    public async Task Attempts_StallInAll_IsSiteDownNextWaitExitFourAsync()
    {
        CheckHosts hosts = Green().On("open SO301000", Stalled, 4);

        using Ran ran = await RunAsync(Doc(Limits(3, 2)), hosts, jitter: 0);

        Assert.Equal(4, ran.Exit);
        (string verdict, _, _, string? reason, string attempts, string next) = Line(ran.First);
        Assert.Equal(("unverified", "site-down", "3", "wait"), (verdict, reason, attempts, next));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2", "check-c1-3"], hosts.Asked);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], hosts.Delays.Backoffs);
        Assert.Equal(("unverified", "site-down", "wait"), Words(ran));
    }

    // An open answered 500 is env-transient inside a check: attempt 2 runs and passes.
    [Fact]
    public async Task Attempts_OpenAnswered500Once_RunsAgainAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("open SO301000", Open500);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal(("unverified", null, null, "single-route", "2", "human"), Line(ran.First));
        Assert.Equal("site-error", Attempts(ran)[0].GetProperty("reason").GetString());
    }

    // An open whose expect names the status 500: the 500 is what the step wants; no rerun, the step passes.
    [Fact]
    public async Task Attempts_OpenExpecting500_PassesWithoutARerunAsync()
    {
        CheckHosts hosts = Green().On("open SO301000", Open500);
        string steps = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\",\"expect\":{\"status\":500}}," + Get("s2", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", null, null, "single-route", "1", "human"), Line(ran.First));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // A lost login is env-terminal: blocked login, next=human, exit 3, exactly one attempt.
    [Fact]
    public async Task Attempts_LoginLost_IsBlockedLoginExitThreeInOneAttemptAsync()
    {
        CheckHosts hosts = Green().On("open SO301000", LoginLost, 3);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal(3, ran.Exit);
        Assert.Equal(("blocked", "s1", "login", "login", "1", "human"), Line(ran.First));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // A grounding miss files its ask and is blocked on it: next=answer:<q>, exit 1, no rerun.
    [Fact]
    public async Task Attempts_GroundingMiss_IsBlockedOnItsAskWithoutARerunAsync()
    {
        CheckHosts hosts = Green().On(Status, "not found: Order.Status", 1);
        FiledAsks asks = new(new AskOutcome(AskOutcomeKind.Asked, 7));

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0, asks);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("blocked", "s2", "miss", "miss", "1", "answer:q7"), Line(ran.First));
        Assert.Equal(1, asks.Filed);
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // A press whose element does not hold the focus gives the verdict a press whose element is not shown gives: blocked
    // on its ask with the word hidden, exit 1, no rerun.
    [Fact]
    public async Task Attempts_PressThatTakesNoFocus_IsBlockedAsNotShownAsync()
    {
        const string Press = "press Enter Order.Status";
        string plan = PlanOf(Open + ",{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Enter\",\"addr\":\"Order.Status\",\"effect\":\"read\"},"
            + Get("s3", "Order.Status", "Open"));
        CheckHosts noFocus = Green().On(Press, "no focus: Order.Status", 1);
        CheckHosts notShown = Green().On(Press, "not shown: Order.Status", 1);
        FiledAsks focusAsks = new(new AskOutcome(AskOutcomeKind.Asked, 7));
        FiledAsks shownAsks = new(new AskOutcome(AskOutcomeKind.Asked, 7));
        using TempDirectory other = new();
        _ = Directory.CreateDirectory(other.Path);

        using Ran focus = await RunAsync(Doc(Limits(3, 5), plan), noFocus, jitter: 0, focusAsks);
        using Ran shown = await RunAsync(Doc(Limits(3, 5), plan), notShown, jitter: 0, shownAsks, other.Path);

        Assert.Equal(("blocked", "s2", "hidden", "hidden", "1", "answer:q7"), Line(focus.First));
        Assert.Equal(Line(shown.First), Line(focus.First));
        Assert.Equal((shown.Exit, Words(shown)), (focus.Exit, Words(focus)));
        Assert.Equal(1, focus.Exit);
        Assert.Equal(1, focusAsks.Filed);
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], noFocus.Asked);
    }

    // A step that wants its element absent, answered from a frame that went, is blocked on frame-gone (a grounding miss,
    // exit 1) without a rerun: never a pass, never an absent element.
    [Theory]
    [InlineData("{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"exit\":1}}", Status, "frame gone: Order.Status")]
    [InlineData("{\"id\":\"s3\",\"cmd\":\"find\",\"value\":\"Save\",\"expect\":{\"count\":0}}", "find Save", "frame gone: find")]
    public async Task Attempts_ANegativeStepAnsweredFrameGone_IsBlockedFrameGoneAsync(string step, string request, string line)
    {
        CheckHosts hosts = Green().On(request, line, 1);
        string steps = Open + ",{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"}," + step;

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        (string verdict, string? failed, _, string? reason, string attempts, _) = Line(ran.First);
        Assert.Equal(("blocked", "s3", "frame-gone", "1"), (verdict, failed, reason, attempts));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // The ask declined: next=revise.
    [Fact]
    public async Task Attempts_GroundingMissWhoseAskWasDeclined_IsNextReviseAsync()
    {
        CheckHosts hosts = Green().On(Status, "not found: Order.Status", 1);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0, new FiledAsks(new AskOutcome(AskOutcomeKind.Declined, 7)));

        Assert.Equal(("blocked", "revise"), (Line(ran.First).Verdict, Line(ran.First).Next));
    }

    // Objection 13: every attempt's session is ended before its first step and after its last; no attempt reuses the
    // session of another, so a session left over from a killed run of the same name is ended before it could be used.
    [Fact]
    public async Task Attempts_EverySessionIsEndedBeforeAndAfterItsAttemptAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("open SO301000", Stalled, 4);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        foreach (string session in (string[])["check-c1-1", "check-c1-2"])
        {
            // The sweep before attempt 1 sent check-c1-2 one end of its own already.
            List<string> calls = session is "check-c1-2" ? hosts[session].Calls[1..] : hosts[session].Calls;
            Assert.True(calls.Count > 2, session);
            Assert.Equal("end", calls[0]);
            Assert.Equal("end", calls[^1]);
            Assert.Equal(2, calls.Count(call => call is "end"));
        }

        Assert.Equal("end", hosts["check-c1-2"].Calls[0]);
        Assert.All(
            CheckHosts.Sweep().Where(session => session is not "check-c1-2"),
            session => Assert.Equal(["end"], hosts[session].Calls));

        Assert.All(Attempts(ran), attempt => Assert.True(attempt.GetProperty("ended").GetBoolean()));
    }

    // A leftover session that stays busy: the attempt sends none of its steps into it.
    [Fact]
    public async Task Attempts_ALeftoverSessionThatCannotBeEnded_IsNeverUsedAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("end", "busy: the host runs another command", 4);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0);

        Assert.All(hosts["check-c1-1"].Calls, call => Assert.Equal("end", call));
        Assert.Contains("open SO301000", hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.False(Attempts(ran)[0].GetProperty("started").GetBoolean());
    }

    // ---- write guard ----

    // A save sent, then a stall: the rerun is refused; unverified write-ran, next=human, exit 1, naming the save.
    [Fact]
    public async Task Guard_TransientAfterASave_RefusesTheRerunAndNamesTheWriteAsync()
    {
        CheckHosts hosts = Green().On("get Order.Total", Stalled, 4);
        string steps = Open + "," + Act("s2") + "," + Get("s3", "Order.Total", "1");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "s2", "act", "write-ran", "1", "human"), Line(ran.First));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Equal(1, hosts["check-c1-1"].Calls.Count(call => call is "act save"));
        JsonElement write = ran.Verdict.RootElement.GetProperty("write");
        Assert.Equal(("s2", "act", 1), (write.GetProperty("step").GetString(), write.GetProperty("cmd").GetString(), write.GetProperty("attempt").GetInt32()));
    }

    // The write guard looks at the writes that were sent: a save that answered an error still counts.
    [Fact]
    public async Task Guard_ASaveThatAnsweredBusy_StillRefusesTheRerunAsync()
    {
        CheckHosts hosts = Green().On("act save", "busy: the host runs another command", 4);
        string steps = Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", "write-ran", "human"), Words(ran));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // A set is a write too.
    [Fact]
    public async Task Guard_TransientAfterASet_RefusesTheRerunAsync()
    {
        CheckHosts hosts = Green().On("get Order.Total", Stalled, 4);
        string steps = Open + "," + SetDesc + "," + Get("s3", "Order.Total", "1");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", "s2", "set", "write-ran", "1", "human"), Line(ran.First));
    }

    // An act its author marked "effect": "read" (a tab switch) is no write: the rerun runs; unmarked, it is refused.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Guard_AnActMarkedRead_AllowsTheRerun_UnmarkedRefusesItAsync(bool markedRead)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("get Order.Total", Stalled, 4);
        string tab = Act("s2", "Shipping", markedRead ? ",\"effect\":\"read\"" : string.Empty);
        string steps = Open + "," + tab + "," + Get("s3", "Order.Total", "1");
        _ = hosts.On("get Order.Total", "p\"1\"");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        if (markedRead)
        {
            Assert.Equal(("unverified", null, null, "single-route", "2", "human"), Line(ran.First));
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        }
        else
        {
            Assert.Equal(("unverified", "s2", "act", "write-ran", "1", "human"), Line(ran.First));
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        }
    }

    // A press is a write for the guard (a key may save, delete or cancel); marked "effect": "read" it is none and the
    // rerun runs.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Guard_APressUnmarkedRefusesTheRerun_MarkedReadAllowsItAsync(bool markedRead)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("get Order.Total", Stalled, 4);
        string press = "{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Control+s\"" + (markedRead ? ",\"effect\":\"read\"" : string.Empty) + "}";
        string steps = Open + "," + press + "," + Get("s3", "Order.Total", "1");
        _ = hosts.On("get Order.Total", "p\"1\"");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, hosts["check-c1-1"].Calls.Count(call => call is "press Control+s"));
        if (markedRead)
        {
            Assert.Equal(("unverified", null, null, "single-route", "2", "human"), Line(ran.First));
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        }
        else
        {
            Assert.Equal(("unverified", "s2", "press", "write-ran", "1", "human"), Line(ran.First));
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
            JsonElement write = ran.Verdict.RootElement.GetProperty("write");
            Assert.Equal(("s2", "press"), (write.GetProperty("step").GetString(), write.GetProperty("cmd").GetString()));
        }
    }

    // "rerun": "safe": allowed when every cleanup step of that attempt passed; refused when one failed, and refused
    // for a check with no cleanup at all.
    [Theory]
    [InlineData("passed", true)]
    [InlineData("failed", false)]
    [InlineData("none", false)]
    public async Task Guard_RerunSafe_NeedsEveryCleanupStepPassedAsync(string cleanup, bool rerun)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("get Order.Total", Stalled, 4);
        _ = hosts.On("get Order.Total", "p\"1\"");
        if (cleanup is "failed")
        {
            _ = hosts.On("act Cancel", "not found: Cancel", 1);
        }

        string steps = Open + "," + Act("s2") + "," + Get("s3", "Order.Total", "1");
        string plan = PlanOf(steps, cleanup is "none" ? string.Empty : ",\"cleanup\":[" + Cancel + "]");

        using Ran ran = await RunAsync(Doc("\"rerun\":\"safe\",\"before\":\"none\"," + Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Equal(rerun ? [.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"] : [.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Equal(rerun ? "single-route" : "write-ran", Words(ran).Reason);
    }

    // A new tab loads a page of the site and a close may tell the site the page goes: both are writes for the guard, and
    // a stall after either refuses the rerun naming it. A switch of the tab writes nothing: the rerun runs.
    [Theory]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}", "tab new SO301000", true)]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t2\"}", "tab close t2", true)]
    [InlineData("{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"t2\"}", "tab t2", false)]
    public async Task Guard_ANewTabOrAClose_RefusesTheRerun_ASwitchAllowsItAsync(string tab, string call, bool write)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("get Order.Total", Stalled, 4);
        string steps = Open + "," + tab + "," + Get("s3", "Order.Total", "1");
        _ = hosts.On("get Order.Total", "p\"1\"");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, hosts["check-c1-1"].Calls.Count(sent => sent == call));
        if (write)
        {
            Assert.Equal(("unverified", "s2", "tab", "write-ran", "1", "human"), Line(ran.First));
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
            JsonElement written = ran.Verdict.RootElement.GetProperty("write");
            Assert.Equal(("s2", "tab"), (written.GetProperty("step").GetString(), written.GetProperty("cmd").GetString()));
        }
        else
        {
            Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        }
    }

    // The note of a write that ran names the last read after it; a switch of the tab is no read of anything, so it is
    // never named there, even when it is the last step that answered (here the switch itself stalls).
    [Fact]
    public async Task Guard_TheLastReadAfterTheWrite_IsNeverATabSwitchAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("tab t1", Stalled, 4);
        string steps = Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "Open") + ",{\"id\":\"s4\",\"cmd\":\"tab\",\"value\":\"t1\"}";

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", "s2", "act", "write-ran", "1", "human"), Line(ran.First));
        Assert.Contains("tab t1", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        JsonElement write = ran.Verdict.RootElement.GetProperty("write");
        Assert.Equal(("s3", Shown), (write.GetProperty("readStep").GetString(), write.GetProperty("read").GetString()));
    }

    // A switch of the frame writes nothing: a stall after it leaves the rerun to run.
    [Fact]
    public async Task Guard_AFrameSwitch_AllowsTheRerunAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("get Order.Total", Stalled, 4);
        string steps = Open + ",{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"}," + Get("s3", "Order.Total", "1");
        _ = hosts.On("get Order.Total", "p\"1\"");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, hosts["check-c1-1"].Calls.Count(sent => sent is "frame #x"));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
    }

    // The note of a write that ran never names a switch of the frame as the last read after it, even when the switch is
    // the last step that answered.
    [Fact]
    public async Task Guard_TheLastReadAfterTheWrite_IsNeverAFrameSwitchAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("frame top", Stalled, 4);
        string steps = Open + "," + Act("s2") + "," + Get("s3", "Order.Status", "Open") + ",{\"id\":\"s4\",\"cmd\":\"frame\",\"value\":\"top\"}";

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", "s2", "act", "write-ran", "1", "human"), Line(ran.First));
        Assert.Contains("frame top", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        JsonElement write = ran.Verdict.RootElement.GetProperty("write");
        Assert.Equal(("s3", Shown), (write.GetProperty("readStep").GetString(), write.GetProperty("read").GetString()));
    }

    // ---- triage ----

    // Step 1, environment: a cache that says stale, errors the plan did not expect, a build other than the check's.
    [Fact]
    public async Task Triage_ACacheThatSaysStale_IsUnverifiedStaleAsync()
    {
        CheckHosts hosts = Green().On("cache", "build=p\"b2\" page=p\"b1\" stale=yes").On(Status, Other);
        string steps = Open + ",{\"id\":\"s2\",\"cmd\":\"cache\"}," + Get("s3", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "stale", "human"), Words(ran));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // A cache of a page that shows no build is no stale environment: the triage goes on to the mismatch.
    [Fact]
    public async Task Triage_ACacheThatSaysUnknown_IsNotStaleAsync()
    {
        CheckHosts hosts = Green()
            .On("cache", "build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown")
            .On(Status, Other);
        string steps = Open + ",{\"id\":\"s2\",\"cmd\":\"cache\"}," + Get("s3", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("verified-mismatch", null, "human"), Words(ran));
    }

    [Theory]
    [InlineData(false, "errors")]
    [InlineData(true, "verified-mismatch")]
    public async Task Triage_ConsoleErrors_AreUnverifiedErrorsUnlessThePlanExpectsThemAsync(bool expected, string outcome)
    {
        CheckHosts hosts = Green().On("errors", "1 console, 0 page errors since mark 1").On(Status, Other);
        string errors = "{\"id\":\"s3\",\"cmd\":\"errors\"" + (expected ? ",\"expect\":{\"console\":1}" : string.Empty) + "}";
        string steps = "{\"id\":\"s0\",\"cmd\":\"mark\"}," + Open + "," + errors + "," + Get("s4", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(outcome, expected ? Words(ran).Verdict : Words(ran).Reason);
    }

    [Theory]
    [InlineData("p\\\"b9\\\"", "build")]
    [InlineData("p\\\"b1\\\"", "verified-mismatch")]
    public async Task Triage_ABuildOtherThanTheChecks_IsUnverifiedBuildAsync(string build, string outcome)
    {
        CheckHosts hosts = Green().On(Status, Other);

        using Ran ran = await RunAsync(Doc("\"build\":\"" + build + "\"," + Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal(outcome, outcome is "build" ? Words(ran).Reason : Words(ran).Verdict);
    }

    // Step 3: the same step passes in the rerun: flaky, both results kept and named in the verdict file.
    [Fact]
    public async Task Triage_AMissThatPassesInTheRerun_IsFlakyWithBothResultsAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Other);

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("flaky", "s2", "value", null, "2", "human"), Line(ran.First));
        JsonElement flaky = ran.Verdict.RootElement.GetProperty("flaky");
        Assert.Equal((1, 2), (flaky.GetProperty("failing").GetInt32(), flaky.GetProperty("passing").GetInt32()));
        Assert.False(flaky.GetProperty("ranOut").GetBoolean());
        string[] results = [.. Attempts(ran).Select(attempt => attempt.GetProperty("result").GetString()!)];
        Assert.Equal(2, results.Distinct(StringComparer.Ordinal).Count());
        Assert.All(results, result => Assert.True(File.Exists(result), result));
    }

    // A within_s wait that ran out in the failing run: the flaky verdict says so.
    [Fact]
    public async Task Triage_FlakyAfterAWaitThatRanOut_CarriesTheRanOutFlagAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Other);
        string plan = PlanOf(Open + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\",\"within_s\":1}}");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Equal("flaky", Words(ran).Verdict);
        JsonElement flaky = ran.Verdict.RootElement.GetProperty("flaky");
        Assert.True(flaky.GetProperty("ranOut").GetBoolean());
        Assert.True(flaky.GetProperty("polls").GetInt32() > 1, flaky.GetRawText());
    }

    // A value that turns within within_s: the pass path, with its poll count in the verdict file.
    [Fact]
    public async Task Triage_AValueThatTurnsInTime_PassesWithItsPollsAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Other).On(Status, Other).On(Status, Shown);
        string plan = PlanOf(Open + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\",\"within_s\":10}}");

        using Ran ran = await RunAsync(Doc(Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Equal(("unverified", null, null, "single-route", "1", "human"), Line(ran.First));
        JsonElement s2 = Assert.Single(ran.Verdict.RootElement.GetProperty("steps").EnumerateArray(), step => step.GetProperty("id").GetString() is "s2");
        Assert.Equal(3, s2.GetProperty("polls").GetInt32());
        Assert.False(s2.GetProperty("ranOut").GetBoolean());
    }

    // The rerun's pre fails after a write of attempt 1: state-left.
    [Fact]
    public async Task Triage_TheRerunsPreFailsAfterAWrite_IsStateLeftAsync()
    {
        CheckHosts hosts = Green().On("get Order.Description", "p\"x\"");
        _ = hosts["check-c1-2"].On(Status, Other);
        string pre = ",\"pre\":[" + Get("p0", "Order.Status", "Open") + "],\"cleanup\":[" + Cancel + "]";
        string steps = Open + "," + SetDesc + "," + Act("s3") + "," + Get("s4", "Order.Description", "y");

        using Ran ran = await RunAsync(Doc("\"rerun\":\"safe\",\"before\":\"none\"," + Limits(3, 5), PlanOf(steps, pre)), hosts, jitter: 0);

        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        Assert.Equal(("unverified", "state-left", "human"), Words(ran));
        Assert.Equal(1, ran.Exit);
    }

    // Step 4, stable: a premise of basis guess is observed first.
    [Fact]
    public async Task Triage_AStableMissOnAGuess_IsPremiseUnconfirmedObserveAsync()
    {
        CheckHosts hosts = Green().On(Status, Other);
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", "Open", ",\"premise\":\"p2\""));
        string premises = "\"premises\":[" + Premise("p1") + "," + Premise("p2", basis: "guess", src: string.Empty) + "],";

        using Ran ran = await RunAsync(Doc(premises + Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("premise-unconfirmed", "s2", "value", null, "2", "observe:p2"), Line(ran.First));
    }

    // Any other basis, or no premise: verified-mismatch, next=human, with want, got and src in the verdict file.
    [Theory]
    [InlineData("code")]
    [InlineData("data")]
    [InlineData("none")]
    public async Task Triage_AStableMissOnCodeOrNoPremise_IsVerifiedMismatchWithBothSidesAsync(string basis)
    {
        CheckHosts hosts = Green().On(Status, Other);
        string premise = basis is "none" ? string.Empty : ",\"premise\":\"p1\"";
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", "Open", premise + ",\"src\":\"seeded defect\""));
        string premises = basis is "none" ? string.Empty : "\"premises\":[" + Premise("p1", basis: basis, src: "SOOrderEntry.cs:412") + "],";

        using Ran ran = await RunAsync(Doc(premises + Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("verified-mismatch", "s2", "value", null, "2", "human"), Line(ran.First));
        JsonElement mismatch = ran.Verdict.RootElement.GetProperty("mismatch");
        Assert.Equal("Open", mismatch.GetProperty("want").GetString());
        Assert.Equal(Other, mismatch.GetProperty("got").GetString());
        string? src = mismatch.GetProperty("src").GetString();
        if (basis is "none")
        {
            // No premise: the src the verdict file holds for the miss is the step's own.
            string? stepSrc = Assert.Single(
                    ran.Verdict.RootElement.GetProperty("steps").EnumerateArray(),
                    step => step.GetProperty("id").GetString() is "s2" && step.GetProperty("attempt").GetInt32() is 2)
                .GetProperty("src").GetString();
            Assert.Equal("seeded defect", src ?? stepSrc);
        }
        else
        {
            Assert.Equal("SOOrderEntry.cs:412", src);
        }
    }

    // A miss with one attempt allowed: no rerun, unverified no-rerun.
    [Fact]
    public async Task Triage_AMissWithOneAttemptAllowed_IsUnverifiedNoRerunAsync()
    {
        CheckHosts hosts = Green().On(Status, Other);

        using Ran ran = await RunAsync(Doc(Limits(1, 5)), hosts, jitter: 0);

        Assert.Equal(("unverified", "no-rerun", "human"), Words(ran));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Equal(1, ran.Exit);
    }

    // A miss after a write: the guard refuses the triage rerun; write-ran, never verified-mismatch.
    [Fact]
    public async Task Triage_AMissAfterAWrite_IsWriteRanNeverAMismatchAsync()
    {
        CheckHosts hosts = Green().On(Status, Other);
        string steps = Open + "," + SetDesc + "," + Act("s3") + "," + Get("s4", "Order.Status", "Open");

        using Ran ran = await RunAsync(Doc("\"before\":\"none\"," + Limits(3, 5), PlanOf(steps)), hosts, jitter: 0);

        Assert.Equal(("unverified", "write-ran", "human"), Words(ran));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.DoesNotContain("verified-mismatch", ran.First, StringComparison.Ordinal);
    }

    // ---- a native dialog no arm answered ----

    // The first non-pass of a check failed with the why dialog (the notes of the answer said a native dialog no arm
    // answered): unverified reason=dialog, next=human, exit 1, no rerun and no routes; a route that would have agreed
    // is not run. The page's own behaviour: no triage would tell more.
    [Fact]
    public async Task Dialog_TheFirstNonPassIsAnUnarmedDialog_IsUnverifiedNextHumanWithoutRoutesAsync()
    {
        CheckHosts hosts = Green().On(Status, Shown + "; dialog confirm t2 p\"Sure?\" dismissed");
        string route = Route("s2", "field", Get("v1", "Order.StatusText", "Open"));
        _ = hosts.On("get Order.StatusText", Shown);

        using Ran ran = await RunAsync(Doc("\"verify\":[" + route + "]," + Limits(3, 5)), hosts, jitter: 0);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "s2", "dialog", "dialog", "1", "human"), Line(ran.First));
        Assert.Equal(("unverified", "dialog", "human"), Words(ran));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Empty(hosts.Delays.Backoffs);
        JsonElement only = Assert.Single(ran.Verdict.RootElement.GetProperty("routes").EnumerateArray());
        Assert.Equal(("not run", false), (only.GetProperty("note").GetString(), only.GetProperty("ran").GetBoolean()));
    }

    // A native dialog a shot of a check met (after s1) is the fail of the next main step s2: the shot never changes
    // what the run judges. The verdict is the same as any dialog the attempt met.
    [Fact]
    public async Task Dialog_ADialogAShotMet_IsTheFailOfTheNextStepAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("shot Order.Status", "x.png 160x22 tokens=6; dialog confirm t1 p\"hey\" dismissed");
        const string Evidence = "\"evidence\":[{\"id\":\"e1\",\"after\":\"s1\",\"addr\":\"Order.Status\"}]";
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", "Open"));

        using Ran ran = await RunAsync(Doc(Evidence + "," + Limits(3, 5), plan), hosts, jitter: 0);

        Assert.Contains("shot Order.Status", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "dialog", "human"), Words(ran));
        Assert.Equal("1", Line(ran.First).Attempts);
        JsonElement attempt = Assert.Single(Attempts(ran));
        Assert.Equal("dialog", attempt.GetProperty("reason").GetString());
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // ---- exit codes and line 1 ----

    // 0 verified-pass (not reachable without a second route); 3 blocked on env-terminal; 4 unverified on an
    // env-transient reason; 2 only a refused check file, so a usage answer at run time is unverified usage exit 1; 1
    // everything else. Line 1 within 200 characters with an id of 48; reason= left out exactly for verified-mismatch,
    // flaky and premise-unconfirmed (and verified-pass).
    [Theory]
    [InlineData("pass", "unverified", "single-route", "human", 1)]
    [InlineData("site-down", "unverified", "site-down", "wait", 4)]
    [InlineData("busy", "unverified", "busy", "wait", 4)]
    [InlineData("login", "blocked", "login", "human", 3)]
    [InlineData("setup", "blocked", "setup", "human", 3)]
    [InlineData("miss", "blocked", "miss", "human", 1)]
    [InlineData("usage", "unverified", "usage", "revise", 1)]
    [InlineData("write-ran", "unverified", "write-ran", "human", 1)]
    [InlineData("no-rerun", "unverified", "no-rerun", "human", 1)]
    [InlineData("stale", "unverified", "stale", "human", 1)]
    [InlineData("build", "unverified", "build", "human", 1)]
    [InlineData("flaky", "flaky", null, "human", 1)]
    [InlineData("mismatch", "verified-mismatch", null, "human", 1)]
    [InlineData("premise", "premise-unconfirmed", null, "observe:p2", 1)]
    public async Task Exit_PerVerdict_AndLineOneAsync(string scenario, string verdict, string? reason, string next, int exit)
    {
        string id = "c-" + new string('a', 46);
        Assert.Equal(48, id.Length);
        (string json, CheckHosts hosts) = Scenario(scenario, id);

        using Ran ran = await RunAsync(json, hosts, jitter: 1);

        Assert.Equal(exit, ran.Exit);
        Assert.InRange(ran.First.Length, 1, 200);
        (string seen, _, _, string? seenReason, _, string seenNext) = Line(ran.First, id);
        Assert.Equal((verdict, reason, next), (seen, seenReason, seenNext));
        Assert.Equal(reason is null, !ran.First.Contains(" reason=", StringComparison.Ordinal));
        Assert.Equal((verdict, reason, next), Words(ran));
        Assert.Equal(exit, ran.Verdict.RootElement.GetProperty("exit").GetInt32());
    }

    // ---- the lock of a check id ----

    // A second run of the same id while the first runs: check busy, exit 4, no verdict file, nothing sent. Another id
    // runs alongside. After the first, the id runs again.
    [Fact]
    public async Task Lock_ASecondRunOfTheSameId_IsBusyAndRunsNothing_AnotherIdRunsAlongsideAsync()
    {
        CheckHosts first = Green();
        CheckHosts second = Green();
        CheckHosts other = Green();
        CheckOutcome? busy = null;
        CheckOutcome? alongside = null;
        first["check-c1-1"].During = async request =>
        {
            if (request is not Status || busy is not null)
            {
                return;
            }

            busy = await CheckController.RunAsync(
                Compiled(Doc(Limits(3, 5))), _state.Path, session => second.For(session), second.Clock, second.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
            // A plan of its own id: the result file of each run is its own (the tests compile with one fixed run id).
            string plan = PlanOf(GreenSteps).Replace("\"id\":\"p1\"", "\"id\":\"p2\"", StringComparison.Ordinal);
            alongside = await CheckController.RunAsync(
                Compiled(Doc(Limits(3, 5), plan, id: "\"c2\"")), _state.Path, session => other.For(session), other.Clock, other.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
        };

        using Ran ran = await RunAsync(Doc(Limits(3, 5)), first, jitter: 0);

        Assert.NotNull(busy);
        Assert.Equal(4, busy.Exit);
        Assert.Equal(["check busy: c1"], busy.Lines);
        Assert.Null(busy.VerdictPath);
        Assert.Empty(second.Asked);
        Assert.NotNull(alongside);
        Assert.Equal(1, alongside.Exit);
        Assert.StartsWith("check c2: unverified reason=single-route ", alongside.Lines[0], StringComparison.Ordinal);
        Assert.Equal(1, ran.Exit);
        string[] verdicts = Directory.GetFiles(Path.Combine(_state.Path, "checks", "results"));
        Assert.Equal(2, verdicts.Length);

        // The lock is let go: the same id runs again (its files share the fixed run id of the tests, so only the run counts).
        CheckHosts again = Green();
        CheckOutcome later = await CheckController.RunAsync(
            Compiled(Doc(Limits(3, 5))), _state.Path, session => again.For(session), again.Clock, again.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
        Assert.StartsWith("check c1: unverified reason=single-route ", later.Lines[0], StringComparison.Ordinal);
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], again.Asked);
    }

    [GeneratedRegex(
        @"^check (?<id>\S+): (?<verdict>\S+)(?: (?<step>(?!reason=)(?!attempts=)\S+) (?<kind>(?!reason=)(?!attempts=)\S+))?(?: reason=(?<reason>\S+))? attempts=(?<n>\d+) next=(?<next>\S+) verdict \S+$",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 10000)]
    private static partial Regex LineOne { get; }

    // A plan with an open and a read of Order.Status that wants Open, every session answering it Open.
    private static CheckHosts Green() => new CheckHosts().On("open SO301000", OpenOk).On(Status, Shown);

    private static string Limits(int attempts, int backoff)
    {
        return "\"limits\":{\"attempts\":" + attempts.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ",\"backoff_s\":" + backoff.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
    }

    // One scenario of the exit table: its check and its hosts.
    private static (string Json, CheckHosts Hosts) Scenario(string name, string id)
    {
        string quoted = "\"" + id + "\"";
        CheckHosts hosts = Green();
        string limits = Limits(name is "no-rerun" ? 1 : 2, 1);
        string plan = PlanOf(GreenSteps);
        string more = limits;
        (string Request, string Line, int Code)? reply = name switch
        {
            "site-down" => ("open SO301000", Stalled, 4),
            "busy" => ("open SO301000", "busy: the host runs another command", 4),
            "login" => ("open SO301000", LoginLost, 3),
            "setup" => ("open SO301000", "no profile for site lab", 3),
            "miss" => (Status, "not found: Order.Status", 1),
            "usage" => (Status, "bad selector: css:x", 2),
            "write-ran" => ("get Order.Total", Stalled, 4),
            "no-rerun" or "mismatch" or "stale" or "build" or "premise" => (Status, Other, 0),
            _ => null,
        };
        if (reply is { } scripted)
        {
            _ = hosts.On(scripted.Request, scripted.Line, scripted.Code);
        }

        if (name is "flaky")
        {
            _ = hosts["check-" + id + "-1"].On(Status, Other);
        }

        _ = hosts.On("cache", "build=p\"b2\" page=p\"b1\" stale=yes");
        plan = name switch
        {
            "write-ran" => PlanOf(Open + "," + Act("s2") + "," + Get("s3", "Order.Total", "1")),
            "stale" => PlanOf(Open + ",{\"id\":\"s2\",\"cmd\":\"cache\"}," + Get("s3", "Order.Status", "Open")),
            "premise" => PlanOf(Open + "," + Get("s2", "Order.Status", "Open", ",\"premise\":\"p2\"")),
            _ => plan,
        };
        more = name switch
        {
            "build" => "\"build\":\"p\\\"b9\\\"\"," + limits,
            "premise" => "\"premises\":[" + Premise("p2", basis: "guess", src: string.Empty) + "]," + limits,
            _ => more,
        };

        return (Doc(more, plan, id: quoted), hosts);
    }

    private static (string Verdict, string? Step, string? Kind, string? Reason, string Attempts, string Next) Line(string line, string id = "c1")
    {
        Match match = LineOne.Match(line);
        Assert.True(match.Success, line);
        Assert.Equal(id, match.Groups["id"].Value);
        return (
            match.Groups["verdict"].Value,
            match.Groups["step"].Success ? match.Groups["step"].Value : null,
            match.Groups["kind"].Success ? match.Groups["kind"].Value : null,
            match.Groups["reason"].Success ? match.Groups["reason"].Value : null,
            match.Groups["n"].Value,
            match.Groups["next"].Value);
    }

    private static (string Verdict, string? Reason, string Next) Words(Ran ran)
    {
        JsonElement root = ran.Verdict.RootElement;
        return (root.GetProperty("verdict").GetString()!, root.GetProperty("reason").GetString(), root.GetProperty("next").GetString()!);
    }

    private static JsonElement[] Attempts(Ran ran) => [.. ran.Verdict.RootElement.GetProperty("attempts").EnumerateArray()];

    private async Task<Ran> RunAsync(string json, CheckHosts hosts, double jitter, IAskStore? asks = null, string? state = null)
    {
        CompiledCheck check = Compiled(json);
        CheckOutcome outcome = await CheckController.RunAsync(
            check, state ?? _state.Path, session => hosts.For(session), hosts.Clock, hosts.Delays, () => jitter, asks, TestContext.Current.CancellationToken);
        Assert.True(outcome.VerdictPath is not null, string.Join('\n', outcome.Lines));
        return new Ran(outcome, JsonDocument.Parse(await File.ReadAllBytesAsync(outcome.VerdictPath, TestContext.Current.CancellationToken)));
    }

    // A check run: its outcome and its verdict file.
    private sealed class Ran(CheckOutcome outcome, JsonDocument verdict) : IDisposable
    {
        public int Exit => outcome.Exit;

        public string First => outcome.Lines[0];

        public JsonDocument Verdict => verdict;

        public void Dispose() => verdict.Dispose();
    }

    // An ask queue that answers every ask with the same outcome and counts them.
    private sealed class FiledAsks(AskOutcome outcome) : IAskStore
    {
        private int _filed;

        public int Filed => Volatile.Read(ref _filed);

        public Task<AskOutcome> FileAsync(AskRequest request, TimeSpan wait, CancellationToken cancellationToken)
        {
            _ = Interlocked.Increment(ref _filed);
            return Task.FromResult(outcome);
        }
    }
}
