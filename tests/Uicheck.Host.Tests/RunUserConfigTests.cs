using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// Cheap runs with the real child on a parkDir of the shipped template with a stand-in package and lock file: the run
// stops at its own restore (the lock file does not match the project), which is all these look at.
// - The child gets a private home in the run directory, and the restore takes its sources from the copied
//   nuget.config alone (-p:RestoreConfigFile): the user NuGet.Config of the real home of the parent is never read. A
//   user config that is no XML shows it: a restore that read it fails on it.
// - A state directory (so a copy) whose path holds a space or is long: the escaped RestoreConfigFile still names the
//   copied nuget.config, so the restore gets as far as the lock file. A path with a character MSBuild reads is
//   refused before anything (RunExecutionAnswerTests).
// It starts dotnet, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed class RunUserConfigTests(ITestOutputHelper output)
{
    // The budget of each run. What these runs look at is how far their restore gets, never the budget. Alone such a run
    // takes seconds; while the tests of the whole solution loaded the machine, one spent the shortest budget (30 s)
    // before its child started, so it ended on its timeout with no log of the child. A hang still ends in this bound.
    private const int BudgetSeconds = 300;

    [Fact]
    public async Task Run_WithABrokenUserNuGetConfigInHome_NeverReadsItAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the run test runs its children on Linux");
        string scratch = Directory.CreateTempSubdirectory("uct-cfg-").FullName;
        try
        {
            RunScene scene = await RunScene.StandInAsync(scratch);
            await File.WriteAllTextAsync(RunScene.UserConfig(scene.Home), RunScene.BrokenConfig, TestContext.Current.CancellationToken);

            (string log, RecordingRunner runner) = await RunAsync(scene, Directory.CreateDirectory(Path.Combine(scratch, "state")).FullName);

            // The broken file lies under the HOME of the parent; the child's HOME is the private one of the run.
            string run = Path.GetDirectoryName(Assert.Single(runner.Calls).Request.LogPath)!;
            Assert.Equal(scene.Home, scene.Environment(hostPath: false).Variable("HOME"));
            Assert.Equal(RunEnvironment.HomeDirectory(run), runner.Calls[0].Request.Environment["HOME"]);
            Assert.False(Directory.Exists(RunEnvironment.HomeDirectory(run)), "the private home outlived the run");
            Assert.Contains("NU1004", log, StringComparison.Ordinal);
            Assert.DoesNotContain(Path.Combine(scene.Home, ".nuget"), log, StringComparison.Ordinal);
            Assert.DoesNotContain("NuGet.Config is not valid XML", log, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Theory]
    [InlineData("s t")]
    [InlineData("s#t(u)[v]~w+x=y!z&")]
    [InlineData("state-of-a-longer-name-0123456789-0123456789")]
    public async Task Run_AStateDirectoryWithASpaceOrALongName_RestoresFromTheEscapedConfigAsync(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the run test runs its children on Linux");
        string scratch = Directory.CreateTempSubdirectory("uct-esc-").FullName;
        try
        {
            RunScene scene = await RunScene.StandInAsync(scratch);

            (string log, _) = await RunAsync(scene, Directory.CreateDirectory(Path.Combine(scratch, name)).FullName);

            Assert.Contains("NU1004", log, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // One run of the category with the real runner; the log of the run, also in the output of the test.
    private async Task<(string Log, RecordingRunner Runner)> RunAsync(RunScene scene, string state)
    {
        RecordingRunner runner = RecordingRunner.Real();
        RunOutcome outcome = await new RunExecution(runner, scene.Environment(hostPath: false), TimeProvider.System, owner: null)
            .RunAsync(
                new RunRequest("lab", scene.ParkDir, state, scene.Config, scene.Work, [RunScene.Passing], BudgetSeconds),
                TestContext.Current.CancellationToken);
        string answer = outcome.Refusal?.Line ?? "results";
        output.WriteLine(answer);

        // A run that ended before its child wrote the log (its timeout, a refusal before the child) says so with its
        // answer, not with a missing file.
        string runs = RunDirectory.RunsDirectory(state);
        string[] made = Directory.Exists(runs) ? [.. Directory.EnumerateDirectories(runs)] : [];
        Assert.True(
            made.Length is 1,
            "the run made " + made.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " run directories; it answered: " + answer);
        string logPath = Path.Combine(made[0], RunExecution.LogName);
        Assert.True(File.Exists(logPath), "the run left no " + RunExecution.LogName + "; it answered: " + answer);
        string log = await File.ReadAllTextAsync(logPath, TestContext.Current.CancellationToken);
        foreach (RecordingRunner.Call call in runner.Calls)
        {
            output.WriteLine(
                call.Request.Executable + " exit=" + call.Outcome.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " args=" + string.Join(" | ", call.Request.Arguments));
        }

        output.WriteLine(log);
        return (log, runner);
    }
}
