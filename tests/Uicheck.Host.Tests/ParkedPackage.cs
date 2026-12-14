using System.Globalization;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Host.Tests;

// What the tests that run a child `dotnet` in a parkDir share (ParkExitTests, RunChildTests): the Uicheck.Testing
// package packed the way scripts/release.sh packs it, the offline nuget.config of a test restore, the profile of the
// lab site, and one child `dotnet` with its time in the output of the test. The children run inside the slot of the
// outer `dotnet test`; none takes a slot of its own.
internal static class ParkedPackage
{
    // The version of the test build: x.y.z for the assemblies, x.y.z-dirty for the package (release.sh).
    public const string Version = "0.0.0";
    public const string PackageVersion = Version + "-dirty";

    // The name of the package file the pack writes.
    public const string FileName = "Uicheck.Testing." + PackageVersion + ".nupkg";

    // The tests of the children share one collection: two of them never build at the same time.
    public const string Collection = "child-dotnet";

    private static readonly TimeSpan _childLimit = TimeSpan.FromMinutes(5);

    // The build and the pack of scripts/release.sh (step 2 of the script) with its properties, into the feed. The
    // locked restore before them is the restore of the outer build.
    public static async Task PackAsync(string repository, string feed, ITestOutputHelper output)
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        string[] properties =
        [
            "-c", "Release", "-p:Version=" + Version, "-p:ContinuousIntegrationBuild=true", "-p:SatelliteResourceLanguages=en",
        ];
        const string Project = "src/Uicheck.Testing/Uicheck.Testing.csproj";

        ChildRun.Result build = await DotnetAsync(
            repository, environment, output, ["build", Project, "--no-restore", "--no-incremental", .. properties]);
        Assert.True(build.Code is 0, build.Output);

        ChildRun.Result pack = await DotnetAsync(
            repository,
            environment,
            output,
            ["pack", Project, "--no-restore", "--no-build", .. properties, "-p:PackageVersion=" + PackageVersion, "-o", feed]);
        Assert.True(pack.Code is 0, pack.Output);
        Assert.True(File.Exists(Path.Combine(feed, FileName)), pack.Output);
    }

    // The nuget.config of a test restore, NOT the shipped one (on purpose): the shipped config takes every package but
    // Uicheck.Testing from nuget.org, which needs the network. Here the sources are cleared, then two local folders:
    // the feed of the package just packed, and the global packages folder of this machine (its layout is a folder
    // feed) for the rest. The mapping keeps the rule of the shipped config: Uicheck.Testing from the feed alone.
    public static string OfflineConfig(string feed)
    {
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
            + "<configuration>\n"
            + "  <packageSources>\n"
            + "    <clear />\n"
            + "    <add key=\"uicheck\" value=\"" + feed + "\" />\n"
            + "    <add key=\"machine\" value=\"" + GlobalPackagesFolder() + "\" />\n"
            + "  </packageSources>\n"
            + "  <packageSourceMapping>\n"
            + "    <clear />\n"
            + "    <packageSource key=\"uicheck\">\n"
            + "      <package pattern=\"Uicheck.Testing\" />\n"
            + "    </packageSource>\n"
            + "    <packageSource key=\"machine\">\n"
            + "      <package pattern=\"*\" />\n"
            + "    </packageSource>\n"
            + "  </packageSourceMapping>\n"
            + "</configuration>\n";
    }

    // The global packages folder the build of this repository restored into.
    public static string GlobalPackagesFolder()
    {
        string folder = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        Assert.True(Directory.Exists(folder), "no global packages folder: " + folder);
        return folder;
    }

    // The profile of the lab of LoggedInAcuuiLab, site "lab": the layer, no build settings.
    public static string SitesJson(Uri baseAddress)
    {
        string origin = baseAddress.GetLeftPart(UriPartial.Authority);
        return "{ \"sites\": { \"lab\": { \"baseUrl\": \"" + origin + "\", \"layer\": \"acuui\"" + BundledBrowser.ChannelJson() + ","
            + " \"loginUrl\": \"/__login/auto\","
            + " \"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" } } } }";
    }

    // The browsers of this machine, as the outer test run finds them.
    public static string BrowsersPath()
    {
        return Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") is { Length: > 0 } set
            ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "ms-playwright");
    }

    // The dotnet of the outer run: the one the SDK names, else the one on the search path.
    public static string Dotnet()
    {
        return Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)
            ? host
            : "dotnet";
    }

    // One child dotnet, its time in the output of the test.
    public static async Task<ChildRun.Result> DotnetAsync(
        string directory,
        IReadOnlyDictionary<string, string?> environment,
        ITestOutputHelper output,
        params string[] arguments)
    {
        ChildRun.Result result = await ChildRun.RunAsync(Dotnet(), arguments, directory, environment, _childLimit);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"child dotnet {string.Join(' ', arguments)}: exit {result.Code} in {result.Elapsed.TotalSeconds:F1} s"));
        return result;
    }
}
