using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Browser.Tests;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// The process part of `uicheck run` with the real child: RunExecution with the DotnetProcess of the executable
// on the RunScene (the shipped template, the packed Uicheck.Testing, one restore), the parked tests against the lab
// fixture. Each run builds its copy once, so the runs are few: first the SDK search of this machine against a {}
// global.json, then one run of three categories (a pass, a fail with the NUnit message, one with no parked test),
// one that waits for ever under a small budget while a second run of the same state asks for the lock and the lock
// names the child, one ended by the hang limit of the test platform, and one of a category whose second parked test
// the adapter does not find (incomplete). The budgets of the waiting runs follow the pace the first child measured
// (RunScene). The children run inside the slot of the outer `dotnet test`. It starts processes, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed class RunChildTests(LoggedInAcuuiLab fixture, ITestOutputHelper output) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task Run_ThePackedTemplateWithTheRealChild_ReadsResultsThenKillsTheTreeOnTimeoutAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the run test runs its children on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-run-").FullName;
        try
        {
            RunScene scene = await RunScene.PrepareAsync(
                scratch, ParkedTemplate.FindRepositoryRoot(), _lab.StatePath, _lab.Fixture.BaseAddress, output);
            await GlobalJsonAsync(scene);
            TimeSpan pace = await ThreeCategoriesAsync(scene);
            output.WriteLine(RunScene.PaceLine(pace));
            string killed = await TimeoutAndBusyAsync(scene, pace);
            await HangEndedByThePlatformAsync(scene, pace);
            AssertSweptByTheNextRun(killed);
            await UndiscoveredAsync(scene);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A run of three categories: the pass, the fail, and NONE for the category no parked test carries. dotnet is
    // found on the PATH. The TRX of each category lands in the run directory; the failed test kept its trace in
    // traces/, the passed one none; the copy, tmp, the live trace and the home are gone, the log and the traces stay;
    // nothing of the run is left running and nothing under the parkDir changed. The pace of this machine now is the
    // time of the first child: the build of the copy, the start of its test host and browser, and one test that opens a
    // page, the work a run of the waiting test does before it waits.
    [SupportedOSPlatform("linux")]
    private async Task<TimeSpan> ThreeCategoriesAsync(RunScene scene)
    {
        string parkBefore = RunTraceChecks.Snapshot(scene.ParkDir);
        RecordingRunner runner = RecordingRunner.Real();
        RunExecution execution = new(runner, scene.Environment(hostPath: false), TimeProvider.System, owner: null);

        RunOutcome outcome = await execution.RunAsync(
            Request(scene, [RunScene.Passing, RunScene.Failing, RunScene.Empty], RunExecution.DefaultTimeoutSeconds),
            TestContext.Current.CancellationToken);

        string run = NewestRun();
        string log = ReadLog(run);
        Report(runner, "three categories", outcome);
        Assert.True(outcome.Refusal is null, outcome.Refusal?.Line + "\n" + log);
        Assert.Equal(
            [RunScene.Passing, RunScene.Failing, RunScene.Empty], outcome.Categories.Select(category => category.Category), StringComparer.Ordinal);

        // The first category builds and passes (the switches were taken, the {} global.json of the copy chose an SDK
        // that builds it), the second fails its test. Each child had the private home of the run and the root of the
        // dotnet the run located.
        Assert.Equal(3, runner.Calls.Count);
        AssertChildEnvironment(run, runner);
        Assert.Equal(0, runner.Calls[0].Outcome.ExitCode);
        Assert.Equal(1, runner.Calls[1].Outcome.ExitCode);
        Assert.All(runner.Calls, call => Assert.False(call.Outcome.Killed));

        // The relative LogFileName lands in --results-directory: the run directory.
        Assert.True(File.Exists(Path.Combine(run, RunScene.Passing + ".trx")), log);
        Assert.True(File.Exists(Path.Combine(run, RunScene.Failing + ".trx")), log);

        RunTraceChecks.AssertTraces(run, outcome.TracesDirectory, output);
        AssertAnswer(scene, run, outcome);
        await AssertNUnitMessageAsync(run, outcome);

        // The source of the user NuGet.Config of the child's home is not there: the restore of the run did not use it.
        ShowNuGetLines(log);
        Assert.DoesNotContain(RunScene.BogusSource, log, StringComparison.Ordinal);

        await AssertNothingLeftAsync(run, "a normal end");
        Assert.Equal(parkBefore, RunTraceChecks.Snapshot(scene.ParkDir));
        return runner.Calls[0].Elapsed;
    }

    // Each child had the private home of the run and the root of the dotnet the run located.
    private void AssertChildEnvironment(string run, RecordingRunner runner)
    {
        Assert.All(runner.Calls, call =>
        {
            Assert.Equal(RunEnvironment.HomeDirectory(run), call.Request.Environment["HOME"]);
            Assert.Equal(RunEnvironment.HomeDirectory(run), call.Request.Environment["DOTNET_CLI_HOME"]);
            Assert.Equal(DotnetLocator.RootOf(call.Request.Executable), call.Request.Environment["DOTNET_ROOT"]);
        });
        output.WriteLine("dotnet of the run: " + runner.Calls[0].Request.Executable + ", DOTNET_ROOT " + runner.Calls[0].Request.Environment["DOTNET_ROOT"]);
    }

    // The {} global.json the run writes into its copy, against the SDK search of this machine: a dotnet in a folder
    // under it has the SDK of a folder with no global.json above, even when a global.json further up pins an SDK that
    // is not there (which alone makes dotnet fail): the search ends at the first file, and {} pins nothing.
    private async Task GlobalJsonAsync(RunScene scene)
    {
        string outer = Directory.CreateDirectory(Path.Combine(scene.Scratch, "sdk-search", "outer")).FullName;
        string inner = Directory.CreateDirectory(Path.Combine(outer, "inner")).FullName;
        string free = Directory.CreateDirectory(Path.Combine(scene.Scratch, "sdk-search", "free")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(outer, "global.json"),
            "{\n  \"sdk\": { \"version\": \"1.0.100\", \"rollForward\": \"disable\" }\n}\n",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(inner, "global.json"), "{\n}\n", TestContext.Current.CancellationToken);
        Dictionary<string, string?> environment = new(StringComparer.Ordinal) { ["DOTNET_NOLOGO"] = "1" };

        ChildRun.Result none = await ParkedPackage.DotnetAsync(free, environment, output, "--version");
        ChildRun.Result empty = await ParkedPackage.DotnetAsync(inner, environment, output, "--version");
        ChildRun.Result pinned = await ParkedPackage.DotnetAsync(outer, environment, output, "--version");
        output.WriteLine("sdk with no global.json: " + none.Output.Trim());
        output.WriteLine("sdk under {} under a pin of 1.0.100: " + empty.Output.Trim());
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sdk under the pin alone: exit {pinned.Code}"));

        Assert.Equal(0, none.Code);
        Assert.Equal((0, none.Output.Trim()), (empty.Code, empty.Output.Trim()));
        Assert.NotEqual(0, pinned.Code);
    }

    // The NUnit 4 message of the failed Assert.That of the real child, as the TRX holds it, and the FAIL text the
    // reader makes of it: expected <x> but was <y>.
    private async Task AssertNUnitMessageAsync(string run, RunOutcome outcome)
    {
        string trx = await File.ReadAllTextAsync(Path.Combine(run, RunScene.Failing + ".trx"), TestContext.Current.CancellationToken);
        int open = trx.IndexOf("<Message>", StringComparison.Ordinal);
        int close = trx.IndexOf("</Message>", StringComparison.Ordinal);
        string raw = open >= 0 && close > open ? trx[(open + "<Message>".Length)..close] : "(no message)";
        output.WriteLine("the message of the TRX, line by line:");
        foreach (string line in raw.Split('\n'))
        {
            output.WriteLine("  |" + line.TrimEnd('\r') + "|");
        }

        string message = outcome.Categories[1].Results[0].Message!;
        output.WriteLine("the reader: " + message);
        Assert.StartsWith("expected \"planted mismatch\" but was \"", message, StringComparison.Ordinal);
        Assert.EndsWith("\"", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert.That", message, StringComparison.Ordinal);
    }

    // A category of three parked tests: one passes, one has a [Test] method that is not public (NUnit reports it as a
    // failed test, never a pass), and one has no [Test] at all, which the adapter never finds: the results are fewer
    // than the parked tests, so the run is incomplete, never a pass. The parked files are added after the other runs,
    // which never build them.
    [SupportedOSPlatform("linux")]
    private async Task UndiscoveredAsync(RunScene scene)
    {
        const string Hidden = "SO304000";
        await File.WriteAllTextAsync(Path.Combine(scene.ParkDir, "parked", "Missing.cs"), PlainSource("Missing", Hidden, "public async Task"), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(scene.ParkDir, "parked", "Seen.cs"), PlainSource("Seen", Hidden, "[Test]\n    public async Task"), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(scene.ParkDir, "parked", "Unseen.cs"), PlainSource("Unseen", Hidden, "[Test]\n    internal async Task"), TestContext.Current.CancellationToken);
        HashSet<string> before = [with(StringComparer.Ordinal), .. Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath))];
        RecordingRunner runner = RecordingRunner.Real();

        RunOutcome outcome = await new RunExecution(runner, scene.Environment(hostPath: false), TimeProvider.System, owner: null)
            .RunAsync(Request(scene, [Hidden], RunExecution.DefaultTimeoutSeconds), TestContext.Current.CancellationToken);

        string run = Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath)).Single(entry => !before.Contains(entry));
        Report(runner, "undiscovered", outcome);
        Assert.Equal(["Seen:Passed", "Unseen:Failed"], ResultsOf(Path.Combine(run, Hidden + ".trx")), StringComparer.Ordinal);
        Assert.True(outcome.Refusal is not null, "the run answered results:\n" + ReadLog(run));
        Assert.True(
            outcome.Refusal.Line == "test run failed: incomplete; log " + Path.Combine(run, RunExecution.LogName),
            outcome.Refusal.Line + "\n" + ReadLog(run));
        Assert.Equal(ExitCode.Unavailable, outcome.Refusal.Code);
        Assert.Empty(outcome.Categories);
        await AssertNothingLeftAsync(run, "the incomplete run");
    }

    // The source of a parked file of one fixture of the category whose one method (async, named <name>Async) starts as
    // given.
    private static string PlainSource(string name, string category, string method)
    {
        return "using NUnit.Framework;\n\nnamespace Parked;\n\n[TestFixture]\n[Category(\"" + category + "\")]\npublic sealed class " + name + "\n{\n"
            + "    " + method + " " + name + "Async()\n    {\n        await Task.Yield();\n    }\n}\n";
    }

    // The results of a TRX, "name:outcome" in order, each also in the output with its message.
    private List<string> ResultsOf(string trx)
    {
        TrxReport report = TrxReader.Read(trx);
        output.WriteLine("results of the TRX: " + string.Join(", ", report.Results.Select(result => result.Name + ":" + result.Outcome + ":" + result.Message)));
        return [.. report.Results.Select(result => result.Name + ":" + result.Outcome).Order(StringComparer.Ordinal)];
    }

    // The lock names the root child while it runs: its id, the start of /proc/<pid>/stat and the boot of the system
    // ("<pid> <start> <boot_id>"); null with why not when it names none or another boot. The lock is held, so it is
    // read by a child process.
    [SupportedOSPlatform("linux")]
    private async Task<(TestRunChild? Child, string Why)> NamedChildAsync(string lockPath)
    {
        ChildRun.Result read = await ChildRun.RunAsync(
            "/bin/cat", [lockPath], Path.GetDirectoryName(lockPath)!, new Dictionary<string, string?>(StringComparer.Ordinal), TimeSpan.FromSeconds(10));
        output.WriteLine("run.lock while the child runs: " + read.Output.Replace("\n", "\\n", StringComparison.Ordinal));
        string[] lines = read.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (read.Code is not 0 || lines.Length < 2)
        {
            return (null, "the lock names no child");
        }

        string boot = (await File.ReadAllTextAsync("/proc/sys/kernel/random/boot_id", TestContext.Current.CancellationToken)).Trim();
        string[] parts = lines[1].Split(' ');
        if (parts.Length is not 3 || !string.Equals(parts[2], boot, StringComparison.Ordinal))
        {
            return (null, "the child line is not <pid> <start> " + boot + ": " + lines[1]);
        }

        return (new TestRunChild(int.Parse(parts[0], CultureInfo.InvariantCulture), parts[1]), string.Empty);
    }

    // The copy, the temporary folder, the live trace (its cookies must not outlive the run) and the private home are
    // gone, the log and traces/ stay, and 2 s after the end no process of this user holds the run directory (any found
    // is killed, so the test leaves none behind). With tmpLeftToTheSweep a tmp/ that is still there is reported and
    // left to the caller, which proves the next run sweeps it.
    [SupportedOSPlatform("linux")]
    private async Task AssertNothingLeftAsync(string run, string label, bool tmpLeftToTheSweep = false)
    {
        Assert.False(Directory.Exists(Path.Combine(run, RunExecution.CopyName)), "build/ outlived " + label);
        if (tmpLeftToTheSweep && Directory.Exists(RunEnvironment.TempDirectory(run)))
        {
            output.WriteLine("tmp/ outlived " + label + ": the next run sweeps it");
        }
        else
        {
            Assert.False(Directory.Exists(RunEnvironment.TempDirectory(run)), "tmp/ outlived " + label);
        }

        Assert.False(Directory.Exists(RunDirectory.LiveDirectory(run)), "live/ outlived " + label);
        Assert.False(Directory.Exists(RunEnvironment.HomeDirectory(run)), "home/ outlived " + label);
        Assert.True(File.Exists(Path.Combine(run, RunExecution.LogName)), "no log after " + label);
        Assert.True(Directory.Exists(RunDirectory.TracesDirectory(run)), "no traces/ after " + label);

        await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
        List<string> survivors = RunProcessScan.Of(run);
        RunProcessScan.Kill(survivors);
        Assert.True(survivors.Count is 0, "left running 2 s after " + label + ":\n" + string.Join('\n', survivors));
    }

    // The answer of the run: exit 1, the failure first with its quoted message and its trace in traces/, then
    // the pass, then NONE; only the failed item names a trace.
    private void AssertAnswer(RunScene scene, string run, RunOutcome outcome)
    {
        TrxResult good = Assert.Single(outcome.Categories[0].Results);
        Assert.Equal(("OpenGood", TrxOutcome.Passed), (good.Name, good.Outcome));
        TrxResult bad = Assert.Single(outcome.Categories[1].Results);
        Assert.Equal(("OpenBad", TrxOutcome.Failed), (bad.Name, bad.Outcome));
        Assert.NotNull(bad.Message);
        Assert.Empty(outcome.Categories[2].Results);

        string outDirectory = Directory.CreateDirectory(Path.Combine(scene.Scratch, "out")).FullName;
        Answer answer = RunAnswer.Result(
            new AnswerWriter(outDirectory, session: RunAnswer.Session), outcome.Categories, RunFreshness.Yes, outcome.Elapsed, outcome.TracesDirectory);
        output.WriteLine("answer: " + answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
        Assert.StartsWith("2 tests: 1 passed 1 failed 0 skipped screens=3 fresh=yes ", answer.Line, StringComparison.Ordinal);
        int fail = answer.Line.IndexOf("FAIL " + RunScene.Failing + " OpenBad ", StringComparison.Ordinal);
        int pass = answer.Line.IndexOf("PASS " + RunScene.Passing + " OpenGood ", StringComparison.Ordinal);
        int none = answer.Line.IndexOf("NONE " + RunScene.Empty, StringComparison.Ordinal);
        Assert.True(fail > 0 && pass > fail && none > pass, answer.Line);
        Assert.Contains(PageText.Quote(bad.Message) + " trace=" + RunTraceChecks.BadTrace(run) + "; PASS ", answer.Line, StringComparison.Ordinal);
        int trace = answer.Line.IndexOf("trace=", StringComparison.Ordinal);
        Assert.True(trace > fail && trace < pass, answer.Line);
        Assert.Equal(trace, answer.Line.LastIndexOf("trace=", StringComparison.Ordinal));
    }

    // A test that waits for ever under a small budget: the timeout line, exit 4, and no process of the run directory
    // left afterwards. While it runs, a second run of the same state answers busy at once. dotnet is the one
    // DOTNET_HOST_PATH names when the outer run sets it. The budget follows the pace of the machine (RunScene): the
    // waiting test is reached inside it on a loaded machine too. Returns the run directory of the killed run.
    [SupportedOSPlatform("linux")]
    private async Task<string> TimeoutAndBusyAsync(RunScene scene, TimeSpan pace)
    {
        int budget = RunScene.TimeoutBudget(pace);
        HashSet<string> before = [with(StringComparer.Ordinal), .. Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath))];
        RecordingRunner runner = RecordingRunner.Real();
        RunRequest request = Request(scene, [RunScene.Waiting], budget);
        Stopwatch watch = Stopwatch.StartNew();
        Task<RunOutcome> running = new RunExecution(runner, scene.Environment(hostPath: true), TimeProvider.System, owner: null)
            .RunAsync(request, TestContext.Current.CancellationToken);

        await AssertBusyAsync(scene, request, running);

        string run = Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath)).Single(entry => !before.Contains(entry));
        (int whileWaiting, string named) = await WhileWaitingAsync(scene, run, running, watch);
        RunOutcome outcome = await running;
        watch.Stop();
        Report(runner, "timeout", outcome);
        AssertTimedOut(scene, run, runner, outcome, whileWaiting, watch.Elapsed, budget);
        Assert.Equal("ok", named);

        // The lock of the ended run holds its time alone.
        string lockText = await File.ReadAllTextAsync(Path.Combine(_lab.StatePath, RunLock.FileName), TestContext.Current.CancellationToken);
        Assert.DoesNotContain('\n', lockText);

        // The live trace of the waiting test was there while it waited ("ok" above), and the kill did not leave it. A
        // stopping run tries each delete once, and a child still dying can write into tmp/ while it is deleted, so that
        // delete fails: a tmp/ left here is the next run's to sweep (AssertSweptByTheNextRun).
        await AssertNothingLeftAsync(run, "the kill", tmpLeftToTheSweep: true);
        return run;
    }

    // The tmp/ of the killed run is gone once the next run of the same state has run: its sweep deletes what a failed
    // delete of an earlier run left, so a tmp/ the kill could not delete never stays.
    private static void AssertSweptByTheNextRun(string killed) =>
        Assert.False(Directory.Exists(RunEnvironment.TempDirectory(killed)), "tmp/ of the kill outlived the next run");

    // The hang limit of the child itself (--blame-hang-timeout, no dump): the test that waits for ever, under a hang
    // limit far below the budget, is ended by the test platform, not by uicheck. The child exits on its own (not
    // killed, a non-zero exit) well before the budget, and the run is a failure of the run, never a pass and never the
    // timeout line. Only the value of the switch differs from what the run gives (RecordingRunner). The limit counts
    // the inactivity of the test host from its start, so it must outlast the start of the host and browser and the open
    // of the waiting test; it and the budget follow the pace of the machine (RunScene). A hang the platform does not
    // end is killed by uicheck at the budget, and fails.
    [SupportedOSPlatform("linux")]
    private async Task HangEndedByThePlatformAsync(RunScene scene, TimeSpan pace)
    {
        int budget = RunScene.HangBudget(pace);
        string limit = RunScene.HangLimit(pace).ToString(CultureInfo.InvariantCulture) + "s";
        File.Delete(scene.Marker);
        HashSet<string> before = [with(StringComparer.Ordinal), .. Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath))];
        RecordingRunner runner = RecordingRunner.RealWithHangLimit(limit);
        Stopwatch watch = Stopwatch.StartNew();

        RunOutcome outcome = await new RunExecution(runner, scene.Environment(hostPath: true), TimeProvider.System, owner: null)
            .RunAsync(Request(scene, [RunScene.Waiting], budget), TestContext.Current.CancellationToken);

        watch.Stop();
        string run = Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath)).Single(entry => !before.Contains(entry));
        Report(runner, "hang limit of the platform", outcome);
        AssertEndedByThePlatform(scene, run, runner, outcome, watch.Elapsed, limit, TimeSpan.FromSeconds(budget));
        await AssertNothingLeftAsync(run, "the end by the hang limit");
    }

    // The child ended on its own (no kill of uicheck, a non-zero exit) within half the budget, after the waiting test
    // was reached; the run is a failure of the run (exit 3). The lines of the log about the hang go to the output.
    private void AssertEndedByThePlatform(
        RunScene scene, string run, RecordingRunner runner, RunOutcome outcome, TimeSpan elapsed, string limit, TimeSpan budget)
    {
        string log = ReadLog(run);
        output.WriteLine("log lines of the hang:");
        foreach (string line in log.Split('\n').Where(line => line.Contains("hang", StringComparison.OrdinalIgnoreCase) || line.Contains("abort", StringComparison.OrdinalIgnoreCase)))
        {
            output.WriteLine("  " + line.TrimEnd('\r'));
        }

        RecordingRunner.Call call = Assert.Single(runner.Calls);
        Assert.Equal(limit, call.Request.Arguments[call.Request.Arguments.ToList().IndexOf("--blame-hang-timeout") + 1]);
        Assert.True(File.Exists(scene.Marker), "the waiting test was never reached under a hang limit of " + limit + ":\n" + log);
        Assert.False(call.Outcome.Killed, "uicheck killed the child before the platform ended it:\n" + log);
        Assert.True(call.Outcome.ExitCode is not null and not 0, string.Create(CultureInfo.InvariantCulture, $"the exit of the child: {call.Outcome.ExitCode}"));
        Assert.True(
            elapsed < budget / 2,
            "the platform took " + elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s");
        Assert.True(outcome.Refusal is not null, "the run answered results:\n" + log);
        Assert.StartsWith("test run failed: ", outcome.Refusal.Line, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Unavailable, outcome.Refusal.Code);
        Assert.Empty(outcome.Categories);
    }

    // The timeout line, the waiting test reached and its processes seen before the kill, the kill reported.
    [SupportedOSPlatform("linux")]
    private void AssertTimedOut(RunScene scene, string run, RecordingRunner runner, RunOutcome outcome, int whileWaiting, TimeSpan elapsed, int budget)
    {
        List<string> immediately = RunProcessScan.Of(run);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"processes of the run right after the answer: {immediately.Count}"));
        immediately.ForEach(survivor => output.WriteLine("  " + survivor));

        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"timeout: run after {budget}s, 0 of 1 tests done; killed"), outcome.Refusal?.Line);
        Assert.Equal(ExitCode.Timeout, outcome.Refusal!.Code);
        Assert.True(File.Exists(scene.Marker), "the budget ran out before the waiting test was reached:\n" + ReadLog(run));
        Assert.True(whileWaiting > 0, "the scan saw no process of the run while the test waited");
        Assert.True(
            elapsed < TimeSpan.FromSeconds(2 * budget),
            "the timeout took " + elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s");
        TestRunOutcome killed = Assert.Single(runner.Calls).Outcome;
        Assert.True(killed.Killed);
        Assert.Null(killed.ExitCode);
    }

    // The lock is taken before the first await of the run: a second run of the same state is refused at once and
    // starts nothing.
    private async Task AssertBusyAsync(RunScene scene, RunRequest request, Task<RunOutcome> running)
    {
        Stopwatch watch = Stopwatch.StartNew();
        RunOutcome busy = await new RunExecution(new RecordingRunner(inner: null), scene.Environment(hostPath: true), TimeProvider.System, owner: null)
            .RunAsync(request, TestContext.Current.CancellationToken);
        watch.Stop();
        output.WriteLine("second run: " + busy.Refusal?.Line + string.Create(CultureInfo.InvariantCulture, $" in {watch.Elapsed.TotalMilliseconds:F0} ms"));
        Assert.NotNull(busy.Refusal);
        Assert.Matches("^busy: run since [0-2][0-9]:[0-5][0-9]:[0-5][0-9]$", busy.Refusal.Line);
        Assert.Equal(ExitCode.Timeout, busy.Refusal.Code);
        Assert.True(
            watch.Elapsed < TimeSpan.FromSeconds(5),
            "the busy answer took " + watch.Elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s");
        Assert.False(running.IsCompleted, "the first run ended before the second asked");
    }

    // Waits for the end of the run; when the waiting test was reached, counts the processes of the run once.
    // Also reads the child the lock names then: "ok" when it is a live dotnet process of that start and <run>/live,
    // the live trace of the waiting test, is there, else why not.
    [SupportedOSPlatform("linux")]
    private async Task<(int Count, string Named)> WhileWaitingAsync(RunScene scene, string run, Task<RunOutcome> running, Stopwatch watch)
    {
        int whileWaiting = 0;
        string named = "the waiting test was never reached";
        while (!running.IsCompleted)
        {
            if (File.Exists(scene.Marker) && whileWaiting is 0)
            {
                bool live = Directory.Exists(RunDirectory.LiveDirectory(run));
                whileWaiting = RunProcessScan.Of(run).Count;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the waiting test was reached after {watch.Elapsed.TotalSeconds:F1} s; processes of the run then: {whileWaiting}"));
                (TestRunChild? child, string why) = await NamedChildAsync(Path.Combine(_lab.StatePath, RunLock.FileName));
                named = child is null ? why : Check(child);
                if (!live)
                {
                    named = "no live/ while the test waited; " + named;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        return (whileWaiting, named);
    }

    // "ok" when the child is a live dotnet process of the start the lock gives, else why not.
    [SupportedOSPlatform("linux")]
    private string Check(TestRunChild child)
    {
        try
        {
            string stat = File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{child.ProcessId}/stat"));
            string start = stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[22 - 3];
            string command = File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{child.ProcessId}/cmdline")).Replace('\0', ' ');
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the named child {child.ProcessId}: start {start}, {command}"));
            if (!string.Equals(start, child.Start, StringComparison.Ordinal))
            {
                return "the start differs: lock " + child.Start + ", process " + start;
            }

            return command.Contains("dotnet", StringComparison.Ordinal) && command.Contains(" test ", StringComparison.Ordinal)
                ? "ok"
                : "not the dotnet test: " + command;
        }
        catch (IOException exception)
        {
            return "no such process: " + exception.Message;
        }
    }

    private RunRequest Request(RunScene scene, string[] categories, int timeoutSeconds) =>
        new("lab", scene.ParkDir, _lab.StatePath, scene.Config, scene.Work, categories, timeoutSeconds);

    // The newest run directory of the site.
    private string NewestRun() =>
        Directory.EnumerateDirectories(RunDirectory.RunsDirectory(_lab.StatePath)).Order(StringComparer.Ordinal).Last();

    // The lines of the log that hold a NuGet code or the source of the user config, in the output of the test.
    private void ShowNuGetLines(string log)
    {
        output.WriteLine("log lines with NU or the user source:");
        foreach (string line in log.Split('\n'))
        {
            if (line.Contains(": warning NU", StringComparison.Ordinal) || line.Contains(": error NU", StringComparison.Ordinal)
                || line.Contains("bogus", StringComparison.Ordinal))
            {
                output.WriteLine("  " + line);
            }
        }
    }

    // The log of a run, for the messages of a failed assert.
    private static string ReadLog(string run)
    {
        string path = Path.Combine(run, RunExecution.LogName);
        return File.Exists(path) ? File.ReadAllText(path) : "(no log)";
    }

    // Each call of the runner with its exit code, its time and whether its TRX was there.
    private void Report(RecordingRunner runner, string label, RunOutcome outcome)
    {
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{label}: {outcome.Refusal?.Line ?? "results"} in {outcome.Elapsed.TotalSeconds:F1} s"));
        foreach (RecordingRunner.Call call in runner.Calls)
        {
            string code = call.Outcome.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "none";
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {Path.GetFileName(call.Request.TrxPath)}: exit {code} killed={call.Outcome.Killed} trx={call.TrxThere} in {call.Elapsed.TotalSeconds:F1} s"));
        }
    }
}
