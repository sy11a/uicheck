using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Run;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck run` through the entry point, in a sandbox, with a fake host of the site in this process (FakeHost: the real
// pipe, a scripted open and cache). The run takes its lock, then asks the stale check (cache clear, then open and
// cache expect per target), then looks for dotnet: the sandbox runs with an empty PATH and no DOTNET_HOST_PATH, so a
// run that passed the stale check is refused there ("no dotnet") before anything is made. That line shows the stale
// check let the run go on. A fake host runs in every test that could reach the stale check, so no host process is ever
// started from here. The console and the environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class RunCommandTests
{
    private const string Version = "1.2.3";

    private const string Stale1 = "build=p\"8\" page=p\"7\" stale=yes from_cache=yes transfer=0 delivery=cache";

    private const string ParkName = "park-run";

    private const string GoOn = RunAnswer.NoDotnet;

    private const string Clear = "run-check cache clear blank";

    // The sites of the sandbox: lab (acuui, the parkDir), nopark (acuui, no parkDir), plain (no layer, the parkDir),
    // file (a parkDir that is a file), missing (a parkDir that is not there). A relative parkDir never loads.
    private static void WriteSites(CliSandbox sandbox, string parkDir)
    {
        static string Site(string name, string? layer, string? park)
        {
            return "\"" + name + "\": { \"baseUrl\": \"http://127.0.0.1:5000/\","
                + (layer is null ? string.Empty : " \"layer\": \"" + layer + "\",")
                + (park is null ? string.Empty : " \"parkDir\": " + JsonSerializer.Serialize(park) + ",")
                + " \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }";
        }

        sandbox.WriteSites("{ \"sites\": { "
            + string.Join(
                ", ",
                Site("lab", "acuui", parkDir),
                Site("nopark", "acuui", park: null),
                Site("plain", layer: null, parkDir),
                Site("file", "acuui", Path.Combine(sandbox.Root, "afile")),
                Site("missing", "acuui", Path.Combine(sandbox.Root, "nosuch")))
            + " } }");
    }

    // A parkDir that passes the guards: the template, a lock file, the package, two accepted tests (SO301000, SO302000)
    // with a baseline, and a pending file that does not compile.
    private static string MakeParkDir(CliSandbox sandbox, bool parked = true, bool pending = true, string parkName = ParkName)
    {
        string park = Path.Combine(sandbox.Root, parkName);
        _ = Directory.CreateDirectory(park);
        foreach (string name in ParkedTemplateText.FileNames)
        {
            File.WriteAllText(Path.Combine(park, name), ParkedTemplateText.Text(name, Version));
        }

        File.WriteAllText(Path.Combine(park, "packages.lock.json"), "{\n  \"version\": 1,\n  \"dependencies\": {}\n}\n");
        _ = Directory.CreateDirectory(Path.Combine(park, "packages"));
        File.WriteAllBytes(Path.Combine(park, "packages", "Uicheck.Testing." + Version + ".nupkg"), [0x50, 0x4B, 3, 4, 1]);
        if (parked)
        {
            _ = Directory.CreateDirectory(Path.Combine(park, "parked"));
            File.WriteAllText(Path.Combine(park, "parked", "LabCheck.cs"), Parked("LabCheck", "SO301000"));
            File.WriteAllText(Path.Combine(park, "parked", "Other.cs"), Parked("Other", "SO302000"));
            File.WriteAllBytes(Path.Combine(park, "parked", "LabCheck.step7.verified.png"), [0x89, 0x50, 0x4E, 0x47]);
            if (pending)
            {
                _ = Directory.CreateDirectory(Path.Combine(park, "parked", "pending"));
                File.WriteAllText(Path.Combine(park, "parked", "pending", "Broken.cs"), "#error pending is never compiled\n");
            }
        }

        return park;
    }

    private static string Parked(string name, string category) =>
        "namespace Parked;\n\n[TestFixture]\n[Category(\"" + category + "\")]\npublic sealed class " + name + " : ParkedTest\n{\n}\n";

    // A sandbox with its state directory, the sites and the parkDir; its runs find no dotnet (an empty folder is the
    // whole search path).
    private static (CliSandbox Sandbox, string Park) World(bool parked = true, bool pending = true, string name = ParkName)
    {
        CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        string park = MakeParkDir(sandbox, parked, pending, name);
        WriteSites(sandbox, park);
        sandbox.Variables[DotnetLocator.PathVariable] = Directory.CreateDirectory(Path.Combine(sandbox.Root, "nobin")).FullName;
        sandbox.Variables[DotnetLocator.HostPathVariable] = null;
        return (sandbox, park);
    }

    private static (int Code, string Line) Run(CliSandbox sandbox, params string[] arguments)
    {
        (int exitCode, string output, string error) = sandbox.Run(["run", .. arguments]);
        Assert.Empty(error);
        return (exitCode, output.TrimEnd('\n'));
    }

    // The requests of a stale check that cleared its context and checked each screen, in the session run-check.
    private static string[] Checked(params string[] screens) =>
        [Clear, .. screens.SelectMany(screen => new[] { "run-check open " + screen, "run-check cache expect " + screen })];

    // Nothing of a run was made in the state directory of any site: no runs/, no run lock (the run ended before it took
    // one).
    private static void AssertNothingBuilt(CliSandbox sandbox)
    {
        foreach (string state in Directory.EnumerateDirectories(sandbox.StateRoot))
        {
            Assert.False(Directory.Exists(RunDirectory.RunsDirectory(state)), "a run directory was made");
            Assert.False(File.Exists(Path.Combine(state, RunLock.FileName)), "the run lock was taken");
        }
    }

    // A run that ended under its lock (in or right after the stale check) made nothing either: no runs/, and the lock
    // it took (in the state directory of lab) is free again.
    private static void AssertNothingBuiltLockFree(CliSandbox sandbox)
    {
        foreach (string state in Directory.EnumerateDirectories(sandbox.StateRoot))
        {
            Assert.False(Directory.Exists(RunDirectory.RunsDirectory(state)), "a run directory was made");
        }

        using RunLock? again = RunLock.TryAcquire(sandbox.StateOf("lab"), TimeProvider.System);
        Assert.NotNull(again);
    }

    // Every entry under a folder, one line each in the order of its relative path: a link and its target, else the size
    // and the SHA-256 of a file, else "dir"; then its mode.
    private static string Snapshot(string root)
    {
        return string.Join(
            '\n',
            Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Append(root)
                .Select(path => Path.GetRelativePath(root, path) + " " + Describe(path)
                    + (OperatingSystem.IsWindows() ? string.Empty : " " + File.GetUnixFileMode(path).ToString()))
                .Order(StringComparer.Ordinal));
    }

    private static string Describe(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.LinkTarget is { } target)
        {
            return "link " + target;
        }

        return info is FileInfo file
            ? string.Create(CultureInfo.InvariantCulture, $"file {file.Length} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}")
            : "dir";
    }

    [Theory]
    [InlineData]
    [InlineData("--screens", "SO301000", "--all")]
    [InlineData("--allow-stale")]
    [InlineData("--timeout-seconds", "60")]
    public async Task Run_NeitherOrBothOfScreensAndAll_IsUsageAndAsksNothingAsync(params string[] arguments)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, ["--site", "lab", .. arguments]);

            Assert.Equal((2, "run takes --screens or --all"), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    [Theory]
    [InlineData("29")]
    [InlineData("7201")]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Run_ATimeoutOutsideTheRange_IsUsageWithTheRangeLineAsync(string seconds)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000", "--timeout-seconds", seconds);

            Assert.Equal((2, "--timeout-seconds must be between 30 and 7200"), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    // The edges of the range are taken: the run goes on to the next check (the site has no parkDir).
    [Theory]
    [InlineData("30")]
    [InlineData("7200")]
    public void Run_TheEdgesOfTheTimeoutRange_AreTaken(string seconds)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            (int code, string line) = Run(sandbox, "--site", "nopark", "--screens", "SO301000", "--timeout-seconds", seconds);

            Assert.Equal((2, "no parkDir for site nopark"), (code, line));
        }
    }

    [Fact]
    public void Run_ATimeoutThatIsNoNumber_IsAUsageErrorOnStderr()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            (int code, string output, string error) = sandbox.Run("run", "--site", "lab", "--screens", "SO301000", "--timeout-seconds", "ten");

            Assert.Equal(2, code);
            Assert.Empty(output);
            Assert.NotEmpty(error.Trim());
        }
    }

    [Theory]
    [InlineData("nopark")]
    [InlineData("ghost")]
    public void Run_ASiteWithoutAParkDir_IsUsageWithTheNoParkDirLine(string site)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            (int screensCode, string screensLine) = Run(sandbox, "--site", site, "--screens", "SO301000");
            (int allCode, string allLine) = Run(sandbox, "--site", site, "--all");

            // A site without a profile has no layer: --screens is refused before the parkDir is looked for.
            Assert.Equal(
                (2, site is "ghost" ? "--screens needs a site layer: use --all" : "no parkDir for site " + site),
                (screensCode, screensLine));
            Assert.Equal((2, "no parkDir for site " + site), (allCode, allLine));
            AssertNothingBuilt(sandbox);
        }
    }

    [Theory]
    [InlineData("x;y")]
    [InlineData("SO301000,x;y")]
    [InlineData("SO301000,,SO302000")]
    [InlineData("so301000")]
    [InlineData("SO301000 --all")]
    public async Task Run_ABadScreen_IsUsageWithTheQuotedItemAsync(string screens)
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            string bad = screens.Split(',').Select(item => item.Trim()).First(item => item is not "SO301000" and not "SO302000");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", screens);

            Assert.Equal((2, RunAnswer.BadScreen(bad)), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
            Assert.Equal(before, Snapshot(park));
        }
    }

    // A bad screen is refused before the parkDir is looked for.
    [Fact]
    public void Run_ABadScreenOnASiteWithoutAParkDir_IsTheBadScreenLine()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            (int code, string line) = Run(sandbox, "--site", "nopark", "--screens", "x;y");

            Assert.Equal((2, "bad screen: p\"x;y\""), (code, line));
        }
    }

    [Fact]
    public async Task Run_MoreThan20Screens_IsUsageAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            string screens = string.Join(',', Enumerable.Range(1, 21).Select(index => string.Create(CultureInfo.InvariantCulture, $"SO3{index:00}000")));

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", screens);

            Assert.Equal((2, "too many screens: at most 20"), (code, line));
            Assert.Empty(host.Requests);
        }
    }

    [Fact]
    public async Task Run_ScreensOnASiteWithoutAParkLayer_IsUsageAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("plain"), "plain");

            (int code, string line) = Run(sandbox, "--site", "plain", "--screens", "SO301000");

            Assert.Equal((2, "--screens needs a site layer: use --all"), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    [Theory]
    [InlineData("file", "parkDir refused: not a directory")]
    [InlineData("missing", "parkDir refused: does not exist")]
    public async Task Run_ARefusedParkDir_IsUsageWithTheReasonAsync(string site, string expected)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await File.WriteAllTextAsync(Path.Combine(sandbox.Root, "afile"), "x", TestContext.Current.CancellationToken);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf(site), site);

            (int code, string line) = Run(sandbox, "--site", site, "--screens", "SO301000");

            Assert.Equal((2, expected), (code, line));
            Assert.Empty(host.Requests);
            Assert.False(Directory.Exists(Path.Combine(sandbox.Root, "nosuch")));
            AssertNothingBuilt(sandbox);
        }
    }

    // --all on a parkDir without parked/: nothing to run, and parked/ is not made.
    [Fact]
    public async Task Run_AllWithoutParked_IsNoParkedTestAndMakesNothingAsync()
    {
        (CliSandbox sandbox, string park) = World(parked: false);
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--all");

            Assert.Equal((2, "no parked test in: parked"), (code, line));
            Assert.Empty(host.Requests);
            Assert.False(Directory.Exists(Path.Combine(park, "parked")));
            AssertNothingBuilt(sandbox);
        }
    }

    // The test project is checked before the host is asked.
    [Fact]
    public async Task Run_ATestProjectTheGuardRefuses_IsRefusedBeforeTheHostIsAskedAsync()
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            File.Delete(Path.Combine(park, "Parked.csproj"));
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal(2, code);
            Assert.True(line == RunAnswer.NoTestProject || line.StartsWith("test project refused: ", StringComparison.Ordinal), line);
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    // Fresh: the context of the session run-check cleared, each screen opened and asked for its target there, then the
    // run goes on (here to the refusal of RunExecution for want of dotnet, which makes nothing).
    [Fact]
    public async Task Run_FreshScreens_AreCheckedInRunCheckThenTheRunGoesOnAsync()
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000, SO302000,SO301000");

            Assert.Equal((2, GoOn), (code, line));
            Assert.Equal(Checked("SO301000", "SO302000"), host.Requests);
            AssertNothingBuiltLockFree(sandbox);
            Assert.Equal(before, Snapshot(park));
        }
    }

    // A path MSBuild would read is refused under the new order too, before the lock and before the host is asked.
    [Fact]
    public async Task Run_AParkDirWithAnMsBuildCharacter_IsRefusedBeforeTheLockAndTheStaleCheckAsync()
    {
        (CliSandbox sandbox, _) = World(name: "park@run");
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal((2, RunAnswer.PathRefused), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    // The page of a screen left it by the time its build was judged: the fixed line of that screen, exit 3, nothing
    // built, and the screens after it are not asked.
    [Fact]
    public async Task Run_APageThatLeftItsScreen_IsStaleCheckFailedExit3AndNothingIsBuiltAsync()
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            _ = host.Left.Add("SO301000");

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000,SO302000");

            Assert.Equal((3, "stale check failed: the page left SO301000"), (code, line));
            Assert.Equal(Checked("SO301000"), host.Requests);
            AssertNothingBuiltLockFree(sandbox);
            Assert.Equal(before, Snapshot(park));
        }
    }

    // A clear that fails ends the run with its line before any screen is opened.
    [Fact]
    public async Task Run_AClearThatFails_EndsWithItsLineAndNothingIsBuiltAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            host.Clear = new Answer("cache clear needs chromium", ExitCode.Unavailable);

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal((3, "cache clear needs chromium"), (code, line));
            Assert.Equal([Clear], host.Requests);
            AssertNothingBuiltLockFree(sandbox);
        }
    }

    // The run lock is taken before the stale check and held through it: a second run started while the first one's
    // open is in the host answers busy, asks the host nothing, and the first one goes on.
    [Fact]
    public async Task Run_ASecondRunDuringTheStaleCheck_AnswersBusyAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            List<(int Code, string Out, string Error)> seconds = [];
            host.DuringOpen = _ => seconds.Add(sandbox.Run("run", "--site", "lab", "--screens", "SO302000"));

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal((2, GoOn), (code, line));
            (int secondCode, string secondOut, string secondError) = Assert.Single(seconds);
            Assert.Equal(4, secondCode);
            Assert.StartsWith("busy: run since ", secondOut, StringComparison.Ordinal);
            Assert.Empty(secondError);
            Assert.Equal(Checked("SO301000"), host.Requests);
            AssertNothingBuiltLockFree(sandbox);
        }
    }

    // The stale check spends the budget of the run: a host that answers slower than the budget is the timeout line,
    // exit 4, without "; killed" (nothing was started), and nothing is built. It waits the 30 s of the smallest budget.
    [Fact]
    public async Task Run_TheBudgetSpentInTheStaleCheck_IsTheTimeoutLineAndNothingIsBuiltAsync()
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            host.Delay = TimeSpan.FromSeconds(33);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000", "--timeout-seconds", "30");

            Assert.Equal((4, "timeout: run after 30s, 0 of 0 tests done"), (code, line));
            Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(29), TimeSpan.FromSeconds(33));
            Assert.Equal([Clear], host.Requests);
            AssertNothingBuiltLockFree(sandbox);
            Assert.Equal(before, Snapshot(park));
        }
    }

    // --allow-stale is typed at a terminal: with the standard input redirected (as it is under the test runner) it is
    // refused before the host is asked.
    [Fact]
    public async Task Run_AllowStaleWithoutATerminal_IsUsageAndAsksNothingAsync()
    {
        Assert.SkipUnless(Console.IsInputRedirected, "the standard input of the test process is a terminal here");
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            host.Caches["SO302000"] = new Answer(Stale1, ExitCode.CheckFalse);

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000,SO302000", "--allow-stale");

            Assert.Equal((2, "--allow-stale needs a terminal"), (code, line));
            Assert.Empty(host.Requests);
            AssertNothingBuilt(sandbox);
        }
    }

    // The session of the stale check is the run's alone: no other command may name it, in any case.
    [Theory]
    [InlineData("open", "run-check")]
    [InlineData("cache", "run-check")]
    [InlineData("get", "RUN-CHECK")]
    [InlineData("ping", "Run-Check")]
    public async Task AnotherCommand_WithTheSessionRunCheck_IsBadSessionNameAsync(string command, string session)
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            string[] rest = command switch
            {
                "open" => ["SO301000"],
                "get" => ["Order.Status"],
                _ => [],
            };

            (int code, string output, string error) = sandbox.Run([command, .. rest, "--site", "lab", "--session", session]);

            Assert.Equal(2, code);
            Assert.Empty(output);
            Assert.Equal("bad session name", error.Trim());
            Assert.Empty(host.Requests);
        }
    }

    // Any other session name still reaches the host.
    [Fact]
    public async Task AnotherCommand_WithASessionThatOnlyLooksLikeRunCheck_ReachesTheHostAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string output, string error) = sandbox.Run("open", "SO301000", "--site", "lab", "--session", "run-check2");

            Assert.Equal((0, "SO301000 loaded"), (code, output.TrimEnd('\n')));
            Assert.Empty(error);
            Assert.Equal(["run-check2 open SO301000"], host.Requests);
        }
    }

    // --all takes the categories of parked/ (never pending/) and checks each.
    [Fact]
    public async Task Run_All_ChecksTheCategoriesOfParkedAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");

            (int code, string line) = Run(sandbox, "--site", "lab", "--all");

            Assert.Equal((2, GoOn), (code, line));
            Assert.Equal(Checked("SO301000", "SO302000"), host.Requests);
        }
    }

    // One stale of two: the stale answer with that screen, exit 1, and nothing built.
    [Fact]
    public async Task Run_OneStaleScreenOfTwo_IsTheStaleAnswerAndNothingIsBuiltAsync()
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            host.Caches["SO302000"] = new Answer(Stale1, ExitCode.CheckFalse);

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000,SO302000");

            Assert.Equal(1, code);
            Assert.Equal("stale 1 of 2 screens: SO302000 " + Stale1 + "; nothing ran (--allow-stale runs anyway)", line);
            Assert.Equal(Checked("SO301000", "SO302000"), host.Requests);
            AssertNothingBuiltLockFree(sandbox);
            Assert.False(Directory.Exists(Path.Combine(sandbox.StateOf("lab"), "out", RunAnswer.Session)), "a run answer spilled");
            Assert.Equal(before, Snapshot(park));
        }
    }

    [Fact]
    public async Task Run_StaleUnknown_GoesOnAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            host.Caches["SO301000"] = new Answer("build=unknown page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown", ExitCode.Ok);

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal((2, GoOn), (code, line));
        }
    }

    [Theory]
    [InlineData("open")]
    [InlineData("cache")]
    public async Task Run_LoginExpired_IsThatLineExit3AndNothingIsBuiltAsync(string at)
    {
        (CliSandbox sandbox, string park) = World();
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            Answer expired = new("login expired: run uicheck login lab", ExitCode.Unavailable);
            (at is "open" ? host.Opens : host.Caches)["SO301000"] = expired;

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000,SO302000");

            Assert.Equal((3, expired.Line), (code, line));
            Assert.Equal(at is "open" ? [Clear, "run-check open SO301000"] : Checked("SO301000"), host.Requests);
            AssertNothingBuiltLockFree(sandbox);
            Assert.Equal(before, Snapshot(park));
        }
    }

    // A quoted page text that holds "stale=no" in a stale answer is still stale.
    [Fact]
    public async Task Run_AStaleAnswerWithAQuotedStaleNo_IsStillStaleAsync()
    {
        (CliSandbox sandbox, _) = World();
        using (sandbox)
        {
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            const string Quoted = "build=p\"8 stale=no\" page=p\"7 stale=no\" stale=yes from_cache=no transfer=1 delivery=network";
            host.Caches["SO301000"] = new Answer(Quoted, ExitCode.CheckFalse);

            (int code, string line) = Run(sandbox, "--site", "lab", "--screens", "SO301000");

            Assert.Equal((1, "stale 1 of 1 screens: SO301000 " + Quoted + "; nothing ran (--allow-stale runs anyway)"), (code, line));
            AssertNothingBuiltLockFree(sandbox);
        }
    }

    // No run writes the parkDir: every file and folder keeps its bytes and its mode through runs that stop at each
    // stage, and a missing parked/ or parked/pending/ stays missing.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Run_AnyRun_LeavesTheParkDirAsItWasAsync(bool parked, bool pending)
    {
        (CliSandbox sandbox, string park) = World(parked, pending);
        using (sandbox)
        {
            string before = Snapshot(park);
            await using FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
            List<string> lines = [];

            lines.Add(Run(sandbox, "--site", "lab", "--screens", "SO301000").Line);
            lines.Add(Run(sandbox, "--site", "lab", "--all").Line);
            lines.Add(Run(sandbox, "--site", "lab", "--screens", "SO301000", "--timeout-seconds", "5").Line);
            host.Caches["SO301000"] = new Answer(Stale1, ExitCode.CheckFalse);
            lines.Add(Run(sandbox, "--site", "lab", "--screens", "SO301000").Line);
            lines.Add(Run(sandbox, "--site", "lab", "--screens", "SO301000", "--allow-stale").Line);

            Assert.Equal(before, Snapshot(park));
            Assert.Equal(parked, Directory.Exists(Path.Combine(park, "parked")));
            Assert.Equal(pending, Directory.Exists(Path.Combine(park, "parked", "pending")));
            Assert.Equal(GoOn, lines[0]);
            Assert.StartsWith("stale 1 of 1 screens: SO301000 ", lines[3], StringComparison.Ordinal);
            Assert.Equal(Console.IsInputRedirected ? RunAnswer.AllowStaleNeedsTerminal : GoOn, lines[4]);
            AssertNothingBuiltLockFree(sandbox);
        }
    }
}
