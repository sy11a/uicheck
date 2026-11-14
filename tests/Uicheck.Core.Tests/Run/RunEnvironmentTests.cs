using Uicheck.Core.Run;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The whole environment of a child of a run: it starts empty, takes the listed variables of the parent and sets
// its own (a private home in the run with an empty folder of NuGet plugins, the DOTNET_ROOT of the dotnet the run
// located); nothing else of the parent gets in, above all no variable that loads code into the build or the host,
// and nothing of the user's home. Of PATH only the whole entries outside the park, the state directory and the
// current directory stay, as written and in their order.
public sealed class RunEnvironmentTests
{
    private const string Run = "/s/runs/20260101T120000Z-1";

    // A dotnet that is not there: its folder is its root as written.
    private const string Located = "/opt/located/dotnet";

    // The variables of the parent that load code, move packages, hold a secret or point at the user's home: none may
    // reach the child.
    private static readonly string[] _hostile =
    [
        "DOTNET_STARTUP_HOOKS", "MSBUILDEXTENSIONSPATH", "CustomBeforeMicrosoftCommonTargets", "NUGET_FALLBACK_PACKAGES", "DOTNET_ADDITIONAL_DEPS", "X_SECRET", "MSBuildSDKsPath", "DOTNET_HOST_PATH",
        "DOTNET_gcServer", "UICHECK_SECRET", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "USERPROFILE", "NUGET_CONFIG_FILE",
    ];

    private static RunRequest Request => new("lab", "/p", "/s", "/c", "/w", ["SO301000"], 900);

    // A parent with every hostile variable set, the Unix ones dotnet needs, a DOTNET_ROOT of its own and values the
    // run sets itself.
    private static MapEnvironment Parent()
    {
        MapEnvironment parent = new()
        {
            ["PATH"] = "/usr/bin:/bin",
            ["HOME"] = "/home/u",
            ["DOTNET_ROOT"] = "/evil/DOTNET_ROOT",
            ["DOTNET_CLI_HOME"] = "/evil/DOTNET_CLI_HOME",
            ["NUGET_HTTP_CACHE_PATH"] = "/evil/NUGET_HTTP_CACHE_PATH",
            ["NUGET_PLUGIN_PATHS"] = "/evil/NUGET_PLUGIN_PATHS",
            ["NUGET_PACKAGES"] = "/home/u/.nuget/packages",
            ["TMPDIR"] = "/tmp",
            ["UICHECK_SITE"] = "other",
            ["MSBUILDDISABLENODEREUSE"] = "0",
        };
        foreach (string name in _hostile)
        {
            parent[name] = "/evil/" + name;
        }

        return parent;
    }

    [Fact]
    public void For_AParentWithHostileVariables_HoldsExactlyTheListedOnesAndNoneOfThem()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix list");

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(Parent(), Request, Run, Located);

