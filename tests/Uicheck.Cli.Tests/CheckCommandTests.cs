using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck check run` through the entry point (docs/cases/0003-feedback-loop, sections 2.2, 2.3, slice S3): its usage
// errors and every refusal of the check file answer exit 2 with one "check refused: " line and run nothing (the state
// of the site is not even made).
[Collection("console")]
public sealed class CheckCommandTests
{
    private const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string Read = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";
    private const string RouteRead = "{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";
    private const string Premise = "{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"code\",\"src\":\"\"}";

    // One document per refusal of the reader and of the validator.
    public static TheoryData<string> RefusedChecks { get; } =
    [
        Doc() + new string(' ', 64 * 1024),
        "{\"contract\":\"uicheck-check/1\",",
        "[]",
        Doc().Replace("uicheck-check/1", "uicheck-check/2", StringComparison.Ordinal),
        Doc("\"foo\":1"),
        Doc("\"claim\":\"again\""),
        Doc("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"code\",\"note\":\"x\"}]"),
        Doc("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"text\":\"u\",\"basis\":\"code\"}]"),
        Doc("\"limits\":{\"retries\":1}"),
        Doc("\"limits\":{\"attempts\":1,\"attempts\":2}"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"net\",\"note\":1,\"steps\":[" + RouteRead + "]}]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"net\",\"kind\":\"net\",\"steps\":[" + RouteRead + "]}]"),
        Doc(id: "\"Bad_Id\""),
        Doc(claim: null),
        Doc(claim: "\"" + new string('c', 201) + "\""),
        Doc("\"premises\":[{\"id\":\"p1\",\"text\":\"" + new string('t', 201) + "\",\"basis\":\"code\"}]"),
        Doc("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"code\",\"src\":\"" + new string('s', 161) + "\"}]"),
        Doc("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"hunch\"}]"),
        Doc("\"limits\":{\"attempts\":0}"),
        Doc("\"limits\":{\"attempts\":4}"),
        Doc("\"limits\":{\"backoff_s\":0}"),
        Doc("\"limits\":{\"backoff_s\":61}"),
        Doc("\"before\":\"all\""),
        Doc("\"rerun\":\"always\""),
        Doc(plan: string.Empty),
        Doc(plan: Plan("{\"id\":\"s1\",\"cmd\":\"tree\",\"addr\":\"css:body\"}")),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"dom\",\"steps\":[" + RouteRead + "]}]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"net\",\"steps\":[]}]"),
        Doc("\"premises\":[" + Premise + "]", Plan(Open + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"premise\":\"p9\"}")),
        Doc("\"verify\":[{\"for\":\"s9\",\"kind\":\"net\",\"steps\":[" + RouteRead + "]}]"),
        Doc("\"verify\":[{\"for\":\"s1\",\"kind\":\"net\",\"steps\":[" + RouteRead + "]}]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"act\",\"addr\":\"save\"}]}]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"x\"}]}]"),
        Doc(plan: Plan(Open + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"effect\":\"read\"}")),
        Doc(plan: Plan(Open + ",{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"save\",\"effect\":\"write\"}")),
        Doc("\"premises\":[" + Premise + "," + Premise + "]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"net\",\"steps\":[" + RouteRead + "]},{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[" + RouteRead + "]}]"),
        Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[" + RouteRead.Replace("v1", "s2", StringComparison.Ordinal) + "]}]"),
    ];

    [Theory]
    [MemberData(nameof(RefusedChecks))]
    public void CheckRun_RefusedCheck_IsExitTwoWithOneLineAndRunsNothing(string json)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("check", "run", Write(sandbox, json));

        Assert.Equal((2, string.Empty), (code, error));
        string line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith("check refused: ", line, StringComparison.Ordinal);
        Assert.EndsWith("\n", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Check_WithoutRun_IsAUsageError()
    {
        using CliSandbox sandbox = new();

        (int code, _, _) = sandbox.Run("check");

        Assert.Equal(2, code);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void CheckRun_WithoutAFile_IsAUsageError()
    {
        using CliSandbox sandbox = new();

        (int code, _, _) = sandbox.Run("check", "run");

        Assert.Equal(2, code);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void CheckRun_MissingFile_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("check", "run", Path.Combine(sandbox.Root, "nope.json"));

        Assert.Equal((2, string.Empty), (code, error));
        Assert.StartsWith("check refused: ", Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // Spec silent; pinned: the session of an attempt is check-<id>-<n> (section 2.3), so a --session of the caller is
    // refused like plan run's.
    [Theory]
    [InlineData("--session", "x", "check", "run")]
    [InlineData("check", "run", "--session", "x")]
    public void CheckRun_SessionGiven_IsRefusedWithExitTwo(params string[] head)
    {
        using CliSandbox sandbox = new();

        (int code, _, _) = sandbox.Run([.. head, Write(sandbox, Doc())]);

        Assert.Equal(2, code);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // Review 2, finding 2: a verify route that compares no answer of the fact (no expectation, or errors or cache alone)
    // is refused with its line, exit 2, and nothing runs, so a green plan can never read verified-pass on it.
    [Theory]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"X\"}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"errors\",\"expect\":{\"console\":0}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}}")]
    // Review 3, route residual: an expectation every answer meets compares nothing either.
    [InlineData("{\"id\":\"v1\",\"cmd\":\"find\",\"value\":\"Open\",\"expect\":{\"min\":0}}")]
    [InlineData("{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Lines\",\"expect\":{\"min_rows\":0}}")]
    public void CheckRun_ARouteThatComparesNothing_IsRefusedExitTwoAndRunsNothing(string step)
    {
        using CliSandbox sandbox = new();
        string json = Doc("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[" + step + "]}]");

        (int code, string output, string error) = sandbox.Run("check", "run", Write(sandbox, json));

        Assert.Equal((2, "check refused: verify 1: no step compares an answer of the fact (errors and cache do not count)\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // Plain plan run is unchanged: premise and effect on a step are unknown keys there (this row passes on the base
    // commit too).
    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"premise\":\"p1\"}", "plan refused: step s1: unknown key premise")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"save\",\"effect\":\"read\"}", "plan refused: step s1: unknown key effect")]
    public void PlanRun_StepWithPremiseOrEffect_IsStillRefusedAsAnUnknownKey(string step, string line)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("plan", "run", Write(sandbox, Plan(step)));

        Assert.Equal((2, line + "\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    private static string Plan(string steps) =>
        "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"steps\":[" + steps + "]}";

    // A check document; an empty plan leaves the key plan out, a null id or claim leaves its key out.
    private static string Doc(string more = "", string? plan = null, string? id = "\"c1\"", string? claim = "\"a claim\"")
    {
        List<string> parts = ["\"contract\":\"uicheck-check/1\""];
        if (id is not null)
        {
            parts.Add("\"id\":" + id);
        }

        if (claim is not null)
        {
            parts.Add("\"claim\":" + claim);
        }

        if (more.Length > 0)
        {
            parts.Add(more);
        }

        if (plan is not { Length: 0 })
        {
            parts.Add("\"plan\":" + (plan ?? Plan(Open + "," + Read)));
        }

        return "{" + string.Join(',', parts) + "}";
    }

    private static string Write(CliSandbox sandbox, string json)
    {
        string file = Path.Combine(sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, json);
        return file;
    }
}
