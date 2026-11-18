using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Uicheck.Core.Output;
using Xunit;
using ScriptedHost = Uicheck.Cli.Tests.FakeHost;

namespace Uicheck.Host.Tests;

// `uicheck plan run` stopped by a signal (issue #151): the built uicheck runs as a child process against the scripted host of
// the CLI tests in this process. Its step s2 is a read with within_s that never matches (the cache stays stale), so the run
// waits in it; once s2 has asked twice, the test signals the child. The run is interrupted, not ended: s2 is an error
// "stopped", the rest and the cleanup are skipped and never sent, the warning "interrupted" is there, the result file is
// written, and the exit is the run's (4). A signal the child ignores (a test run under nohup, or in the background of a
// shell) skips its row.
[SupportedOSPlatform("linux")]
public sealed class PlanRunSignalTests(ITestOutputHelper output)
{
    private const string Plan =
        "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],"
        + "\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"},"
        + "{\"id\":\"s2\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\",\"within_s\":30}},"
        + "{\"id\":\"s3\",\"cmd\":\"open\",\"addr\":\"/\"}],"
        + "\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"open\",\"addr\":\"/\"}]}";

    private const string Stale = "build=p\"8\" page=p\"7\" stale=yes from_cache=yes transfer=0 delivery=cache";

    private const string Summary =
        @"^plan p1: 1/3 pass 0 fail( \(s2 stopped\))? 1 error 1 skip \d+\.\ds exit 4 1 warn result \S*p1-\d{8}-\d{9}-[a-z0-9]{6}\.json$";

    [Theory]
    [InlineData("TERM", 15)]
    [InlineData("INT", 2)]
    [InlineData("HUP", 1)]
    [InlineData("QUIT", 3)]
    public async Task PlanRun_SignalInAWaitingStep_InterruptsTheRunAndWritesItsResultAsync(string signal, int number)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "signals of a Linux process");
        await AssertInterruptedAsync([signal], [number]);
    }

    // A second signal right after the first (from one shell, kill is a builtin) only cancels again: it never cuts the write
    // of the result file.
    [Theory]
    [InlineData("TERM", 15, "TERM", 15)]
    [InlineData("TERM", 15, "QUIT", 3)]
    public async Task PlanRun_SecondSignalRightAfterTheFirst_KeepsTheResultFileAsync(
        string first, int firstNumber, string second, int secondNumber)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "signals of a Linux process");
        await AssertInterruptedAsync([first, second], [firstNumber, secondNumber]);
    }

    private async Task AssertInterruptedAsync(string[] signals, int[] numbers)
    {
        using TempState root = new();
        root.Create();
        string state = Path.Combine(root.Path, "lab");
        _ = Directory.CreateDirectory(state, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string file = Path.Combine(root.Path, "plan.json");
        await File.WriteAllTextAsync(file, Plan, TestContext.Current.CancellationToken);
        await using ScriptedHost host = await ScriptedHost.StartAsync(state, "lab");
        host.Caches["SO301000"] = new Answer(Stale, ExitCode.Ok);
        string? ignored = null;

        UicheckRun.Answered answered = await UicheckRun.RunAsync(
            state,
            Path.Combine(root.Path, "config"),
            root.Path,
            ["plan", "run", file],
            async (pid, exited) => ignored = await SignalWhenWaitingAsync(host, pid, signals, numbers, exited),
            output,
            "plan run, SIG" + string.Join(" then SIG", signals));

        Assert.SkipWhen(ignored is not null, "the child ignores SIG" + ignored + " (inherited from the test process)");
        Assert.True(answered.Code is (int)ExitCode.Timeout && answered.Error.Length is 0, answered.Describe());
        string summary = answered.Output.Split('\n').FirstOrDefault(line => line.StartsWith("plan p1: ", StringComparison.Ordinal)) ?? string.Empty;
        Assert.Matches(Summary, summary);
        string results = Path.Combine(state, "plans", "results");
        Assert.True(Directory.Exists(results), "no result file:\n" + answered.Describe());
        string path = Assert.Single(Directory.GetFiles(results));
        Assert.EndsWith(Path.GetFileName(path), summary, StringComparison.Ordinal);
        await AssertResultAsync(path);

        // Nothing after the signal reached the host: s3 and the cleanup were never sent.
        Assert.DoesNotContain(host.Requests, request => request is "plan-p1 open /");
    }

    // The result file: the run's exit, the warning "interrupted", s2 the interrupted step, the rest skipped.
    private static async Task AssertResultAsync(string path)
    {
        using JsonDocument result = JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        JsonElement root = result.RootElement;
        Assert.Equal(4, root.GetProperty("exit").GetInt32());
        Assert.Equal(["interrupted"], root.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()!), StringComparer.Ordinal);
        Assert.Equal(
            ["s1 pass -", "s2 error stopped", "s3 skipped stopped", "c1 skipped stopped"],
            root.GetProperty("steps").EnumerateArray().Select(step => Line(step)),
            StringComparer.Ordinal);
    }

    // Waits until s2 has asked twice, then signals the child; the name of a signal the child ignores instead (the child is
    // killed then, and the row skipped).
    private static async Task<string?> SignalWhenWaitingAsync(
        ScriptedHost host, int pid, string[] signals, int[] numbers, CancellationToken exited)
    {
        while (!exited.IsCancellationRequested && !host.Requests.Where(request => request is "plan-p1 cache").Skip(1).Any())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        if (exited.IsCancellationRequested)
        {
            return null;
        }

        string? ignored = IgnoredSignal(pid, signals, numbers);
        string script = ignored is null
            ? string.Join("; ", signals.Select(signal => "kill -" + signal + " \"$1\""))
            : "kill -KILL \"$1\"";
        ChildRun.Result kill = await ChildRun.RunAsync(
            "/bin/sh",
            ["-c", script, "sh", pid.ToString(CultureInfo.InvariantCulture)],
            Path.GetTempPath(),
            new Dictionary<string, string?>(StringComparer.Ordinal),
            TimeSpan.FromSeconds(10));
        Assert.True(kill.Code is 0, script + ": " + kill.Output);
        return ignored;
    }

    // The first of the signals the child ignores (the SigIgn mask of its status in /proc), or null.
    private static string? IgnoredSignal(int pid, string[] signals, int[] numbers)
    {
        string mask = File.ReadAllLines("/proc/" + pid.ToString(CultureInfo.InvariantCulture) + "/status")
            .Single(line => line.StartsWith("SigIgn:", StringComparison.Ordinal))["SigIgn:".Length..].Trim();
        ulong ignored = ulong.Parse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        for (int index = 0; index < numbers.Length; index++)
        {
            if ((ignored & (1UL << (numbers[index] - 1))) is not 0)
            {
                return signals[index];
            }
        }

        return null;
    }

    // "<id> <status> <why>" of a step of the result file ("-" for no why).
    private static string Line(JsonElement step)
    {
        string why = step.TryGetProperty("why", out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString()! : "-";
        return step.GetProperty("id").GetString() + " " + step.GetProperty("status").GetString() + " " + why;
    }
}
