using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// A second route that a busy host kept from being read (its top answered busy, or its read did) makes the attempt busy,
// as a main step that met a busy host: the write guard first, then a backoff and the next attempt; when the attempts run
// out, unverified busy next=wait, exit 4. It is never route-miss next=revise. This holds when every main step passed and
// in the triage of a missed main step, and the entry of such an attempt in the verdict file has the reason busy. Any other
// failure of a route still ends route-miss.
public sealed class CheckRouteBusyTests : IDisposable
{
    private const string Attempt = "check-c1-1";
    private const string Busy = "busy: the host runs another command";

    private readonly TempDirectory _state = new();

    public CheckRouteBusyTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // ---- every main step passed ----

    // A route whose top is busy in attempt 1: attempt 2 runs after the backoff, its route agrees: verified-pass, exit 0.
    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task AllPass_ARouteBusyAtItsTop_IsRetried_AndVerifiedWhenItAgreesAsync(string kind)
    {
        CheckHosts hosts = Green();
        BusyTop(hosts, kind, number: 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("2", ran.Line.Attempts);
        Assert.Equal([TimeSpan.FromSeconds(1)], hosts.Delays.Backoffs);
        Assert.Contains("open SO301000", hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.Equal(2, ran.Root.GetProperty("attempts").GetArrayLength());
        JsonElement route = Assert.Single(ran.Routes);
        Assert.Equal(("agree", 2), (route.GetProperty("note").GetString(), route.GetProperty("attempt").GetInt32()));
    }

    // A route busy at its top in every attempt: unverified busy next=wait, exit 4, naming the route's first step (for a
    // reopen, the open of its own session); never route-miss next=revise.
    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task AllPass_ARouteBusyAtItsTopInEveryAttempt_IsBusyNextWaitExitFourAsync(string kind)
    {
        CheckHosts hosts = Green();
        for (int number = 1; number <= 3; number++)
        {
            BusyTop(hosts, kind, number);
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        AssertBusy(ran, attempts: "3");
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], hosts.Delays.Backoffs);
        string first = kind is "reopen" ? "s1" : "v1";
        Assert.Equal((first, "busy"), (ran.Line.Step, ran.Line.Kind));
        JsonElement route = Assert.Single(ran.Routes);
        Assert.Equal("miss", route.GetProperty("note").GetString());
        JsonElement read = Assert.Single(route.GetProperty("reads").EnumerateArray(), entry => entry.GetProperty("id").GetString() == first);
        Assert.Equal(("error", "busy", Busy), (read.GetProperty("status").GetString(), read.GetProperty("why").GetString(), read.GetProperty("line").GetString()));
    }

    // A route whose read itself answers busy in every attempt: busy next=wait, exit 4, as for a busy top.
    [Theory]
    [InlineData("net", NetAsk)]
    [InlineData("field", StatusText)]
    public async Task AllPass_ARouteWhoseReadAnswersBusy_IsBusyNextWaitAsync(string kind, string request)
    {
        CheckHosts hosts = Green().On(request, Busy, 4);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        AssertBusy(ran, attempts: "3");
        Assert.Contains(request, hosts["check-c1-3"].Calls, StringComparer.Ordinal);
    }

    // With one attempt, a busy route ends the check at once: busy next=wait, exit 4, no backoff.
    [Fact]
    public async Task AllPass_OneAttempt_ABusyRoute_IsBusyNextWaitWithoutABackoffAsync()
    {
        CheckHosts hosts = Green();
        BusyTop(hosts, "field", number: 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits(attempts: 1)), hosts);

        AssertBusy(ran, attempts: "1");
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // A route that differs wins over a busy one: routes-differ next=human, exit 1, no next attempt.
    [Fact]
    public async Task AllPass_ADifferingRouteAndABusyRoute_DifferWinsAsync()
    {
        CheckHosts hosts = Green().On(StatusText, Other);
        hosts["check-c1-1-v"].TopReply = new HostReply(Busy, 4);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("reopen"), RouteOf("field", "v2")) + "," + Limits()), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "routes-differ", "human"), ran.Words);
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // ---- the write guard ----

    // A write ran in the attempt whose route met a busy host: the guard refuses the next attempt; unverified write-ran
    // next=human, exit 1, naming the save; nothing more is sent.
    [Fact]
    public async Task Guard_AWriteRan_ABusyRoute_IsWriteRanWithoutANextAttemptAsync()
    {
        CheckHosts hosts = Green();
        BusyTop(hosts, "field", number: 1);
        string steps = GreenSteps + "," + Act("s3");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits(), PlanOf(steps)), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "write-ran", "human"), ran.Words);
        Assert.Equal(("s3", "act"), (ran.Line.Step, ran.Line.Kind));
        Assert.Equal(["end"], hosts["check-c1-2"].Calls);
        Assert.Empty(hosts.Delays.Backoffs);
    }

    // "rerun": "safe" with a cleanup that passed lets the next attempt run after a busy route; its route agrees.
    [Fact]
    public async Task Guard_RerunSafe_ABusyRoute_IsRetriedAsync()
    {
        CheckHosts hosts = Green();
        BusyTop(hosts, "field", number: 1);
        string plan = PlanOf(GreenSteps + "," + Act("s3"), ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}]");

        using CheckRan ran = await RunAsync(_state.Path, Doc("\"rerun\":\"safe\",\"before\":\"none\"," + Verify(RouteOf("field")) + "," + Limits(), plan), hosts);

        Assert.NotEqual("write-ran", ran.Words.Reason, StringComparer.Ordinal);
        Assert.Contains("act save", hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.Equal([TimeSpan.FromSeconds(1)], hosts.Delays.Backoffs);
        Assert.Equal(2, Assert.Single(ran.Routes).GetProperty("attempt").GetInt32());
    }

    // ---- the triage of a missed main step ----

    // A missed main step whose route met a busy host: attempt 2 runs as an attempt of its own (with its routes) after the
    // backoff; when it passes and its route agrees, the check is verified-pass.
    [Theory]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Triage_AMissWhoseRouteWasBusy_IsRetried_AndVerifiedWhenItPassesAsync(string kind)
    {
        CheckHosts hosts = Green();
        _ = hosts[Attempt].On(Status, Other);
        BusyTop(hosts, kind, number: 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("2", ran.Line.Attempts);
        Assert.Contains("route", ran.Triage, StringComparer.Ordinal);
        Assert.DoesNotContain("rerun", ran.Triage, StringComparer.Ordinal);
        Assert.Equal([TimeSpan.FromSeconds(1)], hosts.Delays.Backoffs);
        Assert.Equal(2, Assert.Single(ran.Routes).GetProperty("attempt").GetInt32());
    }

    // A missed main step whose route meets a busy host in every attempt: busy next=wait, exit 4; never route-miss.
    [Theory]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Triage_AMissWhoseRouteIsBusyInEveryAttempt_IsBusyNextWaitExitFourAsync(string kind)
    {
        CheckHosts hosts = Green().On(Status, Other);
        for (int number = 1; number <= 3; number++)
        {
            BusyTop(hosts, kind, number);
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        AssertBusy(ran, attempts: "3");
        Assert.Contains("route", ran.Triage, StringComparer.Ordinal);
        Assert.DoesNotContain("verified-mismatch", string.Join('\n', ran.Lines), StringComparison.Ordinal);
    }

    // A missed main step after a write whose route met a busy host: the guard refuses; write-ran, never route-miss.
    [Fact]
    public async Task Triage_AWriteRan_AMissWhoseRouteWasBusy_IsWriteRanAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts[Attempt].On(Status, Other);
        BusyTop(hosts, "field", number: 1);
        string steps = Open + "," + Act("s3") + "," + Get("s2", "Order.Status", "Open");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits(), PlanOf(steps)), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "write-ran", "human"), ran.Words);
        Assert.Equal(["end"], hosts["check-c1-2"].Calls);
    }

    // ---- what stays route-miss ----

    // A route that failed other than busy (a top of a closed browser, a read that timed out on the site) is still
    // route-miss next=revise, exit 1, with no next attempt.
    [Theory]
    [InlineData(true, "browser closed: run the command again", 3)]
    [InlineData(true, "site timeout: http://h/SO301000", 4)]
    [InlineData(false, "site timeout: http://h/SO301000", 4)]
    public async Task Scope_ARouteThatFailedOtherThanBusy_IsStillRouteMissAsync(bool top, string line, int code)
    {
        CheckHosts hosts = Green();
        if (top)
        {
            hosts[Attempt].TopReplies.Enqueue(new HostReply("top", 0));
            hosts[Attempt].TopReplies.Enqueue(new HostReply(line, code));
        }
        else
        {
            _ = hosts.On(StatusText, line, code);
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "route-miss", "revise"), ran.Words);
        Assert.Empty(hosts.Delays.Backoffs);
        Assert.Equal(["end"], hosts["check-c1-2"].Calls);
    }

    // ---- the reason of each attempt in the verdict file ----

    // An attempt whose main steps all passed but whose route met a busy host has the reason busy; the attempt after it that
    // passed has none.
    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Reason_AllPass_TheAttemptWhoseRouteWasBusy_IsBusy_ThePassingOneHasNoneAsync(string kind)
    {
        CheckHosts hosts = Green();
        BusyTop(hosts, kind, number: 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        JsonElement[] attempts = AttemptsOf(ran);
        Assert.Equal(2, attempts.Length);
        Assert.Equal("busy", attempts[0].GetProperty("reason").GetString());
        Assert.True(attempts[0].GetProperty("started").GetBoolean());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
    }

    // An attempt whose main read missed and whose route met a busy host has the reason busy, not the why of the miss.
    [Theory]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Reason_AMissWhoseRouteWasBusy_IsBusyNotTheWhyOfTheMissAsync(string kind)
    {
        CheckHosts hosts = Green();
        _ = hosts[Attempt].On(Status, Other);
        BusyTop(hosts, kind, number: 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        JsonElement[] attempts = AttemptsOf(ran);
        Assert.Equal(2, attempts.Length);
        Assert.Equal("busy", attempts[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
    }

    // An attempt that did not start (a leftover session of its name stayed busy) has the reason busy still.
    [Fact]
    public async Task Reason_AnAttemptThatDidNotStart_IsBusyAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts[Attempt].On("end", Busy, 4);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        JsonElement first = AttemptsOf(ran)[0];
        Assert.False(first.GetProperty("started").GetBoolean());
        Assert.Equal("busy", first.GetProperty("reason").GetString());
    }

    // An attempt that failed on a main step, with routes that met no busy host, keeps the why of its first non-pass.
    [Fact]
    public async Task Reason_AnAttemptThatFailedOnAMainStep_KeepsTheWhyOfItsFirstNonPassAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts[Attempt].On("open SO301000", "site timeout: http://h/SO301000", 4);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        JsonElement[] attempts = AttemptsOf(ran);
        Assert.Equal("site-timeout", attempts[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
    }

    // The top of the route of attempt n answers busy: for a net or a field route the second top of the attempt's session
    // (the first is the attempt's own), for a reopen route the top of its own session.
    private static void BusyTop(CheckHosts hosts, string kind, int number)
    {
        string session = "check-c1-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (kind is "reopen")
        {
            hosts[session + "-v"].TopReply = new HostReply(Busy, 4);
            return;
        }

        hosts[session].TopReplies.Enqueue(new HostReply("top", 0));
        hosts[session].TopReplies.Enqueue(new HostReply(Busy, 4));
    }

    // The attempts of the verdict file, in their order.
    private static JsonElement[] AttemptsOf(CheckRan ran) => [.. ran.Root.GetProperty("attempts").EnumerateArray()];

    // unverified busy next=wait, exit 4, on line 1 and in the file; never route-miss or next=revise.
    private static void AssertBusy(CheckRan ran, string attempts)
    {
        Assert.Equal(4, ran.Exit);
        Assert.Equal(("unverified", "busy", "wait"), ran.Words);
        LineParts line = ran.Line;
        Assert.Equal(("unverified", "busy", attempts, "wait"), (line.Verdict, line.Reason, line.Attempts, line.Next));
        string text = string.Join('\n', ran.Lines);
        Assert.DoesNotContain("route-miss", text, StringComparison.Ordinal);
        Assert.DoesNotContain("next=revise", text, StringComparison.Ordinal);
    }
}
