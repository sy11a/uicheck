using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck check run` end to end on the fault switches of the fixture (docs/cases/0003-feedback-loop, sections 2.3-2.5,
// slices S4 and S5), against a real host of the site lab with the acuui layer, signed in, as CheckRunFlowTests: a screen
// that answers 500 once, a lost login, a grounding miss with the asks on, a session left over from a killed run, the
// lock of a check id, and the triage of a stale build, console errors, another build, an alternating value and a value
// that turns late. The rows of a stalled open (a stall for one attempt and for all, the save that lands with its answer
// cut, then a stall, and the stalled page outside a check) wait out the navigation timeout of 30 s once per attempt:
// they are CheckRunStallFlowTests and CheckRunCutSaveFlowTests of Uicheck.Cli.Fault.Tests (large). A switch is turned
// off between two attempts only on a sign that leaves room (a result file written, then the backoff), never on a short
// race; the late value is decided by a turn of tens of seconds against a within_s well under or over it.
[Collection("console")]
public sealed partial class CheckRunFaultFlowTests : IAsyncLifetime
{
    private const string Claim = "Zq9claim the fixture answers";
    private const string OpenSo = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string ReadOpen = "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";
    private const string MissOpen = "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"On Hold\"},\"src\":\"seeded defect\"}";

    // The words of the env-transient class (section 2.1): what attempt 1 of a screen that answered 500 may name.
    private static readonly string[] _transient = ["timeout", "busy", "not-ready", "site-timeout", "site-refused", "site-error"];

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    private SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    private string Results => Path.Combine(_sandbox.StateOf("lab"), "plans", "results");

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    // ---- attempts (2.3) ----

    // SO301000 answers 500 in attempt 1 and is repaired once attempt 1's result file is written: the check runs again.
    // The backoff of 1 s is the room for the repair (a switch of the fixture in this process, turned within the 50 ms
    // of a poll); the wait of the backoff itself is pinned by Stall_ForOneAttempt of Uicheck.Cli.Fault.Tests.
    [Fact]
    public async Task Screen500_ForOneAttempt_RunsAgainAsync()
    {
        await Lab.Fixture.FailScreenAsync("SO301000");
        string plan = Plan("screen500-plan", "\"SO301000\"", OpenSo + "," + ReadOpen);

        (int code, string[] lines) = await RunWhileAsync(
            Check("so-500", plan, Limits(2, 1)), () => ResultCount() >= 1, async () => await Lab.Fixture.ResetSwitchesAsync());

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-500: unverified reason=single-route attempts=2 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        Assert.Contains(Attempts(verdict)[0].GetProperty("reason").GetString(), _transient, StringComparer.Ordinal);
    }

    // A login lost before the run: blocked login, next=human, exit 3, exactly one attempt.
    [Fact]
    public async Task LoginLost_IsBlockedLoginExitThreeInOneAttemptAsync()
    {
        await Lab.Fixture.LoseLoginAsync();
        string plan = Plan("login-plan", "\"SO301000\"", OpenSo + "," + ReadOpen);

        (int code, string[] lines) = Run(Check("so-login", plan, Limits(3, 1)));

        Assert.Equal(3, code);
        Assert.StartsWith("check so-login: blocked ", lines[0], StringComparison.Ordinal);
        Assert.Contains(" reason=login attempts=1 next=human verdict ", lines[0], StringComparison.Ordinal);
        Assert.Equal(1, ResultCount());
    }

    // A field the page does not have, with the asks on: the ask is filed, blocked on it, exit 1, no rerun.
    [Fact]
    public void GroundingMiss_WithTheAsksOn_IsBlockedOnItsAskWithoutARerun()
    {
        _sandbox.WriteSites("{ \"sites\": { \"lab\": { \"baseUrl\": \"" + Lab.Fixture.BaseAddress.AbsoluteUri + "\", \"ask\": true, "
            + "\"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" } } } }");
        const string missing = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.NoSuchField\",\"expect\":{\"value\":\"x\"}}";
        string plan = Plan("ground-plan", "\"SO301000\"", OpenSo + "," + missing);

        (int code, string[] lines) = Run(Check("so-ground", plan, Limits(3, 1)));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-ground: blocked s2 miss reason=miss attempts=1 next=answer:q1 verdict \S+$", lines[0]);
        Assert.True(File.Exists(Path.Combine(_sandbox.StateOf("lab"), "asks", "q-1.json")));
        Assert.Equal(1, ResultCount());
    }

    // A session of the name of attempt 1 left over from a killed run is ended before the attempt, never used: the
    // sessions after the run are those before it less the leftover.
    [Fact]
    public async Task LeftoverSession_IsEndedAndNeverReusedAsync()
    {
        HostReply left = await Lab.AskAsync("check-so-left-1", "open", "SO301000");
        Assert.True(left.Code is 0, left.Line);
        int before = await Lab.SessionsAsync();

        (int code, string[] lines) = Run(Check("so-left", Plan("left-plan", "\"SO301000\"", OpenSo + "," + ReadOpen), Limits(3, 1)));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-left: unverified reason=single-route attempts=1 next=human verdict \S+$", lines[0]);
        Assert.Equal(before - 1, await Lab.SessionsAsync());
    }

    // ---- the same faults outside a check (S1, D5) ----

    // A plain open of a screen that answers 500 is no failure outside a check: exit 0, the status named.
    [Fact]
    public async Task PlainOpen_OfAScreenThatAnswers500_KeepsExitZeroAsync()
    {
        await Lab.Fixture.FailScreenAsync("SO301000");

        (int code, string output, string error) = _sandbox.Run(["--site", "lab", "--session", "plain-500", "open", "SO301000"]);

        Assert.Equal((0, string.Empty), (code, error));
        Assert.StartsWith("opened ", output, StringComparison.Ordinal);
        Assert.Contains(" status=500", output, StringComparison.Ordinal);
    }

    // ---- the lock of a check id ----

    // The lock of the id is held (a run of it in progress): check busy, exit 4, no verdict file, no request to the
    // fixture, no session; another id runs alongside.
    [Fact]
    public async Task Lock_HeldForTheId_IsCheckBusyAndAnotherIdRunsAsync()
    {
        string checks = Path.Combine(_sandbox.StateOf("lab"), "checks");
        _ = Directory.CreateDirectory(checks);
        int requests = Lab.Requests;
        int sessions = await Lab.SessionsAsync();
        string plan = Plan("busy-plan", "\"SO301000\"", OpenSo + "," + ReadOpen);
        await using FileStream held = new(Path.Combine(checks, "so-busy.run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        (int code, string[] lines) = Run(Check("so-busy", plan, Limits(3, 1)));

        Assert.Equal(4, code);
        Assert.Equal(["check busy: so-busy"], lines);
        Assert.Equal(requests, Lab.Requests);
        Assert.Equal(sessions, await Lab.SessionsAsync());
        Assert.False(Directory.Exists(Path.Combine(checks, "results")));

        (int otherCode, string[] otherLines) = Run(Check("so-free", plan, Limits(3, 1)));

        Assert.Equal(1, otherCode);
        Assert.StartsWith("check so-free: unverified reason=single-route ", otherLines[0], StringComparison.Ordinal);
        Assert.True(held.CanWrite);
    }

    // ---- triage (2.5) ----

    // The front cache pins the old build of the shells: the cache step says stale; a miss is unverified stale.
    [Fact]
    public async Task Triage_StaleBuild_IsUnverifiedStaleAsync()
    {
        _ = await Lab.Fixture.PinShellAsync();
        const string steps = OpenSo + ",{\"id\":\"s2\",\"cmd\":\"cache\"}," + MissOpen;

        (int code, string[] lines) = Run(Check("so-stale", Plan("stale-plan", "\"SO301000\"", steps), Limits(3, 1)));

        Assert.Equal(1, code);
        // The first non-pass may be the cache step itself (a stale answer exits non-zero) or the read: either is a
        // prediction miss, and the environment step of triage names it stale.
        Assert.Matches(@"^check so-stale: unverified s[23] \S+ reason=stale attempts=1 next=human verdict \S+$", lines[0]);
    }

    // Console and page errors the plan does not expect: a miss is unverified errors.
    [Fact]
    public void Triage_ConsoleErrorsNotExpected_IsUnverifiedErrors()
    {
        const string steps = "{\"id\":\"s0\",\"cmd\":\"mark\"},{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"/__errors\"},{\"id\":\"s2\",\"cmd\":\"errors\"},"
            + "{\"id\":\"s4\",\"cmd\":\"open\",\"addr\":\"SO301000\"}," + MissOpen;

        (int code, string[] lines) = Run(Check("so-errors", Plan("errors-plan", "\"/__errors\",\"SO301000\"", steps), Limits(3, 1)));

        Assert.Equal(1, code);
        // The first non-pass may be the errors step itself (errors over 0 exit non-zero) or the read: either is a
        // prediction miss, and the environment step of triage names it errors.
        Assert.Matches(@"^check so-errors: unverified s[23] \S+ reason=errors attempts=1 next=human verdict \S+$", lines[0]);
    }

    // The check names a build the run did not meet: a miss is unverified build.
    [Fact]
    public void Triage_ABuildOtherThanTheChecks_IsUnverifiedBuild()
    {
        string plan = Plan("build-plan", "\"SO301000\"", OpenSo + "," + MissOpen);

        (int code, string[] lines) = Run(Check("so-build", plan, "\"build\":\"p\\\"zz-none\\\"\"," + Limits(3, 1)));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-build: unverified s3 value reason=build attempts=1 next=human verdict \S+$", lines[0]);
    }

    // External Ref alternates per load: attempt 1 misses, the triage rerun passes: flaky, both result files named.
    [Fact]
    public async Task Triage_AlternatingValue_IsFlakyWithBothResultsAsync()
    {
        await Lab.Fixture.AlternateValueAsync();
        const string steps = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"FV301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.ExternalRef\",\"expect\":{\"value\":\"EXT-2\"}}";

        (int code, string[] lines) = Run(Check("so-flaky", Plan("flaky-plan", "\"FV301000\"", steps), Limits(3, 1)));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-flaky: flaky s2 value attempts=2 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement flaky = verdict.RootElement.GetProperty("flaky");
        Assert.Equal((1, 2), (flaky.GetProperty("failing").GetInt32(), flaky.GetProperty("passing").GetInt32()));
        string[] results = [.. Attempts(verdict).Select(attempt => attempt.GetProperty("result").GetString()!)];
        Assert.Equal(2, results.Distinct(StringComparer.Ordinal).Count());
        Assert.All(results, result => Assert.True(File.Exists(result), result));
    }

    // Customer Order turns 30 s after its load, the read waits 4 s: attempt 1 runs out. The switch goes off 1.5 s after
    // attempt 1's page was served (attempt 1 lasts its 4 s more), so the rerun's page shows the value at once: flaky,
    // with the ran-out flag.
    [Fact]
    public async Task Triage_LateValueWithinTooShort_IsFlakyWithTheRanOutFlagAsync()
    {
        await Lab.Fixture.TurnValueLateAsync(TimeSpan.FromSeconds(30));
        string plan = Plan("late-short-plan", "\"FV301000\"", LateRead(4));

        (int code, string[] lines) = await RunWhileAsync(
            Check("so-late1", plan, Limits(3, 1)),
            () => FieldPageLoads() >= 1,
            async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5), TimeProvider.System, CancellationToken.None);
                await Lab.Fixture.ResetSwitchesAsync();
            });

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-late1: flaky s2 value attempts=2 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        Assert.True(verdict.RootElement.GetProperty("flaky").GetProperty("ranOut").GetBoolean());
    }

    // Customer Order turns 8 s after its load, the read waits up to 30 s (the most within_s takes): the pass path, with
    // its polls in the verdict.
    [Fact]
    public async Task Triage_LateValueWithinLongEnough_PassesWithItsPollsAsync()
    {
        await Lab.Fixture.TurnValueLateAsync(TimeSpan.FromSeconds(8));

        (int code, string[] lines) = Run(Check("so-late2", Plan("late-long-plan", "\"FV301000\"", LateRead(30)), Limits(3, 1)));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-late2: unverified reason=single-route attempts=1 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement s2 = Assert.Single(verdict.RootElement.GetProperty("steps").EnumerateArray(), step => step.GetProperty("id").GetString() is "s2");
        Assert.True(s2.GetProperty("polls").GetInt32() > 1, s2.GetRawText());
        Assert.False(s2.GetProperty("ranOut").GetBoolean());
    }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VerdictTail { get; }

    // An open of FV301000 and a read of Customer Order that wants PO-77 within the seconds given.
    private static string LateRead(int within)
    {
        return "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"FV301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.CustomerOrder\",\"expect\":{\"value\":\"PO-77\",\"within_s\":"
            + within.ToString(CultureInfo.InvariantCulture) + "}}";
    }

    private static string Limits(int attempts, int backoff)
    {
        return "\"limits\":{\"attempts\":" + attempts.ToString(CultureInfo.InvariantCulture)
            + ",\"backoff_s\":" + backoff.ToString(CultureInfo.InvariantCulture) + "}";
    }

    // A plan of the site lab.
    private static string Plan(string id, string targets, string steps)
    {
        return "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"id\":\"" + id + "\",\"targets\":[" + targets + "]"
            + ",\"steps\":[" + steps + "]}";
    }

    // A check of the site lab around a plan, with more keys (JSON members, no leading comma).
    private static string Check(string id, string plan, string more) =>
        "{\"contract\":\"uicheck-check/1\",\"id\":\"" + id + "\",\"claim\":\"" + Claim + "\"," + more + ",\"plan\":" + plan + "}";

    private static JsonElement[] Attempts(JsonDocument verdict) => [.. verdict.RootElement.GetProperty("attempts").EnumerateArray()];

    // The plan result files written so far: one per attempt that ran.
    private int ResultCount() => Directory.Exists(Results) ? Directory.GetFiles(Results, "*.json").Length : 0;

    // The loads of the page of FV301000 the fixture was asked for.
    private int FieldPageLoads() =>
        Lab.Fixture.RequestedPaths.Count(path => path is "/screen/FV301000" or "/Scripts/Screens/FV301000.html");

    // A check run while a watcher turns a switch once its sign holds (the sign polled every 50 ms; the switch turned once).
    private async Task<(int Code, string[] Lines)> RunWhileAsync(string check, Func<bool> sign, Func<Task> change)
    {
        using CancellationTokenSource stop = new();
        Task watcher = Task.Run(
            async () =>
            {
                while (!stop.IsCancellationRequested && !sign())
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, CancellationToken.None);
                }

                if (stop.IsCancellationRequested)
                {
                    return;
                }

                await change();
            },
            CancellationToken.None);
        (int Code, string[] Lines) ran = Run(check);
        await stop.CancelAsync();
        await watcher;
        return ran;
    }

    // The verdict file line 1 names, read (owner-only).
    private async Task<JsonDocument> VerdictAsync(string line)
    {
        Match match = VerdictTail.Match(line);
        Assert.True(match.Success, line);
        string shown = match.Groups["path"].Value;
        string path = Path.IsPathRooted(shown) ? shown : Path.Combine(_sandbox.StateOf("lab"), "checks", "results", shown);
        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // One check run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) Run(string check)
    {
        string file = Path.Combine(_sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, check);
        (int code, string output, string error) = _sandbox.Run(["check", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
