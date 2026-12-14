using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using Uicheck.Acuui;
using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Run;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Host.Tests;

// The world of the end-to-end test of `uicheck run` (RunExitTests): the journal of the 7-step lab check through the
// host, `uicheck park` of it into a parkDir outside this repository, the accept of the operator (the test and its
// baselines move from parked/pending/ to parked/; a file that does not compile is left in pending/), the shipped
// template with the Uicheck.Testing package just packed in packages/, one restore into the package folder of the site,
// the sites.json of the lab with the parkDir, and a planted cookie in the state of the login.
internal sealed record RunExitScene(string Scratch, string ParkDir, string Config, string Work, string[] Secrets)
{
    public const string Screen = "SO301000";

    // A recognisable cookie value planted in the state of the login: no answer may hold it.
    private const string PlantedCookie = "PLANTED-COOKIE-m3exit-5b1f0c77";

    private const string Session = "m3exit";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [SupportedOSPlatform("linux")]
    public static async Task<RunExitScene> PrepareAsync(LabHost lab, string scratch, ITestOutputHelper output)
    {
        string parkDir = await ParkAndAcceptAsync(lab, scratch);
        string repository = ParkedTemplate.FindRepositoryRoot();
        string feed = Directory.CreateDirectory(Path.Combine(scratch, "feed")).FullName;
        await ParkedPackage.PackAsync(repository, feed, output);
        await ParkedTemplate.WriteAsync(repository, ParkedPackage.PackageVersion, parkDir);
        string packages = Directory.CreateDirectory(Path.Combine(parkDir, "packages")).FullName;
        File.Copy(Path.Combine(feed, ParkedPackage.FileName), Path.Combine(packages, ParkedPackage.FileName));
        await RestoreAsync(lab, parkDir, packages, output);

        string config = Directory.CreateDirectory(Path.Combine(scratch, "config")).FullName;
        string origin = lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);
        await File.WriteAllTextAsync(
            Path.Combine(config, "sites.json"),
            "{ \"sites\": { \"lab\": { \"baseUrl\": \"" + origin + "\", \"layer\": \"acuui\"" + BundledBrowser.ChannelJson() + ", \"parkDir\": " + JsonSerializer.Serialize(parkDir) + ","
            + " \"loginUrl\": \"/__login/auto\", \"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" } } } }",
            TestContext.Current.CancellationToken);
        string work = Directory.CreateDirectory(Path.Combine(scratch, "work")).FullName;
        string[] secrets = await PlantCookieAsync(lab);
        return new RunExitScene(scratch, parkDir, config, work, secrets);
    }

    [SupportedOSPlatform("linux")]
    private static async Task<string> ParkAndAcceptAsync(LabHost lab, string scratch)
    {
        await SevenStepsAsync(lab);
        string parkDir = Directory.CreateDirectory(Path.Combine(scratch, "park"), OwnerOnly).FullName;
        Assert.True(GitWorkTree.Find(parkDir) is null, "the temp directory lies inside a git work tree: " + parkDir);
        Answer parked = ParkCommand.Run(new ParkArguments
        {
            Site = "lab",
            ParkDir = parkDir,
            StateDirectory = lab.StatePath,
            JournalPath = Path.Combine(lab.StatePath, "journal", HostPaths.SafeName(Session) + ".jsonl"),
            Journal = Session,
            Name = "LabCheck",
            ShotAsserts = [7],
            Layer = new AcuuiLayer(),
            Version = ParkedPackage.Version,
        });
        Assert.True(parked.Code is ExitCode.Ok, parked.Line);
        Assert.Contains(" category=SO301000 repo=none", parked.Line, StringComparison.Ordinal);

        string pending = Path.Combine(parkDir, "parked", "pending");
        string[] moved = [.. Directory.EnumerateFiles(pending).Select(file => Path.GetFileName(file))];
        Assert.Contains("LabCheck.step7.verified.png", moved, StringComparer.Ordinal);
        foreach (string name in moved)
        {
            File.Move(Path.Combine(pending, name), Path.Combine(parkDir, "parked", name));
        }

        await File.WriteAllTextAsync(Path.Combine(pending, "Broken.cs"), "#error parked/pending/ is never compiled\n", TestContext.Current.CancellationToken);
        return parkDir;
    }

    // One restore with the offline config of the test (no network here) into the package folder the run uses, then the
    // shipped nuget.config again, which the guard of the run checks (as RunScene does).
    private static async Task RestoreAsync(LabHost lab, string parkDir, string packages, ITestOutputHelper output)
    {
        string nugetConfig = Path.Combine(parkDir, "nuget.config");
        string shipped = await File.ReadAllTextAsync(nugetConfig, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(nugetConfig, ParkedPackage.OfflineConfig(packages), TestContext.Current.CancellationToken);
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = RunEnvironment.PackagesDirectory(lab.StatePath),
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        ChildRun.Result restore = await ParkedPackage.DotnetAsync(parkDir, environment, output, "restore", "Parked.csproj");
        Assert.True(restore.Code is 0, restore.Output);
        await File.WriteAllTextAsync(nugetConfig, shipped, TestContext.Current.CancellationToken);
        Assert.True(File.Exists(Path.Combine(parkDir, "packages.lock.json")), "the restore writes the lock file");
    }

    // The 7 steps of the lab check (LabSevenStepAcuuiTests), each exit 0.
    private static async Task SevenStepsAsync(LabHost lab)
    {
        await AskOkAsync(lab, "open", Screen);
        await AskOkAsync(lab, "set", "Order.Description", "lab check");
        await AskOkAsync(lab, "act", "save");

        // The click answers before its request is done.
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await AskOkAsync(lab, "net", "*save*", "status");
        await AskOkAsync(lab, "get", "Details");
        await AskOkAsync(lab, "cache");
        await AskOkAsync(lab, "shot", "Order.OrderNbr");
    }

    private static async Task AskOkAsync(LabHost lab, params string[] command)
    {
        HostReply reply = await lab.AskAsync(Session, command);
        Assert.True(reply.Code is 0, command[0] + ": " + reply.Line);
    }

    // Adds a cookie with a recognisable value to the state of the login; the values of every cookie of the state are the
    // texts no answer may hold.
    [SupportedOSPlatform("linux")]
    private static async Task<string[]> PlantCookieAsync(LabHost lab)
    {
        string path = lab.Paths.StorageStatePath;
        JsonNode state = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        JsonArray cookies = state["cookies"]!.AsArray();
        cookies.Add(new JsonObject
        {
            ["name"] = "uicheck_planted",
            ["value"] = PlantedCookie,
            ["domain"] = lab.Fixture.BaseAddress.Host,
            ["path"] = "/",
            ["expires"] = -1,
            ["httpOnly"] = true,
            ["secure"] = false,
            ["sameSite"] = "Lax",
        });
        await File.WriteAllTextAsync(path, state.ToJsonString(), TestContext.Current.CancellationToken);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        string[] secrets = [.. cookies.Select(cookie => cookie!["value"]!.GetValue<string>()).Where(value => value.Length >= 8)];
        Assert.Contains(PlantedCookie, secrets, StringComparer.Ordinal);
        return secrets;
    }
}
