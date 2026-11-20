using Uicheck.Core.Host;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The directories of the user: the answers are the answers of the executable before the code moved to
// the core (decision 0002 B4). The environment is a fake: no test reads the one of the process.
public sealed class SitePathsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string Rooted(params string[] parts) =>
        Path.Combine([Path.GetPathRoot(Path.GetTempPath())!, .. parts]);

    private static FakeEnvironment Home(string home) => new() { ["HOME"] = home };

    // ---- ConfigDirectory ----

    [Fact]
    public void ConfigDirectory_TheVariable_WinsAndIsReturnedAsItIs()
    {
        string configured = Rooted("cfg", "uicheck-x");
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = configured, ["HOME"] = Rooted("home") };

        Assert.Equal(configured, SitePaths.ConfigDirectory(environment));
    }

    [Fact]
    public void ConfigDirectory_ARelativeVariable_IsStillReturnedAsItIs()
    {
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = "relative/dir" };

        Assert.Equal("relative/dir", SitePaths.ConfigDirectory(environment));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ConfigDirectory_ABlankVariable_FallsBackToTheHome(string blank)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = blank, ["HOME"] = home };

        Assert.Equal(Path.Combine(home, ".config", "uicheck"), SitePaths.ConfigDirectory(environment));
    }

    [Fact]
    public void ConfigDirectory_TheXdgRoot_WinsOverTheHome()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string xdg = Rooted("xdg", "config");
        FakeEnvironment environment = new() { ["XDG_CONFIG_HOME"] = xdg, ["HOME"] = Rooted("home", "me") };

        Assert.Equal(Path.Combine(xdg, "uicheck"), SitePaths.ConfigDirectory(environment));
    }

    [Fact]
    public void ConfigDirectory_ARelativeXdgRoot_IsIgnoredForTheHome()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");
        FakeEnvironment environment = new() { ["XDG_CONFIG_HOME"] = "relative/xdg", ["HOME"] = home };

        Assert.Equal(Path.Combine(home, ".config", "uicheck"), SitePaths.ConfigDirectory(environment));
    }

    [Fact]
    public void ConfigDirectory_TheHomeOnly_IsHomeDotConfigUicheck()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");

        Assert.Equal(Path.Combine(home, ".config", "uicheck"), SitePaths.ConfigDirectory(Home(home)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("relative/home")]
    public void ConfigDirectory_NoHomeAtAll_IsNull(string? home)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        FakeEnvironment environment = new();
        if (home is not null)
        {
            environment["HOME"] = home;
        }

        Assert.Null(SitePaths.ConfigDirectory(environment));
        Assert.Null(SitePaths.SitesFile(environment));
    }

    [Fact]
    public void ConfigDirectory_OnWindows_IsTheApplicationDataOrNull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the Windows branch");
        string data = Rooted("Users", "me", "AppData", "Roaming");

        Assert.Equal(Path.Combine(data, "uicheck"), SitePaths.ConfigDirectory(new FakeEnvironment { ApplicationData = data }));
        Assert.Null(SitePaths.ConfigDirectory(new FakeEnvironment { ApplicationData = string.Empty }));
        Assert.Null(SitePaths.ConfigDirectory(new FakeEnvironment { ApplicationData = "relative" }));
    }

    [Fact]
    public void SitesFile_IsTheSitesJsonInTheConfigDirectory()
    {
        string configured = Rooted("cfg");
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = configured };

        Assert.Equal(Path.Combine(configured, "sites.json"), SitePaths.SitesFile(environment));
        Assert.Equal("sites.json", SitePaths.FileName);
    }

    // ---- StateDirectory and StateRoot ----

    [Fact]
    public void StateDirectory_TheVariable_IsTheRootAndEachSiteGetsItsOwnDirectoryBelowIt()
    {
        string configured = Rooted("state", "lab-root");
        FakeEnvironment environment = new() { [SitePaths.StateDirectoryVariable] = configured, ["HOME"] = Rooted("home") };

        Assert.Equal(configured, SitePaths.StateRoot(environment));
        Assert.Equal(Path.Combine(configured, "anything"), SitePaths.StateDirectory(environment, "anything"));
        Assert.Equal(Path.Combine(configured, "other"), SitePaths.StateDirectory(environment, "other"));
        Assert.Equal(Path.Combine(configured, "a-b"), SitePaths.StateDirectory(environment, "a/b"));
    }

    [Fact]
    public void StateDirectory_TwoSitesUnderOneVariable_KeepTheirLoginLockAndSocketApart()
    {
        string configured = Rooted("state", "shared-root");
        FakeEnvironment environment = new() { [SitePaths.StateDirectoryVariable] = configured, ["HOME"] = Rooted("home") };

        HostPaths lab = new(SitePaths.StateDirectory(environment, "lab")!, "lab");
        HostPaths prod = new(SitePaths.StateDirectory(environment, "prod")!, "prod");

        Assert.Equal(Path.Combine(configured, "lab"), lab.StateDirectory);
        Assert.Equal(Path.Combine(configured, "prod"), prod.StateDirectory);
        Assert.Equal(Path.Combine(configured, "lab", "storage-state.json"), lab.StorageStatePath);
        Assert.Equal(Path.Combine(configured, "prod", "storage-state.json"), prod.StorageStatePath);
        Assert.False(string.Equals(lab.LockPath, prod.LockPath, StringComparison.Ordinal));
        Assert.False(string.Equals(lab.SocketPath, prod.SocketPath, StringComparison.Ordinal));
        Assert.False(string.Equals(lab.PipeName, prod.PipeName, StringComparison.Ordinal));
        Assert.StartsWith(lab.StateDirectory + Path.DirectorySeparatorChar, lab.StorageStatePath, StringComparison.Ordinal);
        Assert.StartsWith(prod.StateDirectory + Path.DirectorySeparatorChar, prod.StorageStatePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void StateRoot_ABlankVariable_FallsBackToTheHome(string blank)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");
        FakeEnvironment environment = new() { [SitePaths.StateDirectoryVariable] = blank, ["HOME"] = home };

        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck"), SitePaths.StateRoot(environment));
    }

    [Fact]
    public void StateDirectory_TheXdgRoot_GivesRootUicheckSite()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string xdg = Rooted("xdg", "state");
        FakeEnvironment environment = new() { ["XDG_STATE_HOME"] = xdg, ["HOME"] = Rooted("home", "me") };

        Assert.Equal(Path.Combine(xdg, "uicheck"), SitePaths.StateRoot(environment));
        Assert.Equal(Path.Combine(xdg, "uicheck", "lab"), SitePaths.StateDirectory(environment, "lab"));
    }

    [Fact]
    public void StateDirectory_TheHomeOnly_IsHomeLocalStateUicheckSite()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");

        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck"), SitePaths.StateRoot(Home(home)));
        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck", "lab"), SitePaths.StateDirectory(Home(home), "lab"));
    }

    [Fact]
    public void StateDirectory_ARelativeXdgRoot_IsIgnoredForTheHome()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");
        FakeEnvironment environment = new() { ["XDG_STATE_HOME"] = "rel", ["HOME"] = home };

        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck", "lab"), SitePaths.StateDirectory(environment, "lab"));
    }

    [Fact]
    public void StateDirectory_ASiteNameWithASeparator_StaysInsideTheRoot()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");

        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck", "a-b"), SitePaths.StateDirectory(Home(home), "a/b"));
        Assert.Equal(Path.Combine(home, ".local", "state", "uicheck", "default"), SitePaths.StateDirectory(Home(home), ".."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rel")]
    public void StateDirectory_NoHomeAtAll_IsNull(string? home)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        FakeEnvironment environment = new();
        if (home is not null)
        {
            environment["HOME"] = home;
        }

        Assert.Null(SitePaths.StateRoot(environment));
        Assert.Null(SitePaths.StateDirectory(environment, "lab"));
    }

    [Fact]
    public void StateDirectory_OnWindows_IsTheLocalApplicationDataOrNull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the Windows branch");
        string local = Rooted("Users", "me", "AppData", "Local");

        Assert.Equal(Path.Combine(local, "uicheck", "lab"), SitePaths.StateDirectory(new FakeEnvironment { LocalApplicationData = local }, "lab"));
        Assert.Null(SitePaths.StateRoot(new FakeEnvironment { LocalApplicationData = string.Empty }));
    }

    [Fact]
    public void UserRoot_TakesTheHomePartsInOrderBelowTheHome()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix fallbacks");
        string home = Rooted("home", "me");

        Assert.Equal(Path.Combine(home, "a", "b", "uicheck"), SitePaths.UserRoot(Home(home), "XDG_NOTHING", "a", "b"));
    }

    [Fact]
    public void NoHomeDirectory_IsTheLineOfTheExecutable()
    {
        Assert.Equal("no home directory: set UICHECK_CONFIG_DIR and UICHECK_STATE_DIR", SitePaths.NoHomeDirectory);
        Assert.Equal("UICHECK_CONFIG_DIR", SitePaths.ConfigDirectoryVariable);
        Assert.Equal("UICHECK_STATE_DIR", SitePaths.StateDirectoryVariable);
    }

    [Fact]
    public void TheMembers_RefuseANullEnvironmentAndANullSite()
    {
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.ConfigDirectory(null!));
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.SitesFile(null!));
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.StateRoot(null!));
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.StateDirectory(null!, "lab"));
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.StateDirectory(new FakeEnvironment(), null!));
        _ = Assert.Throws<ArgumentNullException>(() => SitePaths.UserRoot(null!, "X"));
    }

    // ---- LoadProfiles ----

    [Fact]
    public void LoadProfiles_NoHomeDirectory_IsAnEmptyLoadedResult()
    {
        SiteProfilesResult result = SitePaths.LoadProfiles(new FakeEnvironment());

        Assert.True(result.IsLoaded, result.Error);
        Assert.Null(result.Profiles!.Find("lab"));
    }

    [Fact]
    public void LoadProfiles_AFileThatIsNotThere_IsAnEmptyLoadedResult()
    {
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = _temp.Path };

        SiteProfilesResult result = SitePaths.LoadProfiles(environment);

        Assert.True(result.IsLoaded, result.Error);
        Assert.Null(result.Profiles!.Find("lab"));
    }

    [Fact]
    public void LoadProfiles_AValidFile_GivesTheProfileAndABrokenOneTheLineOfTheReader()
    {
        _ = Directory.CreateDirectory(_temp.Path);
        string file = Path.Combine(_temp.Path, "sites.json");
        File.WriteAllText(file, """{ "sites": { "lab": { "baseUrl": "http://127.0.0.1:5000", "loginProbe": { "url": "/", "selector": "#x" } } } }""");
        FakeEnvironment environment = new() { [SitePaths.ConfigDirectoryVariable] = _temp.Path };

        SiteProfilesResult loaded = SitePaths.LoadProfiles(environment);
        Assert.True(loaded.IsLoaded, loaded.Error);
        Assert.Equal("lab", loaded.Profiles!.Find("lab")!.Name);

        File.WriteAllText(file, "{ not json s3cr3t");
        SiteProfilesResult broken = SitePaths.LoadProfiles(environment);
        Assert.False(broken.IsLoaded);
        Assert.Equal(SiteProfiles.Load(file).Error, broken.Error);
        Assert.NotNull(broken.Error);
        Assert.DoesNotContain("s3cr3t", broken.Error, StringComparison.Ordinal);
    }

    // ---- SafeName ----

    [Theory]
    [InlineData("lab", "lab")]
    [InlineData("a/b", "a-b")]
    [InlineData("a\\b", "a-b")]
    [InlineData("a/b\\c/d", "a-b-c-d")]
    [InlineData("..", "default")]
    [InlineData(".", "default")]
    [InlineData("", "default")]
    [InlineData("   ", "default")]
    [InlineData("\t", "default")]
    [InlineData("..x", "..x")]
    [InlineData("x..", "x..")]
    [InlineData("a b", "a b")]
    [InlineData("/", "-")]
    [InlineData("../..", "..-..")]
    public void SafeName_KeepsANameInItsDirectory_AndHostPathsGivesTheSameAnswer(string name, string expected)
    {
        Assert.Equal(expected, SitePaths.SafeName(name));
        Assert.Equal(expected, HostPaths.SafeName(name));
    }

    [Fact]
    public void SafeName_Null_IsDefaultLikeTheHostPaths()
    {
        Assert.Equal("default", SitePaths.SafeName(null!));
        Assert.Equal(SitePaths.SafeName(null!), HostPaths.SafeName(null!));
    }

    // Off Windows the case of a name is kept: the logins saved under a mixed-case name stay where they are (#32).
    [Theory]
    [InlineData("Prod", "Prod")]
    [InlineData("LAB", "LAB")]
    [InlineData("My.Site/Main", "My.Site-Main")]
    public void SafeName_MixedCase_KeepsTheCaseOffWindows(string name, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the case is kept off Windows only");

        Assert.Equal(expected, SitePaths.SafeName(name));
        Assert.Equal(expected, HostPaths.SafeName(name));
    }

    // On Windows the name is in lower case: "Prod" and "prod" are one directory there (#32).
    [Theory]
    [InlineData("Prod", "prod")]
    [InlineData("My.Site/Main", "my.site-main")]
    public void SafeName_MixedCase_IsLowerCaseOnWindows(string name, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the Windows branch");

        Assert.Equal(expected, SitePaths.SafeName(name));
        Assert.Equal(expected, HostPaths.SafeName(name));
    }

    [Fact]
    public void SafeName_NeverHoldsASeparator()
    {
        foreach (string name in new[] { "a/b", "..\\..", "/etc/passwd", "C:\\x\\y", "x//y" })
        {
            string safe = SitePaths.SafeName(name);
            Assert.DoesNotContain('/', safe);
            Assert.DoesNotContain('\\', safe);
        }
    }

    // The environment the tests give to the core: variables, and the two folders of Windows.
    private sealed class FakeEnvironment : IUserEnvironment
    {
        private readonly Dictionary<string, string> _variables = [with(StringComparer.Ordinal)];

        public string ApplicationData { get; init; } = string.Empty;

        public string LocalApplicationData { get; init; } = string.Empty;

        public string this[string name]
        {
            set => _variables[name] = value;
        }

        public string? Variable(string name) => _variables.GetValueOrDefault(name);
    }
}
