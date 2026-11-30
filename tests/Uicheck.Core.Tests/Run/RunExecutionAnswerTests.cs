using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The answers of one run with a fake runner: busy while another run holds the lock (and no run directory when the
// lock cannot be had for another cause), the child named in the lock, the child of a dead run that still runs
// holding the run (busy, nothing killed) and one that no longer runs letting it go on, a path with a character MSBuild reads refused before anything, no dotnet, the refusal of the guard or of the
// copy passed through, a failed build, no results, NONE for a category without a parked test, and the timeout line
// of the budget and of the stop of the user.
public sealed class RunExecutionAnswerTests : IDisposable
{
    private readonly RunWorld _world = new();

    public void Dispose() => _world.Dispose();

    private string Log => Path.Combine(_world.OnlyRun(), "dotnet.log");

    [Fact]
    public async Task Run_WhileAnotherRunHoldsTheLock_AnswersBusySinceTheLockWasWrittenAndStartsNothingAsync()
    {
        using SemaphoreSlim entered = new(0);
        using SemaphoreSlim release = new(0);
        FakeTestRunner first = new(async (request, token) =>
        {
            _ = entered.Release();
            await release.WaitAsync(token);
            return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"));
        });
        Task<RunOutcome> running = _world.Execution(first).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(Path.Combine(_world.State, RunLock.FileName), new DateTime(2026, 1, 1, 7, 8, 9, DateTimeKind.Utc));

        FakeTestRunner second = FakeTestRunner.Passing();
        RunOutcome busy = await _world.Execution(second).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("busy: run since 07:08:09", ExitCode.Timeout), busy.Refusal);
        Assert.Empty(second.Requests);
        _ = release.Release();
        Assert.Null((await running).Refusal);

        // The lock of the ended run is free: the next run takes it.
        Assert.Null((await _world.Execution(FakeTestRunner.Passing()).RunAsync(_world.Request(), TestContext.Current.CancellationToken)).Refusal);
    }

    [Fact]
    public async Task Run_AChildThatRuns_IsNamedWhileTheLockKeepsTheStartOfTheRunThenUnnamedAsync()
    {
        ManualClock clock = new();
        string lockPath = Path.Combine(_world.State, RunLock.FileName);
        RunOutcome? busy = null;
        DateTime? writtenWhileRunning = null;
        FakeTestRunner runner = new(async (request, _) =>
        {
            request.Started?.Invoke(new TestRunChild(4242, "777"));
            writtenWhileRunning = File.GetLastWriteTimeUtc(lockPath);
            busy = await _world.Execution(FakeTestRunner.Passing(), clock).RunAsync(_world.Request(), CancellationToken.None);
            return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"));
        });

        RunOutcome outcome = await _world.Execution(runner, clock).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        Assert.Equal(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), writtenWhileRunning);
        Assert.Equal(new Answer("busy: run since 12:00:00", ExitCode.Timeout), busy?.Refusal);
        Assert.Equal("2026-01-01T12:00:00.0000000+00:00", await File.ReadAllTextAsync(lockPath, TestContext.Current.CancellationToken));
        Assert.Empty(runner.Looks);
    }

    [Fact]
    public async Task Run_ALockADeadRunLeftNamingAChildThatNoLongerRuns_LooksAtItBeforeAnyCallTakesTheLockOverAndRunsAsync()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_world.State, RunLock.FileName), "2025-12-31T00:00:00.0000000+00:00\n4242 123456789\n", TestContext.Current.CancellationToken);
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        Assert.Equal((new TestRunChild(4242, "123456789"), 0), Assert.Single(runner.Looks));
        _ = Assert.Single(runner.Requests);
        Assert.Equal(
            "2026-01-01T12:00:00.0000000+00:00",
            await File.ReadAllTextAsync(Path.Combine(_world.State, RunLock.FileName), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Run_ALockADeadRunLeftNamingAChildThatStillRuns_AnswersBusyStartsNothingAndLeavesTheLockAsync()
    {
        string lockPath = Path.Combine(_world.State, RunLock.FileName);
        const string Text = "2025-12-31T00:00:00.0000000+00:00\n4242 123456789\n";
        await File.WriteAllTextAsync(lockPath, Text, TestContext.Current.CancellationToken);
        DateTime since = new(2026, 1, 1, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(lockPath, since);
        FakeTestRunner runner = new(request => FakeTestRunner.Exit(request, 0)) { Running = true };

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Equal(
            new Answer("busy: an earlier run's tests are still running (pid 4242); stop them or delete run.lock", ExitCode.Timeout),
            outcome.Refusal);
        Assert.Equal((new TestRunChild(4242, "123456789"), 0), Assert.Single(runner.Looks));
        Assert.Empty(runner.Requests);
        Assert.Equal(Text, await File.ReadAllTextAsync(lockPath, TestContext.Current.CancellationToken));
        Assert.Equal(since, File.GetLastWriteTimeUtc(lockPath));
        Assert.False(Directory.Exists(RunDirectory.RunsDirectory(_world.State)));

        // The lock stays free of the refused run: once the child no longer runs, the next run takes it over.
        FakeTestRunner next = FakeTestRunner.Passing();
        Assert.Null((await _world.Execution(next).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken)).Refusal);
        _ = Assert.Single(next.Looks);
    }

    [Theory]
    [InlineData("2025-12-31T00:00:00.0000000+00:00")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\nabc 1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n0 1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n-1 1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n+42 1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 \n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 1 2\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 -1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42  1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n99999999999 1\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 12345678901234567890123456789012345678901234567890123456789012345\n")]
    [InlineData("42 1\n2025-12-31T00:00:00.0000000+00:00\n")]
    // A third field that is no boot id (a lower-case UUID) names no child.
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 1 0F0E0D0C-0B0A-0908-0706-050403020100\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 1 0f0e0d0c0b0a09080706050403020100\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 1 0f0e0d0c-0b0a-0908-0706-050403020100 x\n")]
    [InlineData("2025-12-31T00:00:00.0000000+00:00\n42 1 \n")]
    public async Task Run_ALockOfADeadRunWithNoChildItCanRead_LooksAtNothingAndRunsAsync(string text)
    {
        await File.WriteAllTextAsync(Path.Combine(_world.State, RunLock.FileName), text, TestContext.Current.CancellationToken);

        // A runner that would see any child running: a lock with no readable child still runs.
        FakeTestRunner runner = new(request => FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"))) { Running = true };

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        Assert.Empty(runner.Looks);
    }

    // A lock written in another boot of the system names a child that is gone, whatever runs now under its id and
    // start: the run looks at nothing and goes on.
    [Fact]
    public async Task Run_ALockWrittenInAnotherBoot_LooksAtNothingAndRunsAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the boot id of Linux");
        string boot = await BootIdAsync();
        string other = string.Equals(boot, OtherBoot, StringComparison.Ordinal) ? OtherBoot.Replace('0', '1') : OtherBoot;
        await File.WriteAllTextAsync(
            Path.Combine(_world.State, RunLock.FileName),
            "2025-12-31T00:00:00.0000000+00:00\n4242 123456789 " + other + "\n",
            TestContext.Current.CancellationToken);
        FakeTestRunner runner = new(request => FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"))) { Running = true };

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        Assert.Empty(runner.Looks);
        _ = Assert.Single(runner.Requests);
    }

    // A lock of this boot names its child as before: it still runs, so the run is busy with its id.
    [Fact]
    public async Task Run_ALockWrittenInThisBootNamingAChildThatRuns_AnswersBusyWithTheChildAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the boot id of Linux");
        await File.WriteAllTextAsync(
            Path.Combine(_world.State, RunLock.FileName),
            "2025-12-31T00:00:00.0000000+00:00\n4242 123456789 " + await BootIdAsync() + "\n",
            TestContext.Current.CancellationToken);
        FakeTestRunner runner = new(request => FakeTestRunner.Exit(request, 0)) { Running = true };

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: RunWorld.First), TestContext.Current.CancellationToken);

        Assert.Equal(
            new Answer("busy: an earlier run's tests are still running (pid 4242); stop them or delete run.lock", ExitCode.Timeout),
            outcome.Refusal);
        Assert.Equal((new TestRunChild(4242, "123456789"), 0), Assert.Single(runner.Looks));
        Assert.Empty(runner.Requests);
    }

    private const string OtherBoot = "00000000-0000-4000-8000-000000000000";

    private static async Task<string> BootIdAsync() =>
        (await File.ReadAllTextAsync("/proc/sys/kernel/random/boot_id", TestContext.Current.CancellationToken)).Trim();

    [Fact]
    public async Task Run_ALockThatIsADirectory_AnswersNoRunDirectoryNeverBusyAsync()
    {
        _ = Directory.CreateDirectory(Path.Combine(_world.State, RunLock.FileName));
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("test run failed: no run directory", ExitCode.Unavailable), outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.False(Directory.Exists(RunDirectory.RunsDirectory(_world.State)));
    }

    [Fact]
    public async Task Run_ALockThatIsALink_AnswersNoRunDirectoryNeverBusyAndLeavesTheTargetAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link of Unix");
        string target = Path.Combine(_world.Park.Root, "elsewhere");
        await File.WriteAllTextAsync(target, "kept", TestContext.Current.CancellationToken);
        _ = File.CreateSymbolicLink(Path.Combine(_world.State, RunLock.FileName), target);
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("test run failed: no run directory", ExitCode.Unavailable), outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.Equal("kept", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Run_AStateDirectoryThatIsNotThere_AnswersNoRunDirectoryNeverBusyAsync()
    {
        Directory.Delete(_world.State);
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("test run failed: no run directory", ExitCode.Unavailable), outcome.Refusal);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("state", ";")]
    [InlineData("state", ",")]
    [InlineData("state", "%")]
    [InlineData("state", "%41")]
    [InlineData("state", "$")]
    [InlineData("state", "@")]
    [InlineData("state", "'")]
    [InlineData("state", "\"")]
    [InlineData("state", ";a %b$c")]
    [InlineData("park", ";")]
    [InlineData("park", "%")]
    [InlineData("park", "'")]
    [InlineData("work", ",")]
    [InlineData("work", "$")]
    [InlineData("work", "\"")]
    public async Task Run_APathWithACharacterMsBuildReads_IsRefusedBeforeAnythingIsMadeAsync(string which, string characters)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && characters.Contains('"', StringComparison.Ordinal), "no quote in a Windows name");
        string bad = Path.Combine(_world.Park.Root, "s" + characters + "t");
        _ = Directory.CreateDirectory(bad);
        RunRequest good = _world.Request();
        RunRequest request = which switch
        {
            "state" => good with { StateDirectory = bad },
            "park" => good with { ParkDir = bad },
            _ => good with { WorkingDirectory = bad },
        };
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("run refused: a path holds a character MSBuild reads", ExitCode.Usage), outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.Empty(runner.Looks);
        foreach (string state in new[] { _world.State, bad })
        {
            Assert.False(File.Exists(Path.Combine(state, RunLock.FileName)), "a lock in " + state);
            Assert.False(Directory.Exists(RunDirectory.RunsDirectory(state)), "runs/ in " + state);
            Assert.False(Directory.Exists(RunEnvironment.PackagesDirectory(state)), "packages/ in " + state);
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(bad));
    }

    [Fact]
    public async Task Run_WithNoUsableDotnet_AnswersNoDotnetBeforeAnyRunDirectoryAsync()
    {
        _world.Environment["PATH"] = "bin" + Path.PathSeparator + Path.Combine(".", "bin");
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("no dotnet", ExitCode.Usage), outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.False(Directory.Exists(RunDirectory.RunsDirectory(_world.State)));
    }

    [Fact]
    public async Task Run_ADotnetThatDoesNotStart_AnswersNoDotnetAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(
            new TestRunOutcome(Started: false, ExitCode: null, Killed: false, request.TrxPath, request.LogPath)));

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("no dotnet", ExitCode.Usage), outcome.Refusal);
        _ = Assert.Single(runner.Requests);
    }

    // A child the run cannot bind to itself (the job object of Windows did not take it; the runner killed it): the run
    // is refused with exit 3 and no later category starts. Only the answer is tested here: the job exists on Windows
    // alone (DotnetProcess.StartAsync), and this machine has no Windows, so the binding itself is untested.
    [Fact]
    public async Task Run_AChildTheRunCannotBind_IsRefusedUnavailable_AndNoLaterCategoryStartsAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(
            new TestRunOutcome(Started: true, ExitCode: null, Killed: false, request.TrxPath, request.LogPath) { Unbound = true }));

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("run refused: the child could not be bound to the run", ExitCode.Unavailable), outcome.Refusal);
        Assert.Equal(RunAnswer.ChildUnbound, outcome.Refusal?.Line);
        _ = Assert.Single(runner.Requests);
    }

    [Fact]
    public async Task Run_AParkDirTheGuardRefuses_PassesTheRefusalThroughAndRunsNothingAsync()
    {
        _world.Park.Delete("packages.lock.json");
        Answer? expected = ParkProjectGuard.Check(_world.Park.ParkDir);
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.NotNull(expected);
        Assert.Equal(expected, outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "build")));
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "tmp")));
    }

    [Fact]
    public async Task Run_ACopyTheCopyRefuses_PassesTheRefusalThroughAndRunsNothingAsync()
    {
        // A global.json above the build folder: the copy refuses to build under it.
        await File.WriteAllTextAsync(Path.Combine(_world.State, "global.json"), "{}", TestContext.Current.CancellationToken);
        FakeTestRunner runner = FakeTestRunner.Passing();

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("test project refused: build folder under a global.json", ExitCode.Usage), outcome.Refusal);
        Assert.Empty(runner.Requests);
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "build")));
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "tmp")));
    }

    [Fact]
    public async Task Run_ABuildThatFailsWithErrorsInTheLog_AnswersBuildFailedWithTheFirstParkedPlaceAsync()
    {
        FakeTestRunner runner = new((request, _) =>
        {
            string file = Path.Combine(request.WorkingDirectory, "parked", "One.cs");
            FakeTestRunner.Log(request, file + "(3,5): error CS0103: The name 'x' does not exist [" + request.Arguments[1] + "]\n");
            return Task.FromResult(FakeTestRunner.Exit(request, 1));
        });

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("build failed: 1 error, first parked/One.cs(3,5) CS0103; log " + Log, ExitCode.Unavailable), outcome.Refusal);
        _ = Assert.Single(runner.Requests);
    }

    [Theory]
    [InlineData("missing", 1)]
    [InlineData("unreadable", 1)]
    [InlineData("zero", 0)]
    [InlineData("missing", 0)]
    public async Task Run_ACategoryWithParkedTestsButNoResults_AnswersNoResultsAsync(string trx, int exitCode)
    {
        // "missing" with exit 0 is a project that is no test project (IsTestProject=false): it runs nothing.
        FakeTestRunner runner = new(async (request, token) =>
        {
            FakeTestRunner.Log(request, "Build succeeded.\n");
            if (trx is not "missing")
            {
                await File.WriteAllTextAsync(request.TrxPath, trx is "zero" ? FakeTestRunner.Trx() : "<TestRun><Results>", token);
            }

            return FakeTestRunner.Exit(request, exitCode);
        });

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("test run failed: no results; log " + Log, ExitCode.Unavailable), outcome.Refusal);
        _ = Assert.Single(runner.Requests);
    }

    [Fact]
    public async Task Run_ACategoryNoParkedTestCarries_IsNoneAndTheRunGoesOnAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(
            request.TrxPath.EndsWith(RunWorld.Missing + ".trx", StringComparison.Ordinal)
                ? FakeTestRunner.Exit(request, 0)
                : FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("Two", "Passed"))));

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(categories: [RunWorld.Missing, RunWorld.Second]), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        Assert.Equal([RunWorld.Missing, RunWorld.Second], outcome.Categories.Select(category => category.Category), StringComparer.Ordinal);
        Assert.Empty(outcome.Categories[0].Results);
        _ = Assert.Single(outcome.Categories[1].Results);
    }

    // A wait that never ends must fail the test, not hang the run of the tests.
    [Theory(Timeout = 60_000)]
    [InlineData(false, "timeout: run after 900s, 1 of 2 tests done; killed")]
    [InlineData(true, "stopped: run after 12s, 1 of 2 tests done; killed")]
    public async Task Run_TheBudgetOrTheUserStopsAWaitingCategory_AnswersTheTimeoutOrStoppedLineAsync(bool user, string line)
    {
        ManualClock clock = new();
        using CancellationTokenSource stop = new();
        using SemaphoreSlim waiting = new(0);
        FakeTestRunner runner = new(async (request, token) =>
        {
            if (request.TrxPath.EndsWith(RunWorld.First + ".trx", StringComparison.Ordinal))
            {
                return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"));
            }

            _ = waiting.Release();
            await Task.Delay(Timeout.InfiniteTimeSpan, clock, token).ContinueWith(_ => { }, TaskScheduler.Default);
            return FakeTestRunner.Killed(request);
        });

        Task<RunOutcome> running = _world.Execution(runner, clock).RunAsync(_world.Request(), stop.Token);
        await waiting.WaitAsync(TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(user ? 12 : 899));
        Assert.False(running.IsCompleted, "the run ended before its budget");
        if (user)
        {
            await stop.CancelAsync();
        }
        else
        {
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        RunOutcome outcome = await running;

        Assert.Equal(new Answer(line, ExitCode.Timeout), outcome.Refusal);
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "build")));
        Assert.False(Directory.Exists(Path.Combine(_world.OnlyRun(), "tmp")));
    }
}
