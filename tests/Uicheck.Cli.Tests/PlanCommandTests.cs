using System.Text.Json;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck plan run` through the entry point: its arguments, the refusals with exit 2 that run nothing, --from without
// a previous run, --session refused, and a run through a fake host of the site (the real pipe; "open" and "cache"
// scripted) with its session, its result file, its CTRF report and its exit.
[Collection("console")]
public sealed class PlanCommandTests
{
    private const string Plan =
        "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"data\":{\"nbr\":\"SO1 {nonce}\"},"
        + "\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000?OrderNbr={nbr}\"},"
        + "{\"id\":\"s2\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}}],"
        + "\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"open\",\"addr\":\"/\"}]}";

    [Fact]
    public void PlanRun_MissingFile_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("plan", "run", Path.Combine(sandbox.Root, "nope.json"));

        Assert.Equal((2, "plan refused: plan file not read: FileNotFoundException\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void PlanRun_FileOverSixtyFourKilobytes_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();
        string file = WritePlan(sandbox, Plan + new string(' ', 64 * 1024));

        (int code, string output, _) = sandbox.Run("plan", "run", file);

        Assert.Equal((2, "plan refused: the plan is over 64 KB\n"), (code, output));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // A refused plan runs nothing: the state of the site is not even made.
    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"tree\",\"addr\":\"css:body\"}", "plan refused: step s1: cmd tree is not allowed (open get set act press hover tab frame dialog mark net errors find cache shot)")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"@/etc/passwd\"}", "plan refused: step s1: a field may not start with '@'")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"http://evil.example/x\"}", "plan refused: step s1: open takes a target of the plan or a site-relative path, never an absolute URL")]
    [InlineData("{\"id\":\"s7\",\"intent\":\"pick one\"}", "plan refused: step s7 is intent-only")]
    public void PlanRun_RefusedPlan_IsExitTwoAndRunsNothing(string step, string line)
    {
        using CliSandbox sandbox = new();
        string file = WritePlan(sandbox, "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"steps\":[" + step + "]}");

        (int code, string output, string error) = sandbox.Run("plan", "run", file);

        Assert.Equal((2, line + "\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Theory]
    [InlineData("--session", "x", "plan", "run")]
    [InlineData("plan", "run", "--session", "x")]
    public void PlanRun_SessionGiven_IsRefusedWithExitTwo(params string[] head)
    {
        using CliSandbox sandbox = new();
        string file = WritePlan(sandbox, Plan);

        (int code, string output, _) = sandbox.Run([.. head, file]);

        Assert.Equal((2, "plan run takes no --session: the session is plan-<id>\n"), (code, output));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void PlanRun_FromWithoutAPreviousRun_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();
        string file = WritePlan(sandbox, Plan);

        (int code, string output, _) = sandbox.Run("plan", "run", file, "--from", "s2");

        Assert.Equal((2, "plan refused: --from needs the previous run of this plan\n"), (code, output));
    }

    [Fact]
    public void PlanRun_FromAfterARunOfOtherBytes_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        string results = Directory.CreateDirectory(Path.Combine(sandbox.StateOf("lab"), "plans", "results")).FullName;
        File.WriteAllText(
            Path.Combine(results, "p1-20260101-120000000-abc123.json"),
            "{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-20260101-120000000-abc123\",\"planSha256\":\"" + new string('0', 64) + "\"}");
        string file = WritePlan(sandbox, Plan);

        (int code, string output, _) = sandbox.Run("plan", "run", file, "--from", "s2");

        Assert.Equal((2, "plan refused: --from needs the previous run of this plan\n"), (code, output));
    }

    [Fact]
    public void PlanRun_FromNamingNoStep_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();

        (int code, string output, _) = sandbox.Run("plan", "run", WritePlan(sandbox, Plan), "--from", "s9");

        Assert.Equal((2, "plan refused: --from names no step of steps\n"), (code, output));
    }

    [Fact]
    public void PlanRun_NoFile_IsAUsageError()
    {
        using CliSandbox sandbox = new();

        (int code, _, _) = sandbox.Run("plan", "run");

        Assert.Equal(2, code);
    }

    // The skill names plan run, asks and answer, so --help lists them like every other command.
    [Fact]
    public void Help_ListsPlanAsksAndAnswer()
    {
        using CliSandbox sandbox = new();

        (int code, string output, _) = sandbox.Run("--help");

        Assert.Equal(0, code);
        Assert.Matches(@"(?m)^ {2}plan\b", output);
        Assert.Matches(@"(?m)^ {2}asks\b", output);
        Assert.Matches(@"(?m)^ {2}answer\b", output);
        Assert.Matches(@"(?m)^\s+do\b", output);
    }

    // do is unchanged by the split of its parser: a plan is no browser command for a step of do.
    [Theory]
    [InlineData("plan run x.json", "bad step 1: not a browser command (open get set act press hover tab tabs frame frames dialog mark find tree net errors cache shot map)")]
    [InlineData("get 'a", "bad step 1: unbalanced quote")]
    [InlineData("get --site other x", "bad step 1: bad arguments")]
    public void Do_StepThatIsNoBrowserCommand_IsRefusedAsBefore(string step, string line)
    {
        using CliSandbox sandbox = new();

        (int code, string output, _) = sandbox.Run("do", step);

        Assert.Equal((2, line + "\n"), (code, output));
    }

    // A run through the host of the site: the session plan-<id>, the filled words, the result file, the CTRF report.
    [Fact]
    public async Task PlanRun_ThroughTheHost_RunsInItsSessionAndWritesItsFilesAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        string file = WritePlan(sandbox, Plan);
        string ctrf = Path.Combine(sandbox.Root, "report.ctrf.json");

        (int code, string output, string error) = sandbox.Run("plan", "run", file, "--ctrf", ctrf);

        Assert.Equal((0, string.Empty), (code, error));
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string result = Assert.Single(lines);
        Assert.Matches(@"^plan p1: 2/2 pass 0 fail 0 skip \d+\.\ds exit 0" + CliSandbox.ResultTailPattern("lab", "p1"), result);
        string nonce = result[^11..^5];
        Assert.Equal(["plan-p1 open SO301000?OrderNbr=SO1 " + nonce, "plan-p1 cache", "plan-p1 open /"], host.Requests);
        string path = sandbox.ResultPathOf("lab", result);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ctrf));
        }

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal("plan-p1", document.RootElement.GetProperty("session").GetString());
        using JsonDocument report = JsonDocument.Parse(await File.ReadAllBytesAsync(ctrf, TestContext.Current.CancellationToken));
        Assert.Equal(2, report.RootElement.GetProperty("results").GetProperty("summary").GetProperty("passed").GetInt32());
    }

    // --site wins over the plan's own site: the run goes to the host of that site.
    [Fact]
    public async Task PlanRun_SiteOnTheCommandLine_RunsOnThatSiteAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("other");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("other"), "other");

        (int code, string output, _) = sandbox.Run("--site", "other", "plan", "run", WritePlan(sandbox, Plan));

        Assert.Equal(0, code);
        string summary = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        Assert.Matches(CliSandbox.ResultTailPattern("other", "p1"), summary);
        Assert.True(File.Exists(sandbox.ResultPathOf("other", summary)), summary);
        Assert.Equal(3, host.Requests.Count);
    }

    // The site goes away in a step (exit 3): the rest and cleanup are skipped and never sent; the run exits 3.
    [Fact]
    public async Task PlanRun_SiteGoneInAStep_ExitsThreeAndSkipsCleanupAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        _ = host.Left.Add("SO301000?OrderNbr=SO1 abcdef");
        string plan = Plan.Replace("SO1 {nonce}", "SO1 abcdef", StringComparison.Ordinal);

        (int code, string output, _) = sandbox.Run("plan", "run", WritePlan(sandbox, plan));

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, code);
        Assert.Matches(@"^plan p1: 1/2 pass 0 fail \(s2 site\) 1 error 0 skip \d+\.\ds exit 3 result ", lines[0]);
        Assert.Equal("s2 cache error site: page left the target", lines[1][..^5]);
        Assert.Equal(2, host.Requests.Count);
    }

    // A --from resumes on the live page with the nonce of the previous run of the same bytes.
    [Fact]
    public async Task PlanRun_FromAfterARun_ResumesWithThePreviousNonceAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        string file = WritePlan(sandbox, Plan.Replace("\"cmd\":\"cache\"", "\"cmd\":\"open\",\"addr\":\"SO301000?n={nbr}\"", StringComparison.Ordinal)
            .Replace(",\"expect\":{\"stale\":\"no\"}", string.Empty, StringComparison.Ordinal));
        (int first, string firstOutput, _) = sandbox.Run("plan", "run", file);
        string nonce = firstOutput.Split('\n')[0][^11..^5];
        await Task.Delay(TimeSpan.FromMilliseconds(5), TimeProvider.System, TestContext.Current.CancellationToken);

        (int code, string output, _) = sandbox.Run("plan", "run", file, "--from", "s2");

        Assert.Equal((0, 0), (first, code));
        Assert.Matches(@"^plan p1: 1/1 pass 0 fail 0 skip \d+\.\ds exit 0 from s2 result .*-" + nonce + @"\.json\n$", output);
        Assert.Equal("plan-p1 open SO301000?n=SO1 " + nonce, host.Requests[^2]);
        string path = sandbox.ResultPathOf("lab", output.TrimEnd('\n'));
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Matches("^r-\\d{8}-\\d{9}-" + nonce + "$", document.RootElement.GetProperty("resumedFrom").GetString());
        Assert.Equal("s2", document.RootElement.GetProperty("from").GetString());
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
    }

    private static string WritePlan(CliSandbox sandbox, string json)
    {
        string file = Path.Combine(sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, json);
        return file;
    }
}
