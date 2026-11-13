using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// The run lock a dead run left, with the real look of the executable (DotnetProcess.IsRunning) and a fake child:
// while the child the lock names still runs (the same PID and the same start) a new run answers busy, leaves the
// lock as it is and kills NOTHING; a named child that is dead, or a PID whose start differs, lets the run go on and
// is never touched either. Only processes this test started itself are ever named in the lock, and the test kills
// them itself. It starts processes, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed class RunLockChildTests
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(10);

    // The time the dead run took the lock: the busy answer tells it, in the local time of the clock.
    private static readonly DateTime _since = new(2026, 1, 1, 10, 20, 30, DateTimeKind.Utc);

    [Fact]
    public async Task Run_ALockNamingALiveChildWithItsStart_AnswersBusyKillsNothingAndLeavesTheLockAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the start of a process is read from /proc on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-lock-").FullName;
        using Process sleep = Start("sleep", "60");
        try
        {
            string start = StartOf(sleep.Id);
            (RunOutcome outcome, RecordingRunner runner, string lockPath, string written) = await RunWithLockAsync(scratch, sleep.Id, start);

            string expected = string.Create(
                CultureInfo.InvariantCulture,
                $"busy: an earlier run's tests are still running (pid {sleep.Id}); stop them or delete run.lock");
            Assert.Equal(expected, outcome.Refusal?.Line);
            Assert.Equal(ExitCode.Timeout, outcome.Refusal!.Code);
            Assert.Equal((new TestRunChild(sleep.Id, start), true), Assert.Single(runner.Looks));
            Assert.Empty(runner.Calls);
            Assert.Equal(written, await File.ReadAllTextAsync(lockPath, TestContext.Current.CancellationToken));
            Assert.Equal(_since, File.GetLastWriteTimeUtc(lockPath));
            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);
            Assert.False(sleep.HasExited, "the child the lock names was killed");
            Assert.Equal(start, StartOf(sleep.Id));
        }
        finally
        {
            Stop(sleep);
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Fact]
    public async Task Run_ALockNamingALiveProcessWithAnotherStart_RunsAndNeverKillsItAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the start of a process is read from /proc on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-lock-").FullName;
        using Process unrelated = Start("sleep", "60");
        try
        {
            string start = StartOf(unrelated.Id);
            string wrong = (ulong.Parse(start, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            (RunOutcome outcome, RecordingRunner runner, _, _) = await RunWithLockAsync(scratch, unrelated.Id, wrong);

            Assert.Null(outcome.Refusal);
            Assert.Equal((new TestRunChild(unrelated.Id, wrong), false), Assert.Single(runner.Looks));
            _ = Assert.Single(runner.Calls);
            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);
            Assert.False(unrelated.HasExited, "the unrelated process was killed");
            Assert.Equal(start, StartOf(unrelated.Id));
        }
        finally
        {
            Stop(unrelated);
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Fact]
    public async Task Run_ALockNamingADeadChild_TakesTheLockOverAndRunsAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the start of a process is read from /proc on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-lock-").FullName;
        try
        {
            int processId;
            string start;
            using (Process dead = Start("sleep", "60"))
            {
                processId = dead.Id;
                start = StartOf(processId);
                dead.Kill();
                Assert.True(dead.WaitForExit(_patience), "the child to be named dead did not end");
            }

            (RunOutcome outcome, RecordingRunner runner, string lockPath, string written) = await RunWithLockAsync(scratch, processId, start);

            Assert.Null(outcome.Refusal);
            Assert.Equal((new TestRunChild(processId, start), false), Assert.Single(runner.Looks));
            _ = Assert.Single(runner.Calls);
            Assert.NotEqual(written, await File.ReadAllTextAsync(lockPath, TestContext.Current.CancellationToken), StringComparer.Ordinal);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // The lock line of Linux names the boot: a live child of this boot with its start holds the run (busy with its
    // id); the same child named in another boot is gone (a reboot may give its id and start to another process), so
    // the run goes on without a look, and kills nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_ALockNamingALiveChildWithItsStartAndABoot_IsBusyOnlyInThisBootAsync(bool thisBoot)
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the boot id of Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-lock-").FullName;
        using Process sleep = Start("sleep", "60");
        try
        {
            string start = StartOf(sleep.Id);
            string boot = (await File.ReadAllTextAsync("/proc/sys/kernel/random/boot_id", TestContext.Current.CancellationToken)).Trim();
            string other = string.Equals(boot, OtherBoot, StringComparison.Ordinal) ? OtherBoot.Replace('0', '1') : OtherBoot;
            (RunOutcome outcome, RecordingRunner runner, string lockPath, string written) =
                await RunWithLockAsync(scratch, sleep.Id, start, thisBoot ? boot : other);

            if (thisBoot)
            {
                Assert.Equal(
                    string.Create(CultureInfo.InvariantCulture, $"busy: an earlier run's tests are still running (pid {sleep.Id}); stop them or delete run.lock"),
                    outcome.Refusal?.Line);
                Assert.Equal((new TestRunChild(sleep.Id, start), true), Assert.Single(runner.Looks));
                Assert.Empty(runner.Calls);
                Assert.Equal(written, await File.ReadAllTextAsync(lockPath, TestContext.Current.CancellationToken));
            }
            else
            {
                Assert.Null(outcome.Refusal);
                Assert.Empty(runner.Looks);
                _ = Assert.Single(runner.Calls);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, TestContext.Current.CancellationToken);
            Assert.False(sleep.HasExited, "the process the lock names was killed");
        }
        finally
        {
            Stop(sleep);
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A child that ended but was never reaped (a zombie, state Z), named with its own start: it runs no more, so the
    // run takes the lock over. The zombie is a child of a `sleep` that never waits (sh starts it, then becomes the
    // sleep), so this process never reaps it.
    [Fact]
    public async Task Run_ALockNamingAZombieChild_TakesTheLockOverAndRunsAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the state of a process is read from /proc on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-lock-").FullName;
        using Process parent = Start("sh", "-c", "sleep 0.2 & exec sleep 60");
        try
        {
            int zombie = await ZombieChildOfAsync(parent.Id);
            string start = StartOf(zombie);

            (RunOutcome outcome, RecordingRunner runner, _, _) = await RunWithLockAsync(scratch, zombie, start);

            Assert.Null(outcome.Refusal);
            Assert.Equal((new TestRunChild(zombie, start), false), Assert.Single(runner.Looks));
            _ = Assert.Single(runner.Calls);
            Assert.Equal("Z", StateOf(zombie));
        }
        finally
        {
            Stop(parent);
            Directory.Delete(scratch, recursive: true);
        }
    }

    private const string OtherBoot = "00000000-0000-4000-8000-000000000000";

    // The one child of the process once it is a zombie.
    private static async Task<int> ZombieChildOfAsync(int parent)
    {
        string children = string.Create(CultureInfo.InvariantCulture, $"/proc/{parent}/task/{parent}/children");
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.Elapsed < _patience)
        {
            string[] ids = File.Exists(children)
                ? (await File.ReadAllTextAsync(children, TestContext.Current.CancellationToken)).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                : [];
            if (ids.Length is 1 && int.TryParse(ids[0], CultureInfo.InvariantCulture, out int child) && StateOf(child) is "Z")
            {
                return child;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.Fail(string.Create(CultureInfo.InvariantCulture, $"no zombie child of {parent} within {_patience.TotalSeconds} s"));
        return 0;
    }

    // The state of a process: the 3rd field of /proc/<pid>/stat, after the name in parentheses.
    private static string StateOf(int processId)
    {
        string stat = File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{processId}/stat"));
        return stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
    }

    // A run of the stand-in park whose state holds the lock of a dead run (taken at _since) that names the process;
    // the fake child writes the one result of the parked test. Also the path of the lock and the text written.
    [SupportedOSPlatform("linux")]
    private static async Task<(RunOutcome Outcome, RecordingRunner Runner, string LockPath, string Written)> RunWithLockAsync(
        string scratch, int processId, string start, string? boot = null)
    {
        RunScene scene = await RunScene.StandInAsync(scratch);
        string state = Directory.CreateDirectory(Path.Combine(scratch, "state")).FullName;
        string lockPath = Path.Combine(state, RunLock.FileName);
        string written = string.Create(
            CultureInfo.InvariantCulture, $"{new DateTimeOffset(_since):O}\n{processId} {start}{(boot is null ? string.Empty : " " + boot)}\n");
        await File.WriteAllTextAsync(lockPath, written, TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(lockPath, _since);
        RecordingRunner runner = RecordingRunner.RealLook(request =>
        {
            File.WriteAllText(request.TrxPath, TrxText.Document(TrxText.Parked("One", "Passed")));
            return new TestRunOutcome(Started: true, ExitCode: 0, Killed: false, request.TrxPath, request.LogPath);
        });
        RunOutcome outcome = await new RunExecution(runner, scene.Environment(hostPath: false), TimeProvider.System, owner: null)
            .RunAsync(
                new RunRequest("lab", scene.ParkDir, state, scene.Config, scene.Work, [RunScene.Passing], RunExecution.MinTimeoutSeconds),
                TestContext.Current.CancellationToken);
        return (outcome, runner, lockPath, written);
    }

    private static Process Start(string program, params string[] arguments)
    {
        ProcessStartInfo info = new(program) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new InvalidOperationException(program + " did not start");
    }

    // The start of a process: the 22nd field of /proc/<pid>/stat, after the name in parentheses.
    private static string StartOf(int processId)
    {
        string stat = File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{processId}/stat"));
        return stat[(stat.LastIndexOf(')') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[22 - 3];
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(_patience);
            }
        }
        catch (InvalidOperationException)
        {
            // It ended on its own.
        }
    }
}
