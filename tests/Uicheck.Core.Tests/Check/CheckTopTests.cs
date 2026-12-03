using System.Text.Json;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckEvidenceKit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// Each attempt of a check and each of its second routes starts at the top of the current tab of its session: the host
// of the session is asked for it once right before the first request of the attempt (its open) and once right before
// the first request of each route; a reopen route asks its own session before its open. Nothing else asks: an evidence
// shot taken between two main steps reads the frame the plan is in, so it never moves the session to the top. A route
// whose top failed sends none of its steps: it is a miss, never an agreement.
public sealed class CheckTopTests : IDisposable
{
    private const string Attempt = "check-c1-1";
    private const string Reopened = "check-c1-1-v";
    private const string OpenSo = "open SO301000";

    private readonly TempDirectory _state = new();

    public CheckTopTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // A green check without routes: its one attempt asks once, right before its open.
    [Fact]
    public async Task Attempt_AsksForTheTopOnceRightBeforeItsOpenAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(CheckRunKit.Limits()), hosts);

        AttemptHost host = hosts[Attempt];
        Assert.Equal([host.Calls.IndexOf(OpenSo)], host.Tops);
    }

    // A rerun is an attempt of its own: each attempt's session is asked once, right before its open.
    [Fact]
    public async Task Rerun_EachAttemptAsksOnceRightBeforeItsOpenAsync()
    {
        CheckHosts hosts = new CheckHosts().On(OpenSo, CheckRunKit.OpenOk).On(CheckRunKit.Status, CheckRunKit.Other);
        string steps = Open + "," + Get("s2", "Order.Status", "Open");

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(CheckRunKit.Limits(), PlanOf(steps)), hosts);

        foreach (string session in (string[])[Attempt, "check-c1-2"])
        {
            AttemptHost host = hosts[session];
            Assert.Contains(OpenSo, host.Calls, StringComparer.Ordinal);
            Assert.Equal([host.Calls.IndexOf(OpenSo)], host.Tops);
        }
    }

    // A net and a field route read in the session of the attempt: it is asked again right before the route's first
    // request.
    [Theory]
    [InlineData("net", CheckRunKit.NetAsk)]
    [InlineData("field", CheckRunKit.StatusText)]
    public async Task Route_InTheSessionOfTheAttempt_AsksAgainRightBeforeItsFirstRequestAsync(string kind, string request)
    {
        CheckHosts hosts = CheckRunKit.Green();

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + CheckRunKit.Limits()), hosts);

        Assert.Equal("verified-pass", ran.Line.Verdict);
        AttemptHost host = hosts[Attempt];
        Assert.Equal([host.Calls.IndexOf(OpenSo), host.Calls.IndexOf(request)], host.Tops);
    }

    // A reopen route asks its own session once, right before its open; the session of the attempt is asked once.
    [Fact]
    public async Task Route_Reopen_AsksItsOwnSessionRightBeforeItsOpenAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(Verify(RouteOf("reopen")) + "," + CheckRunKit.Limits()), hosts);

        Assert.Equal("verified-pass", ran.Line.Verdict);
        AttemptHost reopened = hosts[Reopened];
        Assert.Equal([reopened.Calls.IndexOf(OpenSo)], reopened.Tops);
        AttemptHost host = hosts[Attempt];
        Assert.Equal([host.Calls.IndexOf(OpenSo)], host.Tops);
    }

    // An evidence shot after s2 runs between two main steps, and one after the end of them: the session of the attempt
    // is still asked once only, before its open. A request for the top before the shot after s2 would move the plan out of
    // its frame before s3.
    [Fact]
    public async Task Evidence_BetweenTwoMainSteps_NeverAsksForTheTopAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();
        string steps = Open + "," + Get("s2", "Order.Status", "Open") + "," + Get("s3", "Order.Status", "Open");

        using CheckRan ran = await CheckRunKit.RunAsync(
            _state.Path, Doc(Evidence(Ev("e1", after: "s2"), Ev("e2", after: "end")) + "," + CheckRunKit.Limits(), PlanOf(steps)), hosts);

        AttemptHost host = hosts[Attempt];
        Assert.Equal(2, host.Calls.Count(call => call is "shot Order.Status"));
        Assert.Equal([host.Calls.IndexOf(OpenSo)], host.Tops);
    }

    // A busy top before a net or a field route: no step of the route is sent, the route misses, and the check is never
    // verified-pass.
    [Theory]
    [InlineData("net", CheckRunKit.NetAsk)]
    [InlineData("field", CheckRunKit.StatusText)]
    public async Task Route_ABusyTop_IsAMiss_NeverVerifiedPassAsync(string kind, string request)
    {
        CheckHosts hosts = CheckRunKit.Green();
        hosts[Attempt].TopReplies.Enqueue(new Core.Host.HostReply("top", 0));
        hosts[Attempt].TopReplies.Enqueue(new Core.Host.HostReply("busy: the host runs another command", 4));

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + CheckRunKit.Limits(attempts: 1)), hosts);

        Assert.NotEqual("verified-pass", ran.Line.Verdict, StringComparer.Ordinal);
        Assert.NotEqual(0, ran.Exit);
        Assert.DoesNotContain(request, hosts[Attempt].Calls, StringComparer.Ordinal);
        Assert.Equal("miss", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // A reopen route whose own session answers a busy top: no step of the route is sent, it misses.
    [Fact]
    public async Task Route_Reopen_ABusyTop_IsAMiss_NeverVerifiedPassAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();
        hosts[Reopened].TopReply = new Core.Host.HostReply("busy: the host runs another command", 4);

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(Verify(RouteOf("reopen")) + "," + CheckRunKit.Limits(attempts: 1)), hosts);

        Assert.NotEqual("verified-pass", ran.Line.Verdict, StringComparer.Ordinal);
        Assert.DoesNotContain(OpenSo, hosts[Reopened].Calls, StringComparer.Ordinal);
        Assert.Equal("miss", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // A busy top before attempt 1: no main step is sent, so neither a shot after a main step nor the shot at the end of
    // the main steps is taken: both are not-run, and no shot request reaches the host.
    [Fact]
    public async Task Evidence_AfterABusyTop_IsNotRun_AndNoShotIsSentAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();
        hosts[Attempt].TopReply = new Core.Host.HostReply("busy: the host runs another command", 4);
        string evidence = Evidence(Ev("e1", after: "s2"), Ev("e2", after: "end"));

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(evidence + "," + CheckRunKit.Limits(attempts: 1)), hosts);

        Assert.DoesNotContain(hosts[Attempt].Calls, call => call.StartsWith("shot ", StringComparison.Ordinal));
        Assert.DoesNotContain(OpenSo, hosts[Attempt].Calls, StringComparer.Ordinal);
        JsonElement[] shots = [.. ran.Root.GetProperty("evidence").EnumerateArray()];
        Assert.Equal(2, shots.Length);
        Assert.All(shots, shot => Assert.Equal("not-run", shot.GetProperty("failed").GetString()));
    }

    // A save as the first main step after a busy top was never sent: the write guard names no write, and the check goes on
    // to a rerun, which sends the save once.
    [Fact]
    public async Task Guard_ASaveAfterABusyTop_IsNoWriteThatRan_TheRerunRunsAsync()
    {
        CheckHosts hosts = CheckRunKit.Green();
        hosts[Attempt].TopReply = new Core.Host.HostReply("busy: the host runs another command", 4);
        string steps = Act("s1") + "," + Get("s2", "Order.Status", "Open");

        using CheckRan ran = await CheckRunKit.RunAsync(_state.Path, Doc(CheckRunKit.Limits(), PlanOf(steps)), hosts);

        Assert.NotEqual("write-ran", ran.Line.Reason, StringComparer.Ordinal);
        Assert.DoesNotContain("act save", hosts[Attempt].Calls, StringComparer.Ordinal);
        Assert.Contains("act save", hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.Equal(JsonValueKind.Null, ran.Root.TryGetProperty("write", out JsonElement write) ? write.ValueKind : JsonValueKind.Null);
    }
}