        Dictionary<string, string> expected = new(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/bin:/bin",
            ["HOME"] = Run + "/home",
            ["DOTNET_CLI_HOME"] = Run + "/home",
            ["DOTNET_ROOT"] = "/opt/located",
            ["UICHECK_CONFIG_DIR"] = "/c",
            // The root of the state of the sites: the state directory of the site (/s) is below it.
            ["UICHECK_STATE_DIR"] = "/",
            ["UICHECK_SITE"] = "lab",
            ["UICHECK_TRACE_DIR"] = Run + "/traces",
            ["PLAYWRIGHT_BROWSERS_PATH"] = "/home/u/.cache/ms-playwright",
            ["TMPDIR"] = Run + "/tmp",
            ["TEMP"] = Run + "/tmp",
            ["TMP"] = Run + "/tmp",
            ["NUGET_PACKAGES"] = "/s/packages",
            ["NUGET_HTTP_CACHE_PATH"] = Run + "/tmp/http",
            ["NUGET_PLUGIN_PATHS"] = Run + "/home/nuget-plugins",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            ["NUGET_XMLDOC_MODE"] = "skip",
        };
        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal), variables.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        foreach (string name in _hostile)
        {
            Assert.False(variables.ContainsKey(name), name);
        }

        Assert.DoesNotContain(variables.Keys, name => name.StartsWith("XDG_", StringComparison.Ordinal));
        Assert.DoesNotContain(variables.Values, value => value.Contains("/evil/", StringComparison.Ordinal));
    }

    [Fact]
    public void For_TheStateDirectoryOfTheSite_GivesTheChildTheRootSoTheSiteDirectoryIsFoundAgain()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a Unix path");
        RunRequest request = new("lab", "/p", "/state/root/lab", "/c", "/w", ["SO301000"], 900);

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(Parent(), request, Run, Located);

        Assert.Equal("/state/root", variables["UICHECK_STATE_DIR"]);
        Assert.Equal("lab", variables["UICHECK_SITE"]);
        Assert.Equal(
            request.StateDirectory,
            Path.Combine(variables["UICHECK_STATE_DIR"], SitePaths.SafeName(variables["UICHECK_SITE"])));
        Assert.Equal("/state/root/lab/packages", variables["NUGET_PACKAGES"]);
    }

    [Theory]
    [InlineData("opt/dotnet")]
    [InlineData("/opt/dotnet")]
    [InlineData("")]
    public void For_TheDotnetRootOfTheParent_IsNeverTakenOnlyTheFolderOfTheLocatedDotnet(string root)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a Unix path");
        MapEnvironment parent = Parent();
        parent["DOTNET_ROOT"] = root;

        Assert.False(RunEnvironment.For(parent, Request, Run).ContainsKey("DOTNET_ROOT"));
        Assert.Equal("/opt/located", RunEnvironment.For(parent, Request, Run, Located)["DOTNET_ROOT"]);
    }

    [Fact]
    public void For_ALocatedDotnetThatIsALink_HasTheFolderOfItsTargetAsDotnetRoot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a link of Linux (the temp root of macOS is a link itself)");
        using TempDirectory temp = new();
        string install = Directory.CreateDirectory(Path.Combine(temp.Path, "install")).FullName;
        string bin = Directory.CreateDirectory(Path.Combine(temp.Path, "bin")).FullName;
        File.WriteAllText(Path.Combine(install, "dotnet"), "#!/bin/sh\n");
        _ = File.CreateSymbolicLink(Path.Combine(bin, "dotnet"), "../install/dotnet");

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(Parent(), Request, Run, Path.Combine(bin, "dotnet"));

        Assert.Equal(install, variables["DOTNET_ROOT"]);
    }

    [Fact]
    public void For_AParentWithoutPathOrHome_LeavesPathOutHasThePrivateHomeAndNoBrowsersPath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "the Linux rule");
        MapEnvironment parent = new();

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(parent, Request, Run, Located);

        Assert.False(variables.ContainsKey("PATH"));
        Assert.Equal(Run + "/home", variables["HOME"]);
        Assert.Equal(Run + "/home", variables["DOTNET_CLI_HOME"]);
        Assert.False(variables.ContainsKey(RunEnvironment.BrowsersPathVariable));
    }

    [Theory]
    [InlineData("/opt/pw", null, "/opt/pw")]
    [InlineData("pw", null, "/w/pw")]
    [InlineData("../pw", null, "/pw")]
    [InlineData("0", null, "0")]
    [InlineData("0", "/xdg", "0")]
    [InlineData(null, "/xdg", "/xdg/ms-playwright")]
    [InlineData(null, "xdg", "/home/u/.cache/ms-playwright")]
    [InlineData(null, null, "/home/u/.cache/ms-playwright")]
    [InlineData(" ", null, "/home/u/.cache/ms-playwright")]
    public void For_TheBrowsersPath_FollowsTheRuleOfPlaywrightOnLinux(string? configured, string? xdg, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "the Linux rule");
        MapEnvironment parent = new() { ["HOME"] = "/home/u" };
        if (configured is not null)
        {
            parent[RunEnvironment.BrowsersPathVariable] = configured;
        }

        if (xdg is not null)
        {
            parent["XDG_CACHE_HOME"] = xdg;
        }

        Assert.Equal(expected, RunEnvironment.For(parent, Request, Run, Located)[RunEnvironment.BrowsersPathVariable]);
    }

    [Theory]
    [InlineData("/usr/bin:/bin", "/usr/bin:/bin")]
    [InlineData("/opt/x:/usr/bin:/bin", "/opt/x:/usr/bin:/bin")]
    [InlineData("bin:/usr/bin", "/usr/bin")]
    [InlineData(".:/usr/bin", "/usr/bin")]
    [InlineData("/usr/bin:./tools", "/usr/bin")]
    [InlineData("/usr/bin:../bin", "/usr/bin")]
    [InlineData("/usr/bin::/bin", "/usr/bin:/bin")]
    [InlineData("/usr/bin: :/bin", "/usr/bin:/bin")]
    [InlineData("~/bin:/usr/bin", "/usr/bin")]
    [InlineData("/p:/usr/bin", "/usr/bin")]
    [InlineData("/p/:/usr/bin", "/usr/bin")]
    [InlineData("/p/bin:/usr/bin", "/usr/bin")]
    [InlineData("/p/../p/bin:/usr/bin", "/usr/bin")]
    [InlineData("/s:/s/packages/x:/usr/bin", "/usr/bin")]
    [InlineData("/w:/w/tools:/usr/bin", "/usr/bin")]
    [InlineData("/usr/bin:/w/../w/tools", "/usr/bin")]
    [InlineData("/pp:/sx:/w2:/usr/bin", "/pp:/sx:/w2:/usr/bin")]
    [InlineData("/z:/p/bin:/a:.:/s:/m:/w/bin:/b", "/z:/a:/m:/b")]
    [InlineData("/p/bin", null)]
    [InlineData(".:bin:/w", null)]
    [InlineData("", null)]
    public void For_ThePathOfTheParent_KeepsOnlyWholeEntriesOutsideParkStateAndCurrentDirectoryInTheirOrder(string path, string? expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a Unix path");
        MapEnvironment parent = Parent();
        parent["PATH"] = path;

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(parent, Request, Run, Located);

        Assert.Equal(expected, variables.GetValueOrDefault("PATH"));
    }

    [Fact]
    public void For_APathEntryThatIsALinkIntoTheParkTheStateOrTheCurrentDirectory_IsDroppedAndTheOthersKeptAsWritten()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a link of Linux (the temp root of macOS is a link itself)");
        using TempDirectory temp = new();
        string park = Directory.CreateDirectory(Path.Combine(temp.Path, "park", "bin")).Parent!.FullName;
        string state = Directory.CreateDirectory(Path.Combine(temp.Path, "state", "packages")).Parent!.FullName;
        string work = Directory.CreateDirectory(Path.Combine(temp.Path, "work", "tools")).Parent!.FullName;
        string outside = Directory.CreateDirectory(Path.Combine(temp.Path, "outside", "bin")).FullName;
        string links = Directory.CreateDirectory(Path.Combine(temp.Path, "links")).FullName;
        string intoPark = Link(links, "park-bin", Path.Combine(park, "bin"));
        string intoState = Link(links, "state", state);
        string intoWork = Link(links, "work-tools", Path.Combine(work, "tools"));
        string toOutside = Link(links, "outside-bin", outside);

        // A link on the way: the entry itself is no link, a folder above it is one into the park.
        string viaPark = Path.Combine(Link(links, "park", park), "bin");

        // A link to a link into the current directory.
        string chained = Link(links, "chained", intoWork);
        string[] entries = ["/usr/bin", intoPark, outside, intoState, viaPark, toOutside, intoWork, chained, "/bin"];
        MapEnvironment parent = Parent();
        parent["PATH"] = string.Join(':', entries);
        RunRequest request = new("lab", park, state, "/c", work, ["SO301000"], 900);

        IReadOnlyDictionary<string, string> variables = RunEnvironment.For(parent, request, Run, Located);

        Assert.Equal(string.Join(':', "/usr/bin", outside, toOutside, "/bin"), variables["PATH"]);
    }

    [Fact]
    public void Folders_AreTmpAndHomeInTheRunAndPackagesInTheState()
    {
        Assert.Equal(Path.Combine("r", "tmp"), RunEnvironment.TempDirectory("r"));
        Assert.Equal(Path.Combine("r", "home"), RunEnvironment.HomeDirectory("r"));
        Assert.Equal(Path.Combine("r", "home", "nuget-plugins"), RunEnvironment.PluginsDirectory("r"));
        Assert.Equal(Path.Combine("s", "packages"), RunEnvironment.PackagesDirectory("s"));
    }

    // A link of the name in the folder to the target; its path.
    private static string Link(string folder, string name, string target) =>
        File.CreateSymbolicLink(Path.Combine(folder, name), target).FullName;
}
