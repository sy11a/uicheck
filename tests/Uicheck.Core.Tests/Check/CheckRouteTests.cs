using System.Collections.Concurrent;
using System.Text.Json;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The second routes of check run through scripted hosts, one per session: net, field and reopen routes that agree,
// differ or cannot be read; triage step 2 on a missed main step; the no-before cap; the order of routes and cleanup;
// the routes in the verdict file.
public sealed class CheckRouteTests : IDisposable
{
    private const string Cancel = "{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Cancel\"}";
    private const string Reopened = "check-c1-1-v";

    private readonly TempDirectory _state = new();

    public CheckRouteTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // ---- agree (all pass, all routes agree) ----

    // A green check with an agreeing route of each kind: verified-pass next=done, exit 0.
    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Agree_AGreenCheckWithAnAgreeingRoute_IsVerifiedPassExitZeroAsync(string kind)
    {
        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), Green());

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("c1", "verified-pass", null, null, null, "1", "done"), Head(ran.Line));
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal(0, ran.Root.GetProperty("exit").GetInt32());
        JsonElement route = Assert.Single(ran.Routes);
        Assert.Equal(("agree", true), (route.GetProperty("note").GetString(), route.GetProperty("ran").GetBoolean()));
    }

    // A reopen runs the plan's first open again in its own session check-<id>-<n>-v, then its steps, and that session is
    // ended; the main session sees none of the route's requests.
    [Fact]
    public async Task Reopen_RunsTheFirstOpenInItsOwnSessionAndEndsItAsync()
    {
        CheckHosts hosts = Green();

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("reopen")) + "," + Limits()), hosts);

        Assert.Equal("verified-pass", ran.Line.Verdict);
        Assert.Contains(Reopened, hosts.Asked, StringComparer.Ordinal);
        List<string> calls = hosts[Reopened].Calls;
        int open = calls.IndexOf("open SO301000");
        Assert.True(open >= 0 && open < calls.LastIndexOf(Status), string.Join(" | ", calls));
        Assert.Equal("end", calls[^1]);
        Assert.Equal(1, hosts["check-c1-1"].Calls.Count(call => call is "open SO301000"));
        JsonElement route = Assert.Single(ran.Routes);
        Assert.Equal(Reopened, route.GetProperty("session").GetString());
        Assert.True(route.GetProperty("ended").GetBoolean());
        Assert.False(route.GetProperty("sameResponse").GetBoolean());
    }

    // No route: unverified single-route, exit 1.
    [Fact]
    public async Task NoRoute_IsUnverifiedSingleRouteAsync()
    {
        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits()), Green());

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("c1", "unverified", null, null, "single-route", "1", "human"), Head(ran.Line));
    }

    // The no-before cap still wins over an agreeing route: unverified no-before, exit 1.
    [Fact]
    public async Task Cap_NoBeforeWinsOverAnAgreeingRouteAsync()
    {
        CheckHosts hosts = Green().On("get Order.Description", "p\"x\"").On("get Order.DescriptionText", "p\"x\"");
        string steps = Open + ",{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"x\"}," + Act("s3") + "," + Get("s4", "Order.Description", "x");
        string route = Route("s4", "field", Get("v1", "Order.DescriptionText", "x"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(route) + "," + Limits(), PlanOf(steps)), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "no-before", "human"), ran.Words);
        Assert.Equal("agree", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // ---- differ (one differs) ----

    // The main read passes, a route of each kind reads otherwise: unverified routes-differ next=human, exit 1, never a
    // mismatch.
    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Differ_ARouteThatReadsOtherwise_IsRoutesDifferNextHumanAsync(string kind)
    {
        CheckHosts hosts = Green();
        _ = kind switch
        {
            "net" => hosts.On(NetAsk, NetOther),
            "field" => hosts.On(StatusText, Other),
            _ => Differs(hosts),
        };

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "routes-differ", "human"), ran.Words);
        LineParts line = ran.Line;
        Assert.Equal(("unverified", "routes-differ", "1", "human"), (line.Verdict, line.Reason, line.Attempts, line.Next));
        Assert.DoesNotContain("verified-mismatch", ran.First, StringComparison.Ordinal);
        Assert.Equal("differ", Assert.Single(ran.Routes).GetProperty("note").GetString());

        // Line 1 names the route step that differed.
        Assert.Equal("v1", line.Step);
    }

    // The field moved to another tab with a stale first-route read: the main read of the old address passes on a stale
    // copy, the field route on the moved field reads the new value: routes-differ.
    [Fact]
    public async Task Differ_AMovedFieldWithAStaleFirstRead_IsRoutesDifferAsync()
    {
        CheckHosts hosts = Green().On("get Shipping.ShipVia", "p\"FEDEX-GROUND\"").On("get Totals.ShipVia", "p\"UPS-2DAY\"");
        string steps = Open + "," + Act("s2", "Shipping", ",\"effect\":\"read\"") + "," + Get("s3", "Shipping.ShipVia", "FEDEX-GROUND");
        string route = Route("s3", "field", Get("v1", "Totals.ShipVia", "FEDEX-GROUND"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(route) + "," + Limits(), PlanOf(steps)), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "routes-differ", "human"), ran.Words);
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // A route that differs and one that cannot be read, in either order: the differ wins.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Differ_AndAMissTogether_DifferWinsAsync(bool missFirst)
    {
        CheckHosts hosts = Green().On(NetAsk, "0 matches").On(StatusText, Other);
        string miss = Route("s2", "net", NetRead("v1"));
        string differ = Route("s2", "field", Get("v2", "Order.StatusText", "Open"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(missFirst ? [miss, differ] : [differ, miss]) + "," + Limits()), hosts);

        Assert.Equal(("unverified", "routes-differ", "human"), ran.Words);
        Assert.Equal(1, ran.Exit);
        Assert.Equal(["differ", "miss"], ran.Routes.Select(route => route.GetProperty("note").GetString()).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    // ---- miss (a route that cannot be read) ----

    // A net route with no matching request, a path that is missing, a body that is no JSON: unverified route-miss
    // next=revise, exit 1, never verified-mismatch.
    [Theory]
    [InlineData("0 matches")]
    [InlineData("1 match: GET /api/screen/SO301000/load 200 40 B Document.Status.value=missing")]
    [InlineData("1 match: GET /screen/SO301000 200 4,096 B Document.Status.value=not-json")]
    public async Task Miss_ANetRouteThatFindsNothingToRead_IsRouteMissNextReviseAsync(string reply)
    {
        CheckHosts hosts = Green().On(NetAsk, reply);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net")) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
    }

    // A net route whose table let older rows go reads nothing, though its listed match shows the value the check wants
    // (or no match at all): route-miss, never an agreeing route; on a missed main step, never routes-differ.
    [Theory]
    [InlineData(false, "1 match, 1 older row dropped: GET /api/screen/SO301000/load 200 40 B Document.Status.value=p\"Open\"")]
    [InlineData(false, "0 matches, 120 older rows dropped")]
    [InlineData(true, "1 match, 120 older rows dropped: GET /api/screen/SO301000/load 200 40 B Document.Status.value=p\"Open\"")]
    public async Task Miss_ANetRouteWhoseTableLetRowsGo_IsRouteMissAsync(bool mainMissed, string reply)
    {
        CheckHosts hosts = Green().On(NetAsk, reply + "; opened tab t2 http://h/x");
        if (mainMissed)
        {
            _ = hosts.On(Status, Other);
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net")) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
        Assert.DoesNotContain("agree", ran.Routes.Select(route => route.GetProperty("note").GetString()), StringComparer.Ordinal);
    }

    // A net route whose answer spilled matches did not see them: whatever its listed match shows, the check wants or
    // not, the route read nothing: route-miss, never an agreeing route; on a missed main step, never routes-differ.
    [Theory]
    [InlineData(false, "p\"Open\"")]
    [InlineData(false, "p\"On Hold\"")]
    [InlineData(true, "p\"Open\"")]
    [InlineData(true, "p\"On Hold\"")]
    public async Task Miss_ANetRouteWhoseAnswerSpilled_IsRouteMissAsync(bool mainMissed, string listed)
    {
        CheckHosts hosts = Green().On(
            NetAsk,
            "2 matches: GET /api/screen/SO301000/load 200 40 B Document.Status.value=" + listed
            + "; +1 more: /s/spill-1.txt, uicheck more 1 --from 1");
        if (mainMissed)
        {
            _ = hosts.On(Status, Other);
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net")) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
        Assert.Equal("miss", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // A net route whose body did not come in within the wait read nothing, whatever value it expects, the word pending
    // too: route-miss, never a route that differs or agrees.
    [Theory]
    [InlineData("Open")]
    [InlineData("pending")]
    [InlineData("not-json")]
    public async Task Miss_ANetRouteWhoseBodyDidNotComeIn_IsRouteMissAsync(string value)
    {
        CheckHosts hosts = Green().On(NetAsk, "1 match: GET /api/screen/SO301000/load 200 pending Document.Status.value=pending");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net", value: value)) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
        Assert.Equal("miss", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // A net route whose body holds a string that spells a word of the answer read that string: it never meets the word
    // the route expects, so the route differs, never agrees.
    [Theory]
    [InlineData("missing")]
    [InlineData("not-json")]
    [InlineData("pending")]
    public async Task Differ_ANetRouteWhoseStringSpellsTheWordItExpects_IsRoutesDifferAsync(string word)
    {
        CheckHosts hosts = Green().On(NetAsk, "1 match: GET /api/screen/SO301000/load 200 40 B Document.Status.value=p\"" + word + "\"");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net", value: word)) + "," + Limits()), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "routes-differ", "human"), ran.Words);
        Assert.Equal("differ", Assert.Single(ran.Routes).GetProperty("note").GetString());
    }

    // A field route whose address the page does not have.
    [Fact]
    public async Task Miss_AFieldRouteWhoseAddressMisses_IsRouteMissAsync()
    {
        CheckHosts hosts = Green().On(StatusText, "not found: Order.StatusText", 1);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
    }

    // A reopen whose open fails (a stall, a 500, a page that is not there): route-miss, never a mismatch.
    [Theory]
    [InlineData("site timeout: http://h/SO301000", 4)]
    [InlineData("opened http://h/SO301000 status=500", 0)]
    [InlineData("not found: SO301000", 1)]
    public async Task Miss_AReopenWhoseOpenFails_IsRouteMissAsync(string reply, int code)
    {
        CheckHosts hosts = Green();
        _ = hosts[Reopened].On("open SO301000", reply, code);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("reopen")) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
        Assert.DoesNotContain(Status, hosts[Reopened].Calls, StringComparer.Ordinal);
    }

    // A switch of the tab reads no fact: a route whose switch fails (the tab is not open) missed, never differs, and its
    // read is never sent; a route whose switch passes reads on and agrees.
    [Theory]
    [InlineData("no tab t2: open tabs t1", 2, "miss")]
    [InlineData("switched to t2 http://h/SO301000", 0, "agree")]
    public async Task Tab_ARouteThatSwitchesTheTab_MissesWhenTheSwitchFailsAsync(string reply, int code, string note)
    {
        CheckHosts hosts = Green().On("tab t2", reply, code);
        string route = Route("s2", "field", "{\"id\":\"v1\",\"cmd\":\"tab\",\"value\":\"t2\"}," + Get("v2", "Order.StatusText", "Open"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(route) + "," + Limits()), hosts);

        Assert.Equal(note, Assert.Single(ran.Routes).GetProperty("note").GetString());
        Assert.Equal(note is "agree", hosts["check-c1-1"].Calls.Contains(StatusText, StringComparer.Ordinal));
        if (note is not "miss")
        {
            return;
        }

        AssertRouteMiss(ran);
    }

    // A switch of the frame reads no fact either: a route whose switch fails (no frame, another origin, a frame the tool
    // cannot read, or an exit 1 the table names no miss for, which would be a prediction of a read) missed, never
    // differs, and its read is never sent; a route whose switch passes reads on and agrees.
    [Theory]
    [InlineData("no frame #x", 1, "miss")]
    [InlineData("frame #x odd", 1, "miss")]
    [InlineData("frame #x cross-origin", 3, "miss")]
    [InlineData("frame #x unreadable", 3, "miss")]
    [InlineData("frame #x http://h/x", 0, "agree")]
    public async Task Frame_ARouteThatSwitchesTheFrame_MissesWhenTheSwitchFailsAsync(string reply, int code, string note)
    {
        CheckHosts hosts = Green().On("frame #x", reply, code);
        string route = Route("s2", "field", "{\"id\":\"v1\",\"cmd\":\"frame\",\"value\":\"#x\"}," + Get("v2", "Order.StatusText", "Open"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(route) + "," + Limits()), hosts);

        Assert.Equal(note, Assert.Single(ran.Routes).GetProperty("note").GetString());
        Assert.Contains("frame #x", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.Equal(note is "agree", hosts["check-c1-1"].Calls.Contains(StatusText, StringComparer.Ordinal));
        if (note is not "miss")
        {
            return;
        }

        AssertRouteMiss(ran);
    }

    // The notes of the tabs at the end of an answer are no part of what a route read: a net route whose answer ends
    // with notes agrees.
    [Fact]
    public async Task Tab_ANetRouteWhoseAnswerEndsWithNotes_AgreesAsync()
    {
        CheckHosts hosts = Green().On(NetAsk, NetOpen + "; opened tab t2 http://h/x; closed tab t2");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("net")) + "," + Limits()), hosts);

        Assert.Equal("agree", Assert.Single(ran.Routes).GetProperty("note").GetString());
        Assert.Equal(0, ran.Exit);
    }

    // ---- the steps of a route, and its place before cleanup ----

    // A verify step stops its route at its first non-pass: the next step of the route is never sent.
    [Theory]
    [InlineData("p\"On Hold\"", 0, "differ")]
    [InlineData("not found: Order.StatusText", 1, "miss")]
    public async Task Steps_ARouteStopsAtItsFirstNonPassAsync(string reply, int code, string note)
    {
        CheckHosts hosts = Green().On(StatusText, reply, code).On("get Order.StatusCode", Shown);
        string route = Route("s2", "field", Get("v1", "Order.StatusText", "Open") + "," + Get("v2", "Order.StatusCode", "Open"));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(route) + "," + Limits()), hosts);

        Assert.DoesNotContain("get Order.StatusCode", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        JsonElement only = Assert.Single(ran.Routes);
        Assert.Equal(note, only.GetProperty("note").GetString());
        Assert.DoesNotContain(
            only.GetProperty("reads").EnumerateArray(),
            read => read.GetProperty("id").GetString() is "v2" && read.GetProperty("status").GetString() is "pass" or "fail");
    }

    // The routes run before cleanup, and the cleanup still runs after a route that agrees or differs.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cleanup_RunsAfterTheRoutes_AlsoAfterADifferingRouteAsync(bool differs)
    {
        CheckHosts hosts = Green();
        if (differs)
        {
            _ = hosts.On(StatusText, Other);
        }

        string plan = PlanOf(GreenSteps, ",\"cleanup\":[" + Cancel + "]");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits(), plan), hosts);

        List<string> calls = hosts["check-c1-1"].Calls;
        int route = calls.IndexOf(StatusText);
        int cleanup = calls.IndexOf("act Cancel");
        Assert.True(route >= 0 && cleanup > route, string.Join(" | ", calls));
        Assert.Equal(differs ? "routes-differ" : null, ran.Words.Reason);
    }

    // A reopen route runs before the cleanup of the main session too.
    [Fact]
    public async Task Cleanup_RunsAfterAReopenRouteAsync()
    {
        CheckHosts hosts = Green();
        ConcurrentQueue<string> order = new();
        hosts["check-c1-1"].During = request =>
        {
            order.Enqueue("main " + request);
            return Task.CompletedTask;
        };
        hosts[Reopened].During = request =>
        {
            order.Enqueue("v " + request);
            return Task.CompletedTask;
        };
        string plan = PlanOf(GreenSteps, ",\"cleanup\":[" + Cancel + "]");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("reopen")) + "," + Limits(), plan), hosts);

        List<string> seen = [.. order];
        int route = seen.IndexOf("v " + Status);
        int cleanup = seen.IndexOf("main act Cancel");
        Assert.True(route >= 0 && cleanup > route, string.Join(" | ", seen));
    }

    // ---- triage step 2 ----

    // A missed main step whose route agrees with the expectation: unverified routes-differ next=human on the main step,
    // no rerun, and the triage lists route.
    [Theory]
    [InlineData("field")]
    [InlineData("net")]
    [InlineData("reopen")]
    public async Task Triage_AMissWhoseRouteAgrees_IsRoutesDifferWithoutARerunAsync(string kind)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Other);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(1, ran.Exit);
        Assert.Equal(("c1", "unverified", "s2", "value", "routes-differ", "1", "human"), Head(ran.Line));
        Assert.Contains("route", ran.Triage, StringComparer.Ordinal);
        // No rerun: check-c1-2 saw only the end of the sweep before attempt 1.
        Assert.Equal(["end"], hosts["check-c1-2"].Calls);
        _ = Assert.Single(hosts.Asked, session => session is "check-c1-2");
    }

    // A missed main step whose route cannot be read: route-miss, never verified-mismatch.
    [Theory]
    [InlineData("field", "not found: Order.StatusText", 1)]
    [InlineData("net", "0 matches", 0)]
    [InlineData("net", "1 match: GET /api/screen/SO301000/load 200 40 B Document.Status.value=missing", 0)]
    public async Task Triage_AMissWhoseRouteCannotBeRead_IsRouteMissNeverAMismatchAsync(string kind, string reply, int code)
    {
        CheckHosts hosts = Green().On(Status, Other).On(kind is "net" ? NetAsk : StatusText, reply, code);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        AssertRouteMiss(ran);
        Assert.Contains("route", ran.Triage, StringComparer.Ordinal);
    }

    // A missed main step whose route reads the same miss goes on to the rerun; the triage rerun runs no routes, and the
    // stable miss is a mismatch.
    [Theory]
    [InlineData("field")]
    [InlineData("reopen")]
    public async Task Triage_TheRerunRunsNoRoutesAsync(string kind)
    {
        CheckHosts hosts = Green().On(Status, Other).On(StatusText, Other);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf(kind)) + "," + Limits()), hosts);

        Assert.Equal(("verified-mismatch", null, "human"), ran.Words);
        // The rerun ran in check-c1-2; its reopen session check-c1-2-v saw only the end of the sweep before attempt 1.
        Assert.Contains("open SO301000", hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.Equal(["end"], hosts["check-c1-2-v"].Calls);
        Assert.DoesNotContain(StatusText, hosts["check-c1-2"].Calls, StringComparer.Ordinal);
        Assert.Equal(1, Assert.Single(ran.Routes).GetProperty("attempt").GetInt32());
    }

    // ---- the routes in the verdict file ----

    // Every route with its keys: for, kind, steps, sameResponse (true for net and field, false for reopen), ran,
    // attempt, session, note, line, ended (set for reopen), reads with id, cmd, status, why, want, line; the file 0600.
    [Fact]
    public async Task File_EveryRouteWithItsKeysAsync()
    {
        string json = Doc(Verify(RouteOf("net", "v1"), RouteOf("field", "v2"), RouteOf("reopen", "v3")) + "," + Limits());

        using CheckRan ran = await RunAsync(_state.Path, json, Green());

        Assert.Equal("verified-pass", ran.Words.Verdict);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ran.VerdictPath));
        }

        string[] keys = ["for", "kind", "steps", "sameResponse", "ran", "attempt", "session", "note", "line", "ended", "reads"];
        JsonElement[] routes = ran.Routes;
        Assert.Equal(3, routes.Length);
        Assert.All(routes, route => Assert.Equal(keys.Order(StringComparer.Ordinal), Keys(route).Order(StringComparer.Ordinal)));
        Assert.Equal(["net", "field", "reopen"], routes.Select(route => route.GetProperty("kind").GetString()), StringComparer.Ordinal);
        Assert.Equal([true, true, false], routes.Select(route => route.GetProperty("sameResponse").GetBoolean()));
        Assert.Equal(["check-c1-1", "check-c1-1", Reopened], routes.Select(route => route.GetProperty("session").GetString()), StringComparer.Ordinal);
        Assert.Equal([JsonValueKind.Null, JsonValueKind.Null, JsonValueKind.True], routes.Select(route => route.GetProperty("ended").ValueKind));
        string[] read = ["id", "cmd", "status", "why", "want", "line"];
        for (int i = 0; i < routes.Length; i++)
        {
            JsonElement route = routes[i];
            string id = "v" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal("s2", route.GetProperty("for").GetString());
            Assert.Equal([id], route.GetProperty("steps").EnumerateArray().Select(step => step.GetString()), StringComparer.Ordinal);
            Assert.Equal(("agree", true, 1), (route.GetProperty("note").GetString(), route.GetProperty("ran").GetBoolean(), route.GetProperty("attempt").GetInt32()));
            Assert.Equal(JsonValueKind.String, route.GetProperty("line").ValueKind);
            JsonElement mine = Assert.Single(route.GetProperty("reads").EnumerateArray(), entry => entry.GetProperty("id").GetString() == id);
            Assert.Equal(read.Order(StringComparer.Ordinal), Keys(mine).Order(StringComparer.Ordinal));
            Assert.Equal("pass", mine.GetProperty("status").GetString());
            Assert.All(route.GetProperty("reads").EnumerateArray(), entry => Assert.Equal(read.Order(StringComparer.Ordinal), Keys(entry).Order(StringComparer.Ordinal)));
        }
    }

    // A route the run never reached: ran false, note "not run", no attempt, session, line or ended, no reads.
    [Fact]
    public async Task File_ARouteThatNeverRan_IsNotRunAsync()
    {
        CheckHosts hosts = Green().On("open SO301000", "login expired: run uicheck login lab", 3);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        Assert.Equal(("blocked", "login"), (ran.Words.Verdict, ran.Words.Reason));
        JsonElement route = Assert.Single(ran.Routes);
        Assert.Equal(("not run", false), (route.GetProperty("note").GetString(), route.GetProperty("ran").GetBoolean()));
        Assert.All(
            (string[])["attempt", "session", "line", "ended"],
            key => Assert.Equal(JsonValueKind.Null, route.GetProperty(key).ValueKind));
        Assert.Empty(route.GetProperty("reads").EnumerateArray());
    }

    private static (string Id, string Verdict, string? Step, string? Kind, string? Reason, string Attempts, string Next) Head(LineParts line) =>
        (line.Id, line.Verdict, line.Step, line.Kind, line.Reason, line.Attempts, line.Next);

    // The reopen session of attempt 1 reads On Hold.
    private static CheckHosts Differs(CheckHosts hosts)
    {
        _ = hosts[Reopened].On(Status, Other);
        return hosts;
    }

    // unverified route-miss next=revise, exit 1, never a mismatch.
    private static void AssertRouteMiss(CheckRan ran)
    {
        Assert.Equal(1, ran.Exit);
        Assert.Equal(("unverified", "route-miss", "revise"), ran.Words);
        LineParts line = ran.Line;
        Assert.Equal(("unverified", "route-miss", "revise"), (line.Verdict, line.Reason, line.Next));
        Assert.DoesNotContain("verified-mismatch", string.Join('\n', ran.Lines), StringComparison.Ordinal);
        Assert.Contains("miss", ran.Routes.Select(route => route.GetProperty("note").GetString()), StringComparer.Ordinal);
    }
}
