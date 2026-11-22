using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Cli.Tests;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Cli.Fault.Tests;

// `uicheck check run`, `plan run` and `open` end to end on a stalled open of the fixture (docs/cases/0003-feedback-loop,
// sections 2.1 and 2.3, slices S1 and S4), against a real host of the site lab with the acuui layer, signed in, as
// CheckRunFaultFlowTests of Uicheck.Cli.Tests: each row waits out the navigation timeout of 30 s of the open once per
// attempt, so they live in this large project. A stall for one attempt and for all, and the stalled page outside a
// check. The stall is turned off between two attempts only on a sign that leaves seconds of room (a result file
// written, then the backoff), never on a short race.
public sealed partial class CheckRunStallFlowTests : IAsyncLifetime
{
    private const string Claim = "Zq9claim the fixture answers";
    private const string OpenSo = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string ReadOpen = "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";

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

    // /__stall answers after two minutes in attempt 1 (the open times out); it answers at once from the moment attempt
    // 1's result file is written (the backoff of 5 s is the room). Attempt 2 passes; every session is ended.
    [Fact]
    public async Task Stall_ForOneAttempt_TheSecondPassesAndEverySessionIsEndedAsync()
    {
        int before = await Lab.SessionsAsync();
        Lab.Fixture.StallDelay = TimeSpan.FromMinutes(2);
        string plan = Plan("stall-one-plan", "\"/__stall\",\"SO301000\"", Stall("s1") + "," + OpenSo.Replace("s1", "s2", StringComparison.Ordinal) + "," + ReadOpen);

        (int code, string[] lines) = await RunWhileAsync(
            Check("so-stall1", plan, Limits(2, 5)), () => ResultCount() >= 1, async () => await SetStallAsync(TimeSpan.Zero));

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-stall1: unverified reason=single-route attempts=2 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement[] attempts = Attempts(verdict);
        Assert.Equal(("check-so-stall1-1", "check-so-stall1-2"), (attempts[0].GetProperty("session").GetString(), attempts[1].GetProperty("session").GetString()));
        Assert.InRange(attempts[1].GetProperty("waitMs").GetInt64(), 5000, 6000);
        Assert.Equal(2, Lab.Fixture.RequestedPaths.Count(path => path is "/__stall"));
        Assert.Equal(before, await Lab.SessionsAsync());

        // A navigation that timed out is site-timeout (section 2.1, slice S1).
        Assert.Equal("site-timeout", attempts[0].GetProperty("reason").GetString());
    }

    // Stalled in every attempt: unverified site-down, next=wait, exit 4; every session is ended.
    [Fact]
    public async Task Stall_ForAllAttempts_IsSiteDownExitFourAsync()
    {
        int before = await Lab.SessionsAsync();
        Lab.Fixture.StallDelay = TimeSpan.FromMinutes(2);
        string plan = Plan("stall-all-plan", "\"/__stall\"", Stall("s1"));

        (int code, string[] lines) = Run(Check("so-stall2", plan, Limits(2, 1)));

        Assert.Equal(4, code);
        Assert.StartsWith("check so-stall2: unverified ", lines[0], StringComparison.Ordinal);
        Assert.Contains(" attempts=2 next=wait verdict ", lines[0], StringComparison.Ordinal);
        Assert.Equal(before, await Lab.SessionsAsync());

        // A site that kept timing out is site-down (sections 2.1 and 2.3).
        Assert.Contains(" reason=site-down attempts=2 ", lines[0], StringComparison.Ordinal);
    }

    // ---- the same fault outside a check (S1, D5) ----

    // A plain open of a page that does not come in its 30 s: site timeout of the origin alone, exit 4.
    [Fact]
    public void PlainOpen_OfAStalledPage_IsSiteTimeoutExitFour()
    {
        Lab.Fixture.StallDelay = TimeSpan.FromMinutes(2);

        (int code, string output, string error) = _sandbox.Run(["--site", "lab", "--session", "plain-stall", "open", "/__stall"]);

        Assert.Equal((4, string.Empty), (code, error));
        Assert.Equal("site timeout: " + Lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority), output.Trim());
    }

    // A plan run whose open stalls: exit 4, the step's why site-timeout in its line and its result file.
    [Fact]
    public async Task PlanRun_OfAStalledPage_IsWhySiteTimeoutAsync()
    {
        Lab.Fixture.StallDelay = TimeSpan.FromMinutes(2);
        string file = Path.Combine(_sandbox.Root, "plan-stall.json");
        await File.WriteAllTextAsync(file, Plan("stall-plan", "\"/__stall\"", Stall("s1")), TestContext.Current.CancellationToken);

        (int code, string output, string error) = _sandbox.Run(["plan", "run", file]);

        Assert.Equal((4, string.Empty), (code, error));
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(lines[1..], line => line.StartsWith("s1 open /__stall ", StringComparison.Ordinal) && line.Contains(" site-timeout", StringComparison.Ordinal));
        string result = Assert.Single(Directory.GetFiles(Results, "*.json"));
        using JsonDocument run = JsonDocument.Parse(await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal("site-timeout", run.RootElement.GetProperty("steps")[0].GetProperty("why").GetString());
    }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VerdictTail { get; }

    private static string Stall(string id) => "{\"id\":\"" + id + "\",\"cmd\":\"open\",\"addr\":\"/__stall\"}";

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

    private Task SetStallAsync(TimeSpan delay)
    {
        Lab.Fixture.StallDelay = delay;
        return Task.CompletedTask;
    }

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
