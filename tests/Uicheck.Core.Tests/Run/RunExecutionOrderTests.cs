using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The steps of one run, in their order, with a fake runner: the lock, dotnet, the run directory and its sweep, tmp
// the private home and the package folder for the user alone, the copy in <run>/build with its {} global.json, then
// one call per category with the exact arguments, and the TRX read; at the end the copy, tmp, live and home are gone
// while the TRX, the log and the traces stay.
public sealed class RunExecutionOrderTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly RunWorld _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    public async Task Run_TwoCategories_EachCallFindsTheLockTheSweptRunDirectoryTheFoldersAndTheCopyAsync()
    {
        string runs = RunDirectory.RunsDirectory(_world.State);
        for (int day = 1; day <= 6; day++)
        {
            _ = Directory.CreateDirectory(Path.Combine(runs, "2025010" + (char)('0' + day) + "T000000Z-1"));
        }

        ManualClock clock = new();
        FakeTestRunner runner = new((request, _) => Task.FromResult(Answer(request)))
        {
            Probe = request => Look(clock, request),
        };

        RunOutcome outcome = await _world.Execution(runner, clock).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
        const string Seen = "lock=held dotnet=stand-in run=20260101T120000Z-1 traces=yes tmp=owner home=owner plugins=owner,empty,named"
            + " packages=owner copy=Parked.csproj"
            + " global.json={\\n}\\n runs=20250103T000000Z-1,20250104T000000Z-1,20250105T000000Z-1,20250106T000000Z-1,20260101T120000Z-1";
        Assert.Equal([Seen, Seen], runner.Seen, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Run_TwoCategories_CallsOncePerCategoryWithTheExactArgumentsAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(Answer(request)));

        _ = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        string run = _world.OnlyRun();
        string copy = Path.Combine(run, "build");
        string[] common =
        [
            "test", Path.Combine(copy, "Parked.csproj"), "--nologo", "-c", "Debug", "-m:1",
        ];
        string[] tail =
        [
            "--results-directory", run, "--blame-hang-timeout", "900s", "--blame-hang-dump-type", "none", "-p:RestoreLockedMode=true", "-p:RestoreConfigFile=" + Path.Combine(copy, "nuget.config"),
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonProps=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonProps=false",
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonTargets=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonTargets=false",
            "-p:ImportUserLocationsByWildcardBeforeMicrosoftCommonCrossTargetingTargets=false",
            "-p:ImportUserLocationsByWildcardAfterMicrosoftCommonCrossTargetingTargets=false",
            "--disable-build-servers", "-noAutoResponse",
        ];
        Assert.Equal(2, runner.Requests.Count);
        Assert.Equal(
            [.. common, "--filter", "Category=SO301000", "--logger", "trx;LogFileName=SO301000.trx", .. tail],
            runner.Requests[0].Arguments,
            StringComparer.Ordinal);
        Assert.Equal(
            [.. common, "--filter", "Category=SO302000", "--logger", "trx;LogFileName=SO302000.trx", .. tail, "--no-build", "--no-restore"],
            runner.Requests[1].Arguments,
            StringComparer.Ordinal);
        foreach (TestRunRequest request in runner.Requests)
        {
            Assert.Equal(_world.Dotnet, request.Executable);
            Assert.Equal(copy, request.WorkingDirectory);
            Assert.Equal(Path.Combine(run, "dotnet.log"), request.LogPath);
            Assert.Equal(RunEnvironment.For(_world.Environment, _world.Request(), run, _world.Dotnet), request.Environment);
            Assert.Equal(_world.Bin, request.Environment["DOTNET_ROOT"]);
            Assert.Equal(Path.Combine(run, "home"), request.Environment["HOME"]);
            Assert.Equal(Path.Combine(run, "home"), request.Environment["DOTNET_CLI_HOME"]);
            Assert.Equal(Path.Combine(run, "home", "nuget-plugins"), request.Environment["NUGET_PLUGIN_PATHS"]);
        }

        Assert.Equal(Path.Combine(run, "SO301000.trx"), runner.Requests[0].TrxPath);
        Assert.Equal(Path.Combine(run, "SO302000.trx"), runner.Requests[1].TrxPath);
    }

    // The budget of the run is the hang limit of each child.
    [Fact]
    public async Task Run_ABudget_IsTheHangLimitOfEachCallAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(Answer(request)));

        _ = await _world.Execution(runner).RunAsync(_world.Request(timeoutSeconds: 120), TestContext.Current.CancellationToken);

        Assert.Equal(2, runner.Requests.Count);
        Assert.All(runner.Requests, request =>
        {
            int hang = request.Arguments.ToList().IndexOf("--blame-hang-timeout");
            Assert.Equal(["120s", "--blame-hang-dump-type", "none"], request.Arguments.Skip(hang + 1).Take(3), StringComparer.Ordinal);
        });
    }

    [Fact]
    public async Task Run_TwoCategories_ReadsEachTrxThenDeletesTheCopyAndTmpButKeepsTrxLogAndTracesAsync()
    {
        FakeTestRunner runner = new((request, _) => Task.FromResult(Answer(request)));

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        string run = _world.OnlyRun();
        Assert.Null(outcome.Refusal);
        Assert.Equal(["SO301000", "SO302000"], outcome.Categories.Select(category => category.Category), StringComparer.Ordinal);
        Assert.Equal(
            ["One:Passed", "Two:Failed:boom"],
            outcome.Categories.Select(category => Describe(Assert.Single(category.Results))),
            StringComparer.Ordinal);
        Assert.Equal(RunDirectory.TracesDirectory(run), outcome.TracesDirectory);
        Assert.Equal(TimeSpan.Zero, outcome.Elapsed);

        Assert.False(Directory.Exists(Path.Combine(run, "build")));
        Assert.False(Directory.Exists(Path.Combine(run, "tmp")));
        Assert.False(Directory.Exists(Path.Combine(run, "home")));
        Assert.False(Directory.Exists(Path.Combine(run, "live")));
        Assert.True(File.Exists(Path.Combine(run, "SO301000.trx")));
        Assert.True(File.Exists(Path.Combine(run, "SO302000.trx")));
        Assert.True(File.Exists(Path.Combine(run, "dotnet.log")));
        Assert.True(File.Exists(Path.Combine(run, "traces", "Two.TwoAsync.zip")));
        Assert.True(Directory.Exists(RunEnvironment.PackagesDirectory(_world.State)));
    }

    // The hang limit turns on the blame collector, whose test platform leaves the attachment folder of its session,
    // named by a GUID, in the results directory (the run directory): it does not outlive the run. A folder of another
    // name stays, and a GUID link (Unix) is neither followed nor deleted through.
    [Fact]
    public async Task Run_AGuidFolderTheTestPlatformLeavesInTheRunDirectory_IsGoneAfterTheRunAsync()
    {
        const string Session = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
        const string LinkSession = "7c9e6679-7425-40de-944b-e07fc1f90ae7";
        string outside = Directory.CreateDirectory(Path.Combine(_world.Park.Root, "outside")).FullName;
        await File.WriteAllTextAsync(Path.Combine(outside, "keep"), "keep", TestContext.Current.CancellationToken);
        FakeTestRunner runner = new(request =>
        {
            string run = Path.GetDirectoryName(request.LogPath)!;
            string attachments = Directory.CreateDirectory(Path.Combine(run, Session, "In")).FullName;
            File.WriteAllText(Path.Combine(attachments, "Sequence_1.xml"), "<sequence/>");
            _ = Directory.CreateDirectory(Path.Combine(run, "other"));
            if (!OperatingSystem.IsWindows() && !Directory.Exists(Path.Combine(run, LinkSession)))
            {
                _ = Directory.CreateSymbolicLink(Path.Combine(run, LinkSession), outside);
            }

            return Answer(request);
        });

        RunOutcome outcome = await _world.Execution(runner).RunAsync(_world.Request(), TestContext.Current.CancellationToken);

        string run = _world.OnlyRun();
        Assert.Null(outcome.Refusal);
        Assert.Equal(2, runner.Requests.Count);
        Assert.False(Directory.Exists(Path.Combine(run, Session)));
        Assert.True(Directory.Exists(Path.Combine(run, "other")));
        Assert.True(File.Exists(Path.Combine(run, "SO301000.trx")));
        Assert.True(File.Exists(Path.Combine(outside, "keep")));
        Assert.True(OperatingSystem.IsWindows() || new DirectoryInfo(Path.Combine(run, LinkSession)).LinkTarget is not null);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(7201)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Run_ABudgetOutsideItsRange_ThrowsBeforeAnythingAsync(int seconds)
    {
        FakeTestRunner runner = FakeTestRunner.Passing();

        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await _world.Execution(runner).RunAsync(_world.Request(seconds), TestContext.Current.CancellationToken));

        Assert.Empty(runner.Requests);
        Assert.False(File.Exists(Path.Combine(_world.State, RunLock.FileName)));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(7200)]
    public async Task Run_ABudgetAtTheEndsOfItsRange_RunsAsync(int seconds)
    {
        RunOutcome outcome = await _world.Execution(FakeTestRunner.Passing()).RunAsync(_world.Request(seconds), TestContext.Current.CancellationToken);

        Assert.Null(outcome.Refusal);
    }

    // A passing result for the first category, a failing one (with a trace) for the second; a line in the log.
    private static TestRunOutcome Answer(TestRunRequest request)
    {
        FakeTestRunner.Log(request, "log of " + Path.GetFileName(request.TrxPath) + "\n");
        if (request.TrxPath.EndsWith("SO301000.trx", StringComparison.Ordinal))
        {
            return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("One", "Passed"));
        }

        string traces = request.Environment[RunEnvironment.TraceDirectoryVariable];
        File.WriteAllText(Path.Combine(traces, "Two.TwoAsync.zip"), "zip");

        // What a child leaves in the live trace and its home: neither outlives the run.
        string live = Directory.CreateDirectory(RunDirectory.LiveDirectory(Path.GetDirectoryName(request.LogPath)!)).FullName;
        File.WriteAllText(Path.Combine(live, "network.json"), "cookies");
        File.WriteAllText(Path.Combine(request.Environment["HOME"], ".netrc"), "secret");
        return FakeTestRunner.WriteTrx(request, FakeTestRunner.Result("Two", "Failed", "boom"));
    }

    private static string Describe(TrxResult result) =>
        result.Name + ":" + result.Outcome + (result.Message is null ? string.Empty : ":" + result.Message);

    // What a call finds: the lock held by the run, the stand-in dotnet, the new run directory with its traces, tmp
    // and the package folder for the user alone, the copy in <run>/build, and the runs the sweep kept.
    private string Look(ManualClock clock, TestRunRequest request)
    {
        using RunLock? other = RunLock.TryAcquire(_world.State, clock);
        string run = Path.GetDirectoryName(request.LogPath)!;
        string copy = Path.Combine(run, "build");
        string plugins = Path.Combine(run, "home", "nuget-plugins");
        string runs = string.Join(',', Directory.GetDirectories(RunDirectory.RunsDirectory(_world.State))
            .Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal));
        return "lock=" + (other is null ? "held" : "free")
            + " dotnet=" + (request.Executable == _world.Dotnet ? "stand-in" : request.Executable)
            + " run=" + Path.GetFileName(run)
            + " traces=" + (Directory.Exists(RunDirectory.TracesDirectory(run)) ? "yes" : "no")
            + " tmp=" + Mode(Path.Combine(run, "tmp"))
            + " home=" + Mode(Path.Combine(run, "home"))
            + " plugins=" + Mode(plugins)
            + (Directory.Exists(plugins) && !Directory.EnumerateFileSystemEntries(plugins).Any() ? ",empty" : ",not-empty")
            + (string.Equals(request.Environment.GetValueOrDefault("NUGET_PLUGIN_PATHS"), plugins, StringComparison.Ordinal) ? ",named" : ",not-named")
            + " packages=" + Mode(RunEnvironment.PackagesDirectory(_world.State))
            + " copy=" + string.Join(',', Directory.GetFiles(copy, "*.csproj").Select(file => Path.GetFileName(file)))
            + " global.json=" + (File.Exists(Path.Combine(copy, "global.json"))
                ? File.ReadAllText(Path.Combine(copy, "global.json")).Replace("\n", "\\n", StringComparison.Ordinal)
                : "missing")
            + " runs=" + runs;
    }

    // "owner" for a directory of the user alone (Windows: there), else its mode or "missing".
    private static string Mode(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return "missing";
        }

        if (OperatingSystem.IsWindows())
        {
            return "owner";
        }

        UnixFileMode mode = File.GetUnixFileMode(directory);
        return mode == OwnerOnly ? "owner" : mode.ToString();
    }
}
