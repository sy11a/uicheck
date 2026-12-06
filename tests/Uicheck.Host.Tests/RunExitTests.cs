using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Uicheck.Browser.Tests;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// The end-to-end test of `uicheck run`: the journal of the 7-step lab check through the host, `uicheck park`, the
// accept of the operator, then `uicheck run --screens SO301000` through the REAL executable (dotnet uicheck.dll) on a
// parkDir made from the shipped template with the Uicheck.Testing package just packed and one restore (RunExitScene).
// The stale check of the run talks to the host of the lab (this process). Four runs: healthy (a pending file that does
// not compile stays out), a stale shell (refused before a build), a broken save (a FAIL with its trace), and a SIGTERM
// while a parked test waits (the stopped line, nothing left running, the transient folders gone). Only three of them
// build. The children run inside the slot of the outer `dotnet test`; none takes a slot of its own. It starts
// processes, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed partial class RunExitTests(LoggedInAcuuiLab fixture, ITestOutputHelper output) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Screen = RunExitScene.Screen;

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("^1 tests: 1 passed 0 failed 0 skipped screens=1 fresh=yes [0-9]+s: PASS SO301000 LabCheck [0-9]+\\.[0-9]s$", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex HealthyLine { get; }

    [GeneratedRegex("^1 tests: [01] passed [01] failed 0 skipped screens=1 fresh=yes [0-9]+s: (?:PASS|FAIL) SO301000 LabCheck [0-9]", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex OneResultLine { get; }

    [GeneratedRegex("^1 tests: 0 passed 1 failed 0 skipped screens=1 fresh=yes [0-9]+s: FAIL SO301000 LabCheck [0-9]+\\.[0-9]s p\"[^\\n]*\" trace=(?<trace>[^ ]+)$", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex BrokenLine { get; }

    // A signal stops the run: the stopped line with the time so far, and "; killed" since its waiting test was killed.
    [GeneratedRegex("^stopped: run after [0-9]+s, [0-9]+ of [0-9]+ tests done; killed$", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex StoppedLine { get; }

    [Fact]
    public async Task UicheckRun_TheAcceptedLabCheck_PassesFailsWithItsTraceRefusesAStaleShellAndCleansUpOnSigtermAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the exit test runs its children on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-m3-").FullName;
        try
        {
            Stopwatch prepare = Stopwatch.StartNew();
            RunExitScene scene = await RunExitScene.PrepareAsync(_lab, scratch, output);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"prepare (7 steps, park, pack, template, restore): {prepare.Elapsed.TotalSeconds:F1} s"));

            string parkBefore = RunTraceChecks.Snapshot(scene.ParkDir);
            string[] parkEntries = [scene.ParkDir, .. Directory.EnumerateFileSystemEntries(scene.ParkDir, "*", SearchOption.AllDirectories)];
            await AssertChangeTimesSeeAChmodAsync(scene.Scratch);
            string changedBefore = await ChangeTimesAsync(parkEntries);
            UicheckRun.Answered healthy = await HealthyAsync(scene);
            Assert.Equal(parkBefore, RunTraceChecks.Snapshot(scene.ParkDir));
            UicheckRun.Answered? staleAfterUnpin = await StaleAsync(scene);
            Assert.Equal(parkBefore, RunTraceChecks.Snapshot(scene.ParkDir));
            await BrokenSaveAsync(scene);
            Assert.Equal(parkBefore, RunTraceChecks.Snapshot(scene.ParkDir));
            string changedAfter = await ChangeTimesAsync(parkEntries);
            await SigtermAsync(scene);

            // Last, so that the phases above run whatever they say. (1) The healthy run passes: the host recorded the
            // baseline of step 7 with a browser launched without the variables of the desktop (LabHost gives it the
            // environment, as the host of the executable does), and the parked test launches its own the same way.
            // (2) Once the stale shell is gone, a run runs: the stale check clears the context of run-check first.
            List<string> defects = [];
            if (healthy.Code is not 0 || !HealthyLine.IsMatch(healthy.Line))
            {
                defects.Add("the healthy run did not pass: " + healthy.Line);
            }

            if (staleAfterUnpin is not null)
            {
                defects.Add("the run after the unpin of the shell was refused: " + staleAfterUnpin.Line);
            }

            // (3) The owner check of the guard and of the copy reads the park without a write of any kind, its
            // metadata included: the change time of every entry is the same after the four runs that leave it alone.
            if (!string.Equals(changedBefore, changedAfter, StringComparison.Ordinal))
            {
                defects.Add("the runs changed the metadata of the parkDir:\nbefore\n" + changedBefore + "after\n" + changedAfter);
            }

            Assert.True(defects.Count is 0, string.Join('\n', defects));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A healthy run: one test with a result and fresh=yes, so the pending file with #error was never compiled (a build
    // that took it would answer "build failed"). Whether the test passed is asserted at the end (see the test).
    [SupportedOSPlatform("linux")]
    private async Task<UicheckRun.Answered> HealthyAsync(RunExitScene scene)
    {
        Assert.True(File.Exists(Path.Combine(scene.ParkDir, "parked", "pending", "Broken.cs")));
        HashSet<string> before = Runs();

        UicheckRun.Answered healthy = await UicheckRun.RunAsync(
            _lab.StatePath, scene.Config, scene.Work, ["run", "--site", "lab", "--screens", Screen], during: null, output, "healthy");

        Assert.True(healthy.Code is 0 or 1, healthy.Describe());
        Assert.Matches(OneResultLine, healthy.Line);
        string run = Assert.Single(Runs(), entry => !before.Contains(entry));
        AssertTransientGone(run, "the healthy run");
        AssertClean(scene, healthy, trace: healthy.Code is 0 ? null : Path.Combine(RunDirectory.TracesDirectory(run), "LabCheck.LabCheckAsync.zip"));
        return healthy;
    }

    // A pinned shell: the stale refusal before anything is built (no run directory), exit 1. Then the shell is
    // unpinned and the run is asked once more: it should run, since a fresh browser (the child's) gets the current
    // build. When it is refused stale again, the answer goes back to the test (a defect, asserted at the end) and the
    // browser cache of the session run-check is cleared through the host, the way out an operator has.
    private async Task<UicheckRun.Answered?> StaleAsync(RunExitScene scene)
    {
        _ = await _lab.Fixture.PinShellAsync();
        try
        {
            HashSet<string> before = Runs();

            UicheckRun.Answered stale = await UicheckRun.RunAsync(
            _lab.StatePath, scene.Config, scene.Work, ["run", "--site", "lab", "--screens", Screen], during: null, output, "stale shell");

            Assert.True(stale.Code is 1, stale.Describe());
            Assert.StartsWith("stale 1 of 1 screens: SO301000 build=", stale.Line, StringComparison.Ordinal);
            Assert.Contains(" stale=yes", stale.Line, StringComparison.Ordinal);
            Assert.EndsWith("; nothing ran (--allow-stale runs anyway)", stale.Line, StringComparison.Ordinal);
            Assert.Equal(before, Runs());
            AssertClean(scene, stale, trace: null);
        }
        finally
        {
            await _lab.Fixture.ResetSwitchesAsync();
        }

        UicheckRun.Answered afterReset = await UicheckRun.RunAsync(
            _lab.StatePath, scene.Config, scene.Work, ["run", "--site", "lab", "--screens", Screen], during: null, output, "after the unpin");
        if (!afterReset.Line.StartsWith("stale ", StringComparison.Ordinal))
        {
            Assert.Matches(OneResultLine, afterReset.Line);
            return null;
        }

        Core.Host.HostReply cleared = await _lab.AskAsync("run-check", "cache", "clear");
        output.WriteLine("cache clear in run-check: [" + cleared.Code.ToString(CultureInfo.InvariantCulture) + "] " + cleared.Line);
        Assert.Equal(0, cleared.Code);
        return afterReset;
    }

    // A broken save: exit 1, the FAIL item with the quoted message and the trace of the run, a file for the user alone;
    // no zip under the parkDir; no state path but the trace path, no cookie value in the answer.
    [SupportedOSPlatform("linux")]
    private async Task BrokenSaveAsync(RunExitScene scene)
    {
        await _lab.Fixture.BreakSaveAsync();
        try
        {
            HashSet<string> before = Runs();

            UicheckRun.Answered broken = await UicheckRun.RunAsync(
            _lab.StatePath, scene.Config, scene.Work, ["run", "--site", "lab", "--screens", Screen], during: null, output, "broken save");

            Assert.True(broken.Code is 1, broken.Describe());
            Match match = BrokenLine.Match(broken.Line);
            Assert.True(match.Success, broken.Describe());
            string run = Assert.Single(Runs(), entry => !before.Contains(entry));
            string trace = match.Groups["trace"].Value;
            Assert.Equal(Path.Combine(RunDirectory.TracesDirectory(run), "LabCheck.LabCheckAsync.zip"), trace);
            Assert.True(File.Exists(trace), "no trace at " + trace);
            Assert.Null(new FileInfo(trace).LinkTarget);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(trace));
            Assert.Contains("status", broken.Line, StringComparison.Ordinal);
            Assert.Empty(Directory.EnumerateFiles(scene.ParkDir, "*.zip", SearchOption.AllDirectories));
            AssertTransientGone(run, "the broken save");
            AssertClean(scene, broken, trace);
        }
        finally
        {
            await _lab.Fixture.ResetSwitchesAsync();
        }
    }

    // A parked test that waits for ever under a large budget; SIGTERM to `uicheck run` once it waits: the process leaves
    // within a few seconds with the stopped line, no process of the run directory is left, the transient folders are gone.
    [SupportedOSPlatform("linux")]
    private async Task SigtermAsync(RunExitScene scene)
    {
        string marker = Path.Combine(scene.Scratch, "waiting-reached");
        await File.WriteAllTextAsync(
            Path.Combine(scene.ParkDir, "parked", "OpenHang.cs"),
            "#pragma warning disable IDE0130\nusing NUnit.Framework;\nusing Uicheck.Testing;\n\nnamespace Parked;\n\n"
            + "[TestFixture]\n[Category(\"" + Screen + "\")]\npublic sealed class OpenHang : ParkedTest\n{\n"
            + "    protected override string Site => \"lab\";\n\n    [Test]\n    public async Task OpenHangAsync()\n    {\n"
            + "        await OpenAsync(\"" + Screen + "\");\n        File.WriteAllText(\"" + marker + "\", \"reached\");\n"
            + "        await Task.Delay(System.Threading.Timeout.Infinite);\n    }\n}\n",
            TestContext.Current.CancellationToken);
        string parkBefore = RunTraceChecks.Snapshot(scene.ParkDir);
        HashSet<string> before = Runs();
        Signalled signalled = new();

        UicheckRun.Answered stopped = await UicheckRun.RunAsync(
            _lab.StatePath, scene.Config, scene.Work, ["run", "--site", "lab", "--screens", Screen, "--timeout-seconds", "1800"], async (pid, exited) => await SignalWhenWaitingAsync(pid, marker, before, signalled, exited), output, "sigterm");

        Assert.True(signalled.At is not null, "the waiting test was never reached:\n" + stopped.Describe());
        TimeSpan afterSignal = stopped.Ended - signalled.At.Value;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sigterm: the process left {afterSignal.TotalSeconds:F1} s after the signal; processes of the run before it: {signalled.Before}"));
        Assert.True(signalled.Before > 0, "the scan saw no process of the run while the test waited");
        Assert.True(afterSignal < TimeSpan.FromSeconds(10), string.Create(CultureInfo.InvariantCulture, $"the process took {afterSignal.TotalSeconds:F1} s after SIGTERM"));
        Assert.True(stopped.Code is 4, stopped.Describe());
        Assert.Matches(StoppedLine, stopped.Line);

        string run = Assert.Single(Runs(), entry => !before.Contains(entry));
        List<string> immediately = RunProcessScan.Of(run);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"processes of the run right after the exit: {immediately.Count}"));
        immediately.ForEach(survivor => output.WriteLine("  " + survivor));
        await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
        List<string> survivors = RunProcessScan.Of(run);
        RunProcessScan.Kill(survivors);
        Assert.True(survivors.Count is 0, "left running 2 s after the SIGTERM:\n" + string.Join('\n', survivors));
        AssertTransientGone(run, "the SIGTERM");
        Assert.Equal(parkBefore, RunTraceChecks.Snapshot(scene.ParkDir));
        AssertClean(scene, stopped, trace: null);
    }

    // Waits for the marker of the waiting test, counts the processes of the run, then sends SIGTERM to `uicheck run`.
    [SupportedOSPlatform("linux")]
    private async Task SignalWhenWaitingAsync(int pid, string marker, HashSet<string> before, Signalled signalled, CancellationToken exited)
    {
        while (!exited.IsCancellationRequested && !File.Exists(marker))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        if (exited.IsCancellationRequested)
        {
            return;
        }

        string? run = Runs().FirstOrDefault(entry => !before.Contains(entry));
        signalled.Before = run is null ? 0 : RunProcessScan.Of(run).Count;
        ChildRun.Result kill = await ChildRun.RunAsync(
            "kill",
            ["-TERM", pid.ToString(CultureInfo.InvariantCulture)],
            Path.GetTempPath(),
            new Dictionary<string, string?>(StringComparer.Ordinal),
            TimeSpan.FromSeconds(10));
        signalled.At = DateTimeOffset.UtcNow;
        Assert.True(kill.Code is 0, "kill -TERM: " + kill.Output);
    }

    // "<path> <change time>" of each entry, one line each, read with stat (the change time has nanoseconds; a chmod, a
    // chown or a write moves it, a read does not).
    private static async Task<string> ChangeTimesAsync(IReadOnlyList<string> paths)
    {
        ChildRun.Result stat = await ChildRun.RunAsync(
            "stat",
            ["-c", "%n %z", "--", .. paths],
            Path.GetTempPath(),
            new Dictionary<string, string?>(StringComparer.Ordinal),
            TimeSpan.FromSeconds(30));
        Assert.True(stat.Code is 0, "stat: " + stat.Output);
        Assert.Equal(paths.Count, stat.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        return stat.Output;
    }

    // The probe of the change time sees a write of the metadata alone: a chmod to the mode the file already has.
    [SupportedOSPlatform("linux")]
    private static async Task AssertChangeTimesSeeAChmodAsync(string scratch)
    {
        string probe = Path.Combine(scratch, "ctime-probe.txt");
        await File.WriteAllTextAsync(probe, "x", TestContext.Current.CancellationToken);
        string before = await ChangeTimesAsync([probe]);
        await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, TestContext.Current.CancellationToken);
        File.SetUnixFileMode(probe, File.GetUnixFileMode(probe));
        Assert.NotEqual(before, await ChangeTimesAsync([probe]), StringComparer.Ordinal);
    }

    // The copy, the temporary folder, the live trace and the private home of a run are gone.
    private static void AssertTransientGone(string run, string label)
    {
        Assert.False(Directory.Exists(Path.Combine(run, RunExecution.CopyName)), "build/ outlived " + label);
        Assert.False(Directory.Exists(RunEnvironment.TempDirectory(run)), "tmp/ outlived " + label);
        Assert.False(Directory.Exists(RunDirectory.LiveDirectory(run)), "live/ outlived " + label);
        Assert.False(Directory.Exists(RunEnvironment.HomeDirectory(run)), "home/ outlived " + label);
    }

    // The answer is one line on stdout and nothing on stderr; it holds no path of the state but the trace and no cookie value.
    private void AssertClean(RunExitScene scene, UicheckRun.Answered answered, string? trace)
    {
        Assert.True(answered.Error.Length is 0, answered.Describe());
        Assert.Equal(answered.Line + "\n", answered.Output);
        string rest = trace is null ? answered.Line : answered.Line.Replace(trace, "<trace>", StringComparison.Ordinal);
        Assert.DoesNotContain(_lab.StatePath, rest, StringComparison.Ordinal);
        foreach (string secret in scene.Secrets)
        {
            Assert.DoesNotContain(secret, answered.Output + answered.Error, StringComparison.Ordinal);
        }
    }

    // The run directories of the state of the lab.
    private HashSet<string> Runs()
    {
        string runs = RunDirectory.RunsDirectory(_lab.StatePath);
        return Directory.Exists(runs) ? [with(StringComparer.Ordinal), .. Directory.EnumerateDirectories(runs)] : [with(StringComparer.Ordinal)];
    }


    // When the SIGTERM was sent, and how many processes of the run there were just before.
    private sealed class Signalled
    {
        public DateTimeOffset? At { get; set; }

        public int Before { get; set; }
    }
}
