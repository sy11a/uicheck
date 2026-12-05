using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Core.Run;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Host.Tests;

// The world of the run tests with the real child: a parkDir made from the shipped template with the Uicheck.Testing
// package just packed in its packages/ folder, three parked tests against the lab fixture (one passes, one fails, one
// waits for ever), the lock file and the private package folder of the site from one restore, the config of the
// site, and a home whose user NuGet.Config is no XML and names a source that is not there.
internal sealed record RunScene(string Scratch, string ParkDir, string Config, string Home, string Work, string Marker)
{
    // The categories of the parked tests, and one no parked test carries.
    public const string Passing = "SO301000";
    public const string Failing = "SO302000";
    public const string Waiting = "SO303000";
    public const string Empty = "SO309999";

    // The name of the source of the user config of the child's home: it is not there.
    public const string BogusSource = "bogus-user-source";

    // A user NuGet.Config of valid XML with one source that cannot be reached.
    public const string BogusSourceConfig = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n"
        + "    <add key=\"" + BogusSource + "\" value=\"https://bogus-user-source.invalid/v3/index.json\" />\n"
        + "  </packageSources>\n</configuration>\n";

    // A user NuGet.Config that is no XML: any reader of it fails.
    public const string BrokenConfig = "<configuration><packageSources><add key=\"" + BogusSource + "\" value=\"x\" />";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The user NuGet.Config of a home, its folder made: ~/.nuget/NuGet/NuGet.Config, where NuGet looks on Unix.
    public static string UserConfig(string home)
    {
        string folder = Directory.CreateDirectory(Path.Combine(home, ".nuget", "NuGet")).FullName;
        return Path.Combine(folder, "NuGet.Config");
    }

