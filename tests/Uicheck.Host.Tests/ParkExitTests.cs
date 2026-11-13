using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Uicheck.Acuui;
using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Host.Tests;

// The M2 exit (plan, M2): the journal of the 7-step lab check parks into a test that passes on the fixture
// and fails on a stale bundle and on a broken save. The test runs the way an operator runs it: the
// Uicheck.Testing package packed by the build and pack commands of scripts/release.sh, a parkDir made from the
// shipped template outside this repository, and a child `dotnet test` in it. The children run inside the slot
// of the outer `dotnet test`; none takes a slot of its own. It starts processes, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed class ParkExitTests(LoggedInAcuuiLab fixture, ITestOutputHelper output) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Version = ParkedPackage.Version;
    private const string PackageVersion = ParkedPackage.PackageVersion;

    // A recognisable cookie value planted in the state of the login: no output of a child may hold it.
    private const string PlantedCookie = "PLANTED-COOKIE-4e7a91c2d8";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The text of the hostile journal: quotes, a backslash, a line end, the end of a comment and a bidi mark.
    private static readonly string _hostile = "Q\"uote \\ back\nnext */ end " + (char)0x202E + " bidi";

    private readonly LabHost _lab = fixture.Lab;

    private readonly string _repository = ParkedTemplate.FindRepositoryRoot();

    [Fact]
    public async Task ParkedLabCheck_FromTheShippedTemplateAndPackage_PassesThenFailsOnStaleAndBrokenSaveAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the exit test runs its children on Linux");
            return;
        }

        string scratch = Directory.CreateTempSubdirectory("uct-exit-").FullName;
        try
        {
            string parkDir = await ParkAndAcceptAsync(scratch);
            string[] labCheck = await File.ReadAllLinesAsync(
                Path.Combine(parkDir, "parked", "LabCheck.cs"), TestContext.Current.CancellationToken);
            (Dictionary<string, string?> environment, string[] secrets) = await PrepareAsync(scratch, parkDir);

            ChildRun.Result restore = await DotnetAsync(parkDir, environment, "restore", "Parked.csproj");
            Assert.True(restore.Code is 0, restore.Output);
            Assert.True(File.Exists(Path.Combine(parkDir, "packages.lock.json")), "the first restore writes the lock file");

            await HealthyAsync(parkDir, environment, secrets);
            await StaleAsync(parkDir, environment, secrets, labCheck);
            await BrokenSaveAsync(parkDir, environment, secrets, labCheck);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // The journals (the 7 steps, a hostile session) through the host, uicheck park of both into a parkDir
    // outside this repository (inside it the remote rule refuses), then the accept of the operator: the tests
    // and their baselines move from parked/pending/ to parked/. A file that does not compile stays in pending/.
    [SupportedOSPlatform("linux")]
    private async Task<string> ParkAndAcceptAsync(string scratch)
    {
        await SevenStepsAsync("exit");
        await AskOkAsync("hostile", "open", "SO301000");
        await AskOkAsync("hostile", "set", "Order.Description", _hostile);
        await AskOkAsync("hostile", "get", "Order.Description");

        string parkDir = Directory.CreateDirectory(Path.Combine(scratch, "park"), OwnerOnly).FullName;
        Assert.True(GitWorkTree.Find(parkDir) is null, "the temp directory lies inside a git work tree: " + parkDir);
        Park(parkDir, "exit", "LabCheck", shotAsserts: [7]);
        Park(parkDir, "hostile", "HostileText", shotAsserts: []);

        string pending = Path.Combine(parkDir, "parked", "pending");
        string hostileSource = await File.ReadAllTextAsync(Path.Combine(pending, "HostileText.cs"), TestContext.Current.CancellationToken);
        Assert.Contains("SetAsync(\"Order.Description\", ", hostileSource, StringComparison.Ordinal);

        string[] moved = [.. Directory.EnumerateFiles(pending).Select(file => Path.GetFileName(file))];
        Assert.Contains("LabCheck.step7.verified.png", moved, StringComparer.Ordinal);
        foreach (string name in moved)
        {
            File.Move(Path.Combine(pending, name), Path.Combine(parkDir, "parked", name));
        }

        await File.WriteAllTextAsync(
            Path.Combine(pending, "Broken.cs"),
            "#error parked/pending/ is never compiled\n",
            TestContext.Current.CancellationToken);
        return parkDir;
    }

    // The package into a folder feed, the files of the template, the config and the state the children use.
    [SupportedOSPlatform("linux")]
    private async Task<(Dictionary<string, string?> Environment, string[] Secrets)> PrepareAsync(string scratch, string parkDir)
    {
        string feed = Directory.CreateDirectory(Path.Combine(scratch, "feed")).FullName;
        await ParkedPackage.PackAsync(_repository, feed, output);

        // The five files the release ships (scripts/parked-template.sh), then the test's own nuget.config over the
        // shipped one.
        await ParkedTemplate.WriteAsync(_repository, PackageVersion, parkDir);
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "nuget.config"), ParkedPackage.OfflineConfig(feed), TestContext.Current.CancellationToken);
        string config = Directory.CreateDirectory(Path.Combine(scratch, "config")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(config, "sites.json"), ParkedPackage.SitesJson(_lab.Fixture.BaseAddress), TestContext.Current.CancellationToken);
        string[] secrets = await PlantCookieAsync();
        return (ChildEnvironment(config, Path.Combine(scratch, "nuget-packages")), secrets);
    }

    private async Task HealthyAsync(string parkDir, Dictionary<string, string?> environment, string[] secrets)
    {
        ChildRun.Result healthy = await TestAsync(parkDir, environment, secrets);
        Assert.True(healthy.Code is 0, healthy.Output);
        Assert.Contains("Passed LabCheckAsync", healthy.Output, StringComparison.Ordinal);
        Assert.Contains("Passed HostileTextAsync", healthy.Output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(parkDir, "parked", "pending", "Broken.cs")));
    }

    // A stale bundle: the step of ExpectFreshAsync fails with the stale line.
    private async Task StaleAsync(string parkDir, Dictionary<string, string?> environment, string[] secrets, string[] labCheck)
    {
        _ = await _lab.Fixture.PinShellAsync();
        try
        {
            ChildRun.Result stale = await TestAsync(parkDir, environment, secrets);
            Assert.True(stale.Code is not 0, stale.Output);
            Assert.Contains("Failed LabCheckAsync", stale.Output, StringComparison.Ordinal);
            Assert.Contains("stale=yes", stale.Output, StringComparison.Ordinal);
            Assert.Contains("LabCheck.cs:line " + LineOf(labCheck, "// step 6 cache"), stale.Output, StringComparison.Ordinal);
        }
        finally
        {
            await _lab.Fixture.ResetSwitchesAsync();
        }
    }

    // A broken save: the net step fails on the status 500.
    private async Task BrokenSaveAsync(string parkDir, Dictionary<string, string?> environment, string[] secrets, string[] labCheck)
    {
        await _lab.Fixture.BreakSaveAsync();
        try
        {
            ChildRun.Result broken = await TestAsync(parkDir, environment, secrets);
            Assert.True(broken.Code is not 0, broken.Output);
            Assert.Contains("Failed LabCheckAsync", broken.Output, StringComparison.Ordinal);
            Assert.Contains("net match 1: status", broken.Output, StringComparison.Ordinal);
            Assert.Contains("But was:  500", broken.Output, StringComparison.Ordinal);
            Assert.Contains("LabCheck.cs:line " + LineOf(labCheck, "// step 4 net"), broken.Output, StringComparison.Ordinal);
        }
        finally
        {
            await _lab.Fixture.ResetSwitchesAsync();
        }
    }

    // The 7 steps of the lab check (LabSevenStepAcuuiTests), each exit 0.
    private async Task SevenStepsAsync(string session)
    {
        await AskOkAsync(session, "open", "SO301000");
        await AskOkAsync(session, "set", "Order.Description", "lab check");
        await AskOkAsync(session, "act", "save");

        // The click answers before its request is done.
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await AskOkAsync(session, "net", "*save*", "status");
        await AskOkAsync(session, "get", "Details");
        await AskOkAsync(session, "cache");
        await AskOkAsync(session, "shot", "Order.OrderNbr");
    }

    private async Task AskOkAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command);
        Assert.True(reply.Code is 0, command[0] + ": " + reply.Line);
    }

    // uicheck park of the journal of a session: the command of the core with the layer of the site (this
    // project does not load the executable).
    private void Park(string parkDir, string session, string name, int[] shotAsserts)
    {
        Answer answer = ParkCommand.Run(new ParkArguments
        {
            Site = "lab",
            ParkDir = parkDir,
            StateDirectory = _lab.StatePath,
            JournalPath = Path.Combine(_lab.StatePath, "journal", HostPaths.SafeName(session) + ".jsonl"),
            Journal = session,
            Name = name,
            ShotAsserts = shotAsserts,
            Layer = new AcuuiLayer(),
            Version = Version,
        });
        Assert.True(answer.Code is ExitCode.Ok, answer.Line);
        Assert.Contains(" category=SO301000 repo=none", answer.Line, StringComparison.Ordinal);
    }

    // Adds a cookie with a recognisable value to the state of the login; the values of every cookie of the
    // state are the texts no output may hold.
    [SupportedOSPlatform("linux")]
    private async Task<string[]> PlantCookieAsync()
    {
        string path = _lab.Paths.StorageStatePath;
        JsonNode state = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        JsonArray cookies = state["cookies"]!.AsArray();
        cookies.Add(new JsonObject
        {
            ["name"] = "uicheck_planted",
            ["value"] = PlantedCookie,
            ["domain"] = _lab.Fixture.BaseAddress.Host,
            ["path"] = "/",
            ["expires"] = -1,
            ["httpOnly"] = true,
            ["secure"] = false,
            ["sameSite"] = "Lax",
        });
        await File.WriteAllTextAsync(path, state.ToJsonString(), TestContext.Current.CancellationToken);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return [.. cookies.Select(cookie => cookie!["value"]!.GetValue<string>()).Where(value => value.Length >= 8)];
    }

    private Dictionary<string, string?> ChildEnvironment(string config, string packages)
    {
        string browsers = ParkedPackage.BrowsersPath();
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["UICHECK_CONFIG_DIR"] = config,
            ["UICHECK_STATE_DIR"] = _lab.StatePath,
            ["UICHECK_SITE"] = null,
            ["PLAYWRIGHT_BROWSERS_PATH"] = browsers,
            ["MSBUILDDISABLENODEREUSE"] = "1",

            // The packages of the parkDir go to a global packages folder of their own: the folder of the machine
            // is a source here, and no Uicheck.Testing of an earlier run is ever taken from it.
            ["NUGET_PACKAGES"] = packages,
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
    }

    // One `dotnet test` of the parkDir; its output never holds the state directory or a cookie value.
    private async Task<ChildRun.Result> TestAsync(string parkDir, Dictionary<string, string?> environment, string[] secrets)
    {
        ChildRun.Result result = await DotnetAsync(
            parkDir, environment, "test", "Parked.csproj", "-m:1", "--logger", "console;verbosity=normal");
        Assert.DoesNotContain(_lab.StatePath, result.Output, StringComparison.Ordinal);
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, result.Output, StringComparison.Ordinal);
        }

        return result;
    }

    private async Task<ChildRun.Result> DotnetAsync(
        string directory,
        Dictionary<string, string?> environment,
        params string[] arguments) =>
        await ParkedPackage.DotnetAsync(directory, environment, output, arguments);

    // The 1-based number of the line of the parked test that ends with the comment of a step.
    private static string LineOf(string[] lines, string comment)
    {
        int index = Array.FindIndex(lines, line => line.EndsWith(comment, StringComparison.Ordinal));
        Assert.True(index >= 0, "no line ends with " + comment + ":\n" + string.Join('\n', lines));
        return (index + 1).ToString(CultureInfo.InvariantCulture);
    }
}
