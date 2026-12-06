using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck check run` end to end: the entry point in this process against a real host of the site lab with the acuui
// layer (the real pipe, the real commands, a headless Chromium) on the SO301000 page of the fixture, signed in, as the
// plan run flow tests run. One attempt: a pass is unverified single-route (or no-before under the cap), a miss is
// unverified untriaged with the plan's own non-pass lines; the verdict file; the session of the attempt stopped.
[Collection("console")]
public sealed partial class CheckRunFlowTests : IAsyncLifetime
{
    private const string Claim = "Zq9claim the order shows Open";
    private const string PremiseText = "Zq9premise the fixture seeds Open";
    private const string PlanHead = "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],";
    private const string OpenStep = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    // Three steps that pass on the fixture; s2 rests on the premise p1.
    private const string GreenPlan = PlanHead + "\"id\":\"so-green-plan\",\"steps\":[" + OpenStep + ","
        + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"premise\":\"p1\"},"
        + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.OrderTotal\",\"expect\":{\"num\":12480,\"tol\":0}}]}";

    // A value miss at s2 (the fixture shows Open); a plain plan, so plan run takes the same bytes.
    private const string MissPlan = PlanHead + "\"id\":\"so-miss-plan\",\"steps\":[" + OpenStep + ","
        + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"On Hold\",\"within_s\":1},\"src\":\"seeded defect\"}]}";

    // A write (set, then the act save) and a read of its address after it, with no read of it before: the no-before cap.
    private const string SavePlan = PlanHead + "\"id\":\"so-save-plan\",\"data\":{\"desc\":\"lab {nonce}\"},\"steps\":[" + OpenStep + ","
        + "{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"{desc}\"},"
        + "{\"id\":\"s3\",\"cmd\":\"act\",\"addr\":\"save\"},"
        + "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"Order.Description\",\"expect\":{\"value\":\"{desc}\"}}]}";

    // A plan that fails at its first step: a field the page does not have.
    private const string FirstStepPlan = PlanHead + "\"id\":\"so-first-plan\",\"steps\":["
        + "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"Order.NoSuchField\",\"expect\":{\"value\":\"x\"}}]}";

    // Two second routes: a field route that agrees, and a net route on a path no response of the page has (both run).
    private const string Routes = ",\"verify\":["
        + "{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}]},"
        + "{\"for\":\"s3\",\"kind\":\"net\",\"steps\":[{\"id\":\"v2\",\"cmd\":\"net\",\"glob\":\"*SO301000*\",\"path\":\"status\",\"expect\":{\"value\":\"x\"}}]}]";

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    private SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    // A pass without a second route is unverified single-route, exit 1; never verified-pass. With routes defined they
    // run: the net route of Routes reads a path no response of the page has, so the pass is unverified route-miss,
    // next=revise, exit 1; still never verified-pass.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckRun_GreenCheck_IsUnverifiedSingleRouteExitOne(bool withRoutes)
    {
        (int code, string[] lines, _) = Run(Check("so-green", GreenPlan, withRoutes ? Routes : string.Empty));

        Assert.Equal(1, code);
        if (withRoutes)
        {
            Assert.Matches(@"^check so-green: unverified (\S+ \S+ )?reason=route-miss attempts=1 next=revise verdict \S+$", lines[0]);
        }
        else
        {
            Assert.Matches(LineOne("so-green", "unverified reason=single-route"), Assert.Single(lines));
        }

        Assert.DoesNotContain("verified-pass", lines[0], StringComparison.Ordinal);
    }

    // The before-read rule: a pass under the cap is unverified no-before.
    [Fact]
    public void CheckRun_GreenCheckUnderTheCap_IsUnverifiedNoBeforeExitOne()
    {
        (int code, string[] lines, _) = Run(Check("so-save", SavePlan));

        Assert.Equal(1, code);
        Assert.Matches(LineOne("so-save", "unverified reason=no-before"), Assert.Single(lines));
    }

    // A press is a write for the before-read rule: a read after it with no read before it caps the pass at no-before;
    // marked "effect": "read" it is no write and the pass is unverified single-route.
    [Theory]
    [InlineData("", "unverified reason=no-before")]
    [InlineData(",\"effect\":\"read\"", "unverified reason=single-route")]
    public void CheckRun_PressThenARead_IsCappedUnlessThePressIsMarkedRead(string effect, string middle)
    {
        string plan = PlanHead + "\"id\":\"so-press-plan\",\"steps\":[" + OpenStep + ","
            + "{\"id\":\"s2\",\"cmd\":\"press\",\"value\":\"Tab\",\"addr\":\"Order.Description\"" + effect + "},"
            + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}]}";

        (int code, string[] lines, _) = Run(Check("so-press", plan));

        Assert.Equal(1, code);
        Assert.Matches(LineOne("so-press", middle), Assert.Single(lines));
    }

    // The before-read rule keys a read by its tab: on the frames lab, a differing read of css:#who in t1, then a new
    // tab (a write) and a read of css:#who there. Both pass, and the read in t1 is no before-read of the one in the new
    // tab: the pass is capped at no-before.
    [Fact]
    public void CheckRun_ADifferingReadInAnotherTab_IsNoBeforeRead()
    {
        const string plan = PlanHead + "\"id\":\"frames-tab-plan\",\"steps\":["
            + "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"" + FixtureServer.FramesPath + "\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"not\":\"doc x\"}},"
            + "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"" + FixtureServer.FramesPath + "\"},"
            + "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"top\"}}]}";

        (int code, string[] lines, _) = Run(Check("frames-tab", plan));

        Assert.Equal(1, code);
        Assert.Matches(LineOne("frames-tab", "unverified reason=no-before"), Assert.Single(lines));
    }

    // A value miss, the same in the triage rerun, on a step with no premise: verified-mismatch, next=human, attempts=2,
    // no reason=. Line 1 names the step and its kind, then the non-pass lines of the last attempt exactly as plan run
    // prints them for the same plan.
    [Fact]
    public void CheckRun_ValueMiss_IsAVerifiedMismatchWithThePlansNonPassLines()
    {
        (int code, string[] lines, _) = Run(Check("so-miss", MissPlan));
        (int planCode, string[] planLines) = RunPlan(MissPlan);

        Assert.Equal(1, code);
        Assert.Equal(1, planCode);
        Assert.Matches(@"^check so-miss: verified-mismatch s2 value attempts=2 next=human verdict \S+$", lines[0]);
        string[] untimed = [.. lines[1..].Select(line => Untimed(line))];
        Assert.Equal(["s2 get Order.Status fail value: want \"On Hold\" got p\"Open\""], untimed, StringComparer.Ordinal);
        Assert.Equal(planLines[1..].Select(line => Untimed(line)), untimed, StringComparer.Ordinal);
    }

    // Line 1 stays within 200 characters with an id of 48; the claim and the premise text never reach the stdout.
    [Fact]
    public void CheckRun_LongestId_KeepsLineOneWithinTwoHundredAndNoClaimOnStdout()
    {
        string id = "so-" + new string('a', 45);
        Assert.Equal(48, id.Length);

        (int code, string[] lines, _) = Run(Check(id, MissPlan));

        Assert.Equal(1, code);
        Assert.InRange(lines[0].Length, 1, 200);
        Assert.StartsWith("check " + id + ": verified-mismatch ", lines[0], StringComparison.Ordinal);
        Assert.Contains(" attempts=2 next=human verdict ", lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain(" reason=", lines[0], StringComparison.Ordinal);
        Assert.All(lines, line => Assert.DoesNotContain("Zq9", line, StringComparison.Ordinal));
        Assert.True(File.Exists(VerdictPathOf(lines[0])), lines[0]);
    }

    // Page text keeps its p"..." quoting in the stdout and in the verdict file.
    [Fact]
    public async Task CheckRun_ValueMiss_KeepsThePageTextQuotedInStdoutAndVerdictAsync()
    {
        (_, string[] lines, _) = Run(Check("so-miss", MissPlan));

        Assert.Contains("got p\"Open\"", lines[1], StringComparison.Ordinal);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement[] s2 = StepsOf(verdict, "s2");
        Assert.Equal([1, 2], s2.Select(step => step.GetProperty("attempt").GetInt32()));
        Assert.All(s2, step =>
        {
            Assert.StartsWith("p\"Open\"", step.GetProperty("got").GetString(), StringComparison.Ordinal);
            Assert.Contains("On Hold", step.GetProperty("want").GetString(), StringComparison.Ordinal);
            Assert.Equal(("fail", "value"), (step.GetProperty("status").GetString(), step.GetProperty("why").GetString()));
        });
        Assert.Equal(("verified-mismatch", null, "human"), Words(verdict));
        Assert.StartsWith("p\"Open\"", verdict.RootElement.GetProperty("mismatch").GetProperty("got").GetString(), StringComparison.Ordinal);
    }

    // The verdict file of a green check with two routes: where it is, its mode and size, and what it holds.
    [Fact]
    public async Task CheckRun_GreenCheck_WritesTheVerdictFileAsync()
    {
        (_, string[] lines, string checkFile) = Run(Check("so-green", GreenPlan, Routes));

        string path = VerdictPathOf(lines[0]);
        Assert.Equal(Path.Combine(_sandbox.StateOf("lab"), "checks", "results"), Path.GetDirectoryName(path));
        Assert.StartsWith("so-green-", Path.GetFileName(path), StringComparison.Ordinal);
        Assert.EndsWith(".json", path, StringComparison.Ordinal);
        Assert.InRange(new FileInfo(path).Length, 1, 64 * 1024);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement root = verdict.RootElement;
        Assert.Equal("uicheck-verdict/1", root.GetProperty("contract").GetString());
        Assert.Equal(Sha256Of(checkFile), root.GetProperty("checkSha256").GetString());
        Assert.Equal(Claim, root.GetProperty("claim").GetString());
        JsonElement premise = Assert.Single(root.GetProperty("premises").EnumerateArray());
        Assert.Equal(
            ("p1", PremiseText, "data", "fixture truth"),
            (premise.GetProperty("id").GetString(), premise.GetProperty("text").GetString(), premise.GetProperty("basis").GetString(), premise.GetProperty("src").GetString()));
        // The routes run: the field route agrees, the net route has nothing to read.
        Assert.Equal(("unverified", "route-miss", "revise"), Words(verdict));
        Assert.Equal(JsonValueKind.Array, root.GetProperty("flags").ValueKind);
        Assert.Empty(root.GetProperty("flags").EnumerateArray());

        JsonElement attempt = Assert.Single(root.GetProperty("attempts").EnumerateArray());
        string result = attempt.GetProperty("result").GetString()!;
        Assert.True(File.Exists(result), result);
        Assert.Equal(Path.Combine(_sandbox.StateOf("lab"), "plans", "results"), Path.GetDirectoryName(result));
        Assert.Equal(Sha256Of(result), attempt.GetProperty("resultSha256").GetString());

        string[] routes = [.. root.GetProperty("routes").EnumerateArray().Select(route => route.GetProperty("for").GetString() + " " + route.GetProperty("kind").GetString())];
        Assert.Equal(["s2 field", "s3 net"], routes, StringComparer.Ordinal);
        Assert.All(root.GetProperty("routes").EnumerateArray(), route => Assert.True(route.GetProperty("ran").GetBoolean()));
        Assert.Equal(["agree", "miss"], root.GetProperty("routes").EnumerateArray().Select(route => route.GetProperty("note").GetString()), StringComparer.Ordinal);

        Assert.Equal(("p1", "data"), (StepOf(verdict, "s2").GetProperty("premise").GetString(), StepOf(verdict, "s2").GetProperty("basis").GetString()));

        // Per judged step want and got, on a pass as on a miss: the got is the tool's answer, page text quoted; the
        // want is what the step expected.
        foreach (string judged in (string[])["s2", "s3"])
        {
            JsonElement step = StepOf(verdict, judged);
            Assert.Equal("pass", step.GetProperty("status").GetString());
            Assert.StartsWith("p\"", step.GetProperty("got").GetString(), StringComparison.Ordinal);
            Assert.True(step.GetProperty("want").ValueKind is JsonValueKind.String, judged + " has no want: " + step.GetRawText());
        }
    }

    // The session of the attempt is stopped, after a pass, a value miss and a failure at the first step; the host and a
    // session opened before the check stay alive and usable.
    [Theory]
    [InlineData("green")]
    [InlineData("miss")]
    [InlineData("first")]
    public async Task CheckRun_AfterTheAttempt_TheSessionCountIsBackToItsStartAsync(string kind)
    {
        HostReply opened = await Lab.AskAsync("other", "open", "SO301000");
        Assert.True(opened.Code is 0, opened.Line);
        int before = await Lab.SessionsAsync();
        (string plan, string firstLine) = kind switch
        {
            "green" => (GreenPlan, "check so-" + kind + ": unverified reason=single-route "),
            "miss" => (MissPlan, "check so-" + kind + ": verified-mismatch s2 value attempts=2 next=human "),
            _ => (FirstStepPlan, "check so-" + kind + ": blocked s1 miss reason=miss attempts=1 next=human "),
        };

        (_, string[] lines, _) = Run(Check("so-" + kind, plan));

        Assert.StartsWith(firstLine, lines[0], StringComparison.Ordinal);
        Assert.Equal(before, await Lab.SessionsAsync());
        HostReply read = await Lab.AskAsync("other", "get", "Order.Status");
        Assert.Equal(0, read.Code);
        Assert.Contains("p\"Open\"", read.Line, StringComparison.Ordinal);
        Assert.True(Lab.HostRuns);
    }

    // A refused check runs nothing: no request reaches the fixture, no session is made, no verdict file is written.
    [Fact]
    public async Task CheckRun_RefusedCheck_RunsNothingAndWritesNoVerdictAsync()
    {
        int requests = Lab.Requests;
        int sessions = await Lab.SessionsAsync();
        string plan = GreenPlan.Replace("\"premise\":\"p1\"", "\"premise\":\"p9\"", StringComparison.Ordinal);

        (int code, string[] lines, _) = Run(Check("so-refused", plan));

        Assert.Equal(2, code);
        Assert.Equal("check refused: step s2: premise p9 names no premise of the check", Assert.Single(lines));
        Assert.Equal(requests, Lab.Requests);
        Assert.Equal(sessions, await Lab.SessionsAsync());
        Assert.False(Directory.Exists(Path.Combine(_sandbox.StateOf("lab"), "checks")));
    }

    [GeneratedRegex(@" \d+\.\ds$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex TimeTail { get; }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex VerdictTail { get; }

    // A check document of the site lab with the claim and the premise p1 around the plan.
    private static string Check(string id, string plan, string more = "")
    {
        return "{\"contract\":\"uicheck-check/1\",\"id\":\"" + id + "\",\"claim\":\"" + Claim + "\","
            + "\"premises\":[{\"id\":\"p1\",\"text\":\"" + PremiseText + "\",\"basis\":\"data\",\"src\":\"fixture truth\"}],"
            + "\"plan\":" + plan + more + "}";
    }

    // Line 1 of a check run: check <id>: <middle> attempts=1 next=human verdict <path>.
    private static string LineOne(string id, string middle) =>
        "^check " + Regex.Escape(id) + ": " + Regex.Escape(middle) + @" attempts=1 next=human verdict \S+$";

    private static string Untimed(string line) => TimeTail.Replace(line, string.Empty);

    private static string Sha256Of(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static (string Verdict, string? Reason, string Next) Words(JsonDocument verdict) =>
        (verdict.RootElement.GetProperty("verdict").GetString()!, verdict.RootElement.GetProperty("reason").GetString(), verdict.RootElement.GetProperty("next").GetString()!);

    private static JsonElement StepOf(JsonDocument verdict, string id) =>
        Assert.Single(verdict.RootElement.GetProperty("steps").EnumerateArray(), step => step.GetProperty("id").GetString() == id);

    // The records of a step in the verdict file, one per attempt that ran it.
    private static JsonElement[] StepsOf(JsonDocument verdict, string id) =>
        [.. verdict.RootElement.GetProperty("steps").EnumerateArray().Where(step => step.GetProperty("id").GetString() == id)];

    // The verdict file line 1 names: its full path, or its file name alone under <state>/<site>/checks/results.
    private string VerdictPathOf(string line)
    {
        Match match = VerdictTail.Match(line);
        Assert.True(match.Success, line);
        string shown = match.Groups["path"].Value;
        return Path.IsPathRooted(shown) ? shown : Path.Combine(_sandbox.StateOf("lab"), "checks", "results", shown);
    }

    private async Task<JsonDocument> VerdictAsync(string line)
    {
        string path = VerdictPathOf(line);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // One check run of the site lab; nothing goes to stderr. The lines, and the check file.
    private (int Code, string[] Lines, string File) Run(string check)
    {
        string file = Path.Combine(_sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, check);
        (int code, string output, string error) = _sandbox.Run(["check", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries), file);
    }

    // One plan run of the same site, for the lines plan run prints.
    private (int Code, string[] Lines) RunPlan(string plan)
    {
        string file = Path.Combine(_sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, plan);
        (int code, string output, string error) = _sandbox.Run(["plan", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