    // A parkDir of the shipped template with a stand-in package, an empty lock file and one parked file of the passing
    // category: it passes the guard and the copy, and a real restore of it stops at the lock file.
    public static async Task<RunScene> StandInAsync(string scratch)
    {
        string parkDir = Directory.CreateDirectory(Path.Combine(scratch, "park")).FullName;
        await ParkedTemplate.WriteAsync(ParkedTemplate.FindRepositoryRoot(), ParkedPackage.PackageVersion, parkDir);
        _ = Directory.CreateDirectory(Path.Combine(parkDir, "packages"));
        await File.WriteAllBytesAsync(Path.Combine(parkDir, "packages", ParkedPackage.FileName), [0x50, 0x4B, 3, 4, 1], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "packages.lock.json"), "{\n  \"version\": 1,\n  \"dependencies\": {}\n}\n", TestContext.Current.CancellationToken);
        _ = Directory.CreateDirectory(Path.Combine(parkDir, "parked"));
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "parked", "One.cs"), "namespace Parked;\n\n[Category(\"" + Passing + "\")]\npublic sealed class One\n{\n}\n", TestContext.Current.CancellationToken);
        string home = Directory.CreateDirectory(Path.Combine(scratch, "home")).FullName;
        string work = Directory.CreateDirectory(Path.Combine(scratch, "work")).FullName;
        string config = Directory.CreateDirectory(Path.Combine(scratch, "config")).FullName;
        return new RunScene(scratch, parkDir, config, home, work, Path.Combine(scratch, "unused"));
    }

    [SupportedOSPlatform("linux")]
    public static async Task<RunScene> PrepareAsync(string scratch, string repository, string stateDirectory, Uri site, ITestOutputHelper output)
    {
        Stopwatch watch = Stopwatch.StartNew();
        string parkDir = Directory.CreateDirectory(Path.Combine(scratch, "park"), OwnerOnly).FullName;
        string feed = Directory.CreateDirectory(Path.Combine(scratch, "feed")).FullName;
        await ParkedPackage.PackAsync(repository, feed, output);
        await ParkedTemplate.WriteAsync(repository, ParkedPackage.PackageVersion, parkDir);
        string packages = Directory.CreateDirectory(Path.Combine(parkDir, "packages")).FullName;
        File.Copy(Path.Combine(feed, ParkedPackage.FileName), Path.Combine(packages, ParkedPackage.FileName));

        string marker = Path.Combine(scratch, "waiting-reached");
        _ = Directory.CreateDirectory(Path.Combine(parkDir, "parked"));
        const string Open = "await OpenAsync(\"SO301000\");";
        await File.WriteAllTextAsync(Path.Combine(parkDir, "parked/OpenGood.cs"), Parked("OpenGood", Passing, Open), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(parkDir, "parked/OpenBad.cs"), Parked(
            "OpenBad", Failing, Open + "\n        await ExpectGetAsync(\"planted mismatch\", \"Order.Description\");"), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(parkDir, "parked/OpenHang.cs"), Parked(
            "OpenHang",
            Waiting,
            Open + "\n        File.WriteAllText(\"" + marker + "\", \"reached\");\n"
            + "        await Task.Delay(System.Threading.Timeout.Infinite);"), TestContext.Current.CancellationToken);

        await RestoreAsync(parkDir, packages, stateDirectory, output);

        string config = Directory.CreateDirectory(Path.Combine(scratch, "config")).FullName;
        await File.WriteAllTextAsync(Path.Combine(config, "sites.json"), ParkedPackage.SitesJson(site), TestContext.Current.CancellationToken);

        // A user config with a source that is not there: a restore that used its sources names it in the log.
        string home = Directory.CreateDirectory(Path.Combine(scratch, "home")).FullName;
        await File.WriteAllTextAsync(UserConfig(home), BogusSourceConfig, TestContext.Current.CancellationToken);

        string work = Directory.CreateDirectory(Path.Combine(scratch, "work")).FullName;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"prepare (pack, template, restore): {watch.Elapsed.TotalSeconds:F1} s"));
        return new RunScene(scratch, parkDir, config, home, work, marker);
    }

    // The environment of the user as uicheck sees it: the search path of this machine, the home of the scene, the
    // browsers of this machine, and variables that would load code into the child or move its packages (none may
    // reach it: the startup hook names a file that is not there, so a child that got it would fail at its start).
    // The dotnet root of this machine when it is set; DOTNET_HOST_PATH only when asked (else dotnet is found on the
    // PATH).
    public IUserEnvironment Environment(bool hostPath)
    {
        Dictionary<string, string> variables = new(StringComparer.Ordinal)
        {
            ["PATH"] = System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            ["HOME"] = Home,
            [RunEnvironment.BrowsersPathVariable] = ParkedPackage.BrowsersPath(),
            ["DOTNET_STARTUP_HOOKS"] = Path.Combine(Scratch, "missing-hook.dll"),
            ["DOTNET_ADDITIONAL_DEPS"] = Path.Combine(Scratch, "missing-deps"),
            ["MSBUILDEXTENSIONSPATH"] = Path.Combine(Scratch, "missing-extensions"),
            ["NUGET_PACKAGES"] = Path.Combine(Scratch, "wrong-packages"),
        };
        List<string> names = ["DOTNET_ROOT"];
        if (hostPath)
        {
            names.Add(DotnetLocator.HostPathVariable);
        }

        foreach (string name in names)
        {
            if (System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                variables[name] = value;
            }
        }

        return new MapEnvironment(variables);
    }

    // The budgets of the runs of the waiting test follow the pace of this machine: the time one real child of a run
    // took to build the copy, start its test host and browser and run one test that opens a page, the work a run of
    // the waiting test does before it waits. Each stays in a fixed range, so a loaded machine still reaches the
    // waiting test inside it while a hang that nothing ends still fails within a bounded time.

    // The budget of a run killed at its timeout: twice the pace, at least the smallest budget of a run, at most 300 s.
    public static int TimeoutBudget(TimeSpan pace) => Math.Clamp(Seconds(2 * pace.TotalSeconds), RunExecution.MinTimeoutSeconds, 300);

    // The hang limit of the test platform (it counts the inactivity of the test host from its start, which the pace
    // already holds with the build before it): twice the pace, 10 s to 120 s.
    public static int HangLimit(TimeSpan pace) => Math.Clamp(Seconds(2 * pace.TotalSeconds), 10, 120);

    // The budget of a run the test platform ends at its hang limit: three times the pace and the limit together,
    // 300 s to 600 s.
    public static int HangBudget(TimeSpan pace) => Math.Clamp(Seconds(3 * (pace.TotalSeconds + HangLimit(pace))), 300, 600);

    // The pace and what follows from it, for the output of the test.
    public static string PaceLine(TimeSpan pace)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"pace {pace.TotalSeconds:F1} s: timeout budget {TimeoutBudget(pace)} s, hang limit {HangLimit(pace)} s, hang budget {HangBudget(pace)} s");
    }

    private static int Seconds(double value) => (int)Math.Ceiling(value);

    // One restore with the offline config of the test (no network here) into the package folder the run uses, then
    // the shipped nuget.config again, which the guard of the run checks.
    private static async Task RestoreAsync(string parkDir, string packages, string stateDirectory, ITestOutputHelper output)
    {
        string shipped = await File.ReadAllTextAsync(Path.Combine(parkDir, "nuget.config"), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(parkDir, "nuget.config"), ParkedPackage.OfflineConfig(packages), TestContext.Current.CancellationToken);
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = RunEnvironment.PackagesDirectory(stateDirectory),
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        ChildRun.Result restore = await ParkedPackage.DotnetAsync(parkDir, environment, output, "restore", "Parked.csproj");
        Assert.True(restore.Code is 0, restore.Output);
        await File.WriteAllTextAsync(Path.Combine(parkDir, "nuget.config"), shipped, TestContext.Current.CancellationToken);
        Assert.True(File.Exists(Path.Combine(parkDir, "packages.lock.json")), "the restore writes the lock file");
    }

    // A parked test of one class, one category and one body, as uicheck park writes it: the category on a line of
    // its own at the start.
    private static string Parked(string name, string category, string body)
    {
        return "#pragma warning disable IDE0130\n"
            + "using NUnit.Framework;\nusing Uicheck.Testing;\n\nnamespace Parked;\n\n"
            + "[TestFixture]\n[Category(\"" + category + "\")]\n"
            + "public sealed class " + name + " : ParkedTest\n{\n"
            + "    protected override string Site => \"lab\";\n\n"
            + "    [Test]\n    public async Task " + name + "Async()\n    {\n        " + body + "\n    }\n}\n";
    }

    // The environment of the user from a map.
    private sealed class MapEnvironment(Dictionary<string, string> variables) : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) => variables.GetValueOrDefault(name);
    }
}
