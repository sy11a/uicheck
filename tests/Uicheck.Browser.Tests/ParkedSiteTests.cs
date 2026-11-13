using System.Runtime.Versioning;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// The site and the login state of a parked test: the options of the context are read at run time from
// the state directory of the user, and no failure line names the state directory, the file or a cookie
// (decision 0002 B4, B11). No browser: the options come from the override of the helper.
[Collection(ParkedSerial.Name)]
public sealed class ParkedSiteTests
{
    private const string RefusedLine = "login state refused: run uicheck login ";

    private static string Failure(LabParked test) =>
        Assert.Throws<NUnit.Framework.AssertionException>(() => test.ContextOptions()).Message;

    // A line of a failure that names the state directory, the file of the login state, a cookie or a path
    // of the config directory has leaked.
    private static void AssertNoLeak(string message, ParkedSandbox box)
    {
        Assert.DoesNotContain(ParkedSandbox.CookieSecret, message, StringComparison.Ordinal);
        Assert.DoesNotContain(ParkedSandbox.DirectorySecret, message, StringComparison.Ordinal);
        Assert.DoesNotContain(box.Root, message, StringComparison.Ordinal);
        Assert.DoesNotContain("storage-state", message, StringComparison.Ordinal);
        Assert.DoesNotContain("uct-site-", message, StringComparison.Ordinal);
        Assert.DoesNotContain(box.Config, message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContextOptions_AGoodState_IsTheJsonAndNothingElseIsSetAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        LabParked test = new("lab");

        object options = test.ContextOptions();

        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(options, "StorageState"));
        // Nothing else of the options is set: no video, no HAR, no path of the state, no TLS leniency.
        object defaults = Activator.CreateInstance(options.GetType())!;
        foreach (System.Reflection.PropertyInfo property in options.GetType().GetProperties())
        {
            if (property.Name is "StorageState")
            {
                continue;
            }

            Assert.True(
                Equals(property.GetValue(defaults), property.GetValue(options)),
                "the option " + property.Name + " is not the default");
        }

        Assert.Null(ParkedSandbox.Property(options, "RecordVideoDir"));
        Assert.Null(ParkedSandbox.Property(options, "RecordHarPath"));
        Assert.Null(ParkedSandbox.Property(options, "StorageStatePath"));
        Assert.Null(ParkedSandbox.Property(options, "IgnoreHTTPSErrors"));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ContextOptions_AGoodState_IsNotCopiedAnywhereAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        string[] stateBefore = ParkedSandbox.Listing(box.State);
        string[] rootBefore = ParkedSandbox.Listing(box.Root);
        string[] tempBefore = ParkedSandbox.TempFiles();
        UnixFileMode mode = File.GetUnixFileMode(box.StateFile);

        _ = new LabParked("lab").ContextOptions();
        _ = new LabParked("lab").ContextOptions();

        Assert.Equal(stateBefore, ParkedSandbox.Listing(box.State));
        Assert.Equal(rootBefore, ParkedSandbox.Listing(box.Root));
        Assert.Equal(tempBefore, ParkedSandbox.TempFiles());
        Assert.Equal(ParkedSandbox.StateJson, await File.ReadAllTextAsync(box.StateFile, TestContext.Current.CancellationToken));
        Assert.Equal(mode, File.GetUnixFileMode(box.StateFile));
    }

    [Fact]
    public async Task Site_TheVariableWithAValidName_OverridesTheSiteOfTheTestAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        string xdg = Path.Combine(box.Root, "xdg");
        // The login state of the site alt only: the test says lab, the variable says alt.
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "alt"));
        using ParkedEnv env = box.Env()
            .Set("UICHECK_STATE_DIR", value: null)
            .Set("XDG_STATE_HOME", xdg);

        string withoutVariable = Failure(new LabParked("lab"));
        _ = env.Set("UICHECK_SITE", "alt");
        object options = new LabParked("lab").ContextOptions();

        Assert.Equal(LoginProbe.Expired(box.Profile("lab")).Line, withoutVariable);
        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(options, "StorageState"));
    }

    [Theory]
    [InlineData("bad name")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("  ")]
    [InlineData("-leading")]
    [InlineData("name!")]
    public async Task Site_TheVariableWithAnInvalidName_FailsWithBadSiteNameAndTheValueIsNotInTheLineAsync(string invalid)
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", invalid);

        string message = Failure(new LabParked("lab"));

        Assert.Equal("bad site name", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public async Task Site_AnEmptyVariable_UsesTheSiteOfTheTestAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", string.Empty);

        object options = new LabParked("lab").ContextOptions();

        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(options, "StorageState"));
    }

    [Fact]
    public async Task Site_ATooLongVariable_FailsWithBadSiteNameAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        string tooLong = new('a', 300);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", tooLong);

        string message = Failure(new LabParked("lab"));

        Assert.Equal("bad site name", message);
        Assert.DoesNotContain(tooLong, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad name")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("..")]
    public async Task Site_AnInvalidSiteOfTheTestAndNoVariable_IsNoSiteAsync(string site)
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked(site));

        Assert.Equal("no site", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public async Task Site_AValidNameThatTheFileDoesNotHave_IsNoSiteNamedAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("ghost"));

        Assert.Equal("no site: ghost", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public void Site_NoFileOfTheSitesAtAll_IsNoSiteNamed()
    {
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lab"));

        Assert.Equal("no site: lab", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public void Site_NoHomeDirectoryAtAll_SaysSoAndNamesNoPath()
    {
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env().Clear();

        string message = Failure(new LabParked("lab"));

        Assert.Equal(SitePaths.NoHomeDirectory, message);
        Assert.Equal("no home directory: set UICHECK_CONFIG_DIR and UICHECK_STATE_DIR", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public async Task Site_ABrokenFileOfTheSites_FailsWithTheLineOfTheReaderAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync("{ \"sites\": { \"lab\": s3cr3t-" + ParkedSandbox.CookieSecret + " ");
        using ParkedEnv env = box.Env();
        string reader = SiteProfiles.Load(box.SitesFile).Error!;

        string message = Failure(new LabParked("lab"));

        Assert.False(string.IsNullOrEmpty(reader));
        Assert.Equal(reader, message);
        AssertNoLeak(message, box);
        Assert.DoesNotContain("s3cr3t", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Site_ALayerThatIsNotCompiledIn_IsUnknownLayerAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lay"));

        Assert.Equal("unknown layer: zzz", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public async Task State_Missing_IsExactlyTheExpiredLineOfTheProbeAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        _ = Directory.CreateDirectory(box.State);
        using ParkedEnv env = box.Env();
        string[] before = ParkedSandbox.Listing(box.Root);

        string message = Failure(new LabParked("lab"));

        Assert.Equal(LoginProbe.Expired(box.Profile("lab")).Line, message);
        AssertNoLeak(message, box);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    [Fact]
    public async Task State_NoStateDirectoryAtAll_IsTheExpiredLineToo_AndNothingIsCreatedAsync()
    {
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        using ParkedEnv env = box.Env();
        string[] before = ParkedSandbox.Listing(box.Root);

        string message = Failure(new LabParked("lab"));

        Assert.Equal(LoginProbe.Expired(box.Profile("lab")).Line, message);
        AssertNoLeak(message, box);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
        Assert.False(Directory.Exists(box.State));
    }

    [Theory]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherWrite | UnixFileMode.OtherRead)]
    public async Task State_ThatIsNotOwnerOnly_IsRefusedWithoutAPathOrACookieAsync(UnixFileMode mode)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State, mode);
        using ParkedEnv env = box.Env();
        string[] before = ParkedSandbox.Listing(box.Root);

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "lab", message);
        AssertNoLeak(message, box);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
        Assert.Equal(ParkedSandbox.StateJson, await File.ReadAllTextAsync(box.StateFile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task State_RefusedForTheSiteOfTheVariable_NamesThatSiteAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        await ParkedSandbox.WriteStateAsync(box.State, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", "alt");

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "alt", message);
    }

    [Fact]
    public async Task State_ThatIsALink_IsRefusedWithoutAPathOrACookieAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        string elsewhere = Path.Combine(box.Root, "elsewhere-" + ParkedSandbox.DirectorySecret);
        await ParkedSandbox.WriteStateAsync(elsewhere);
        _ = Directory.CreateDirectory(box.State);
        _ = File.CreateSymbolicLink(box.StateFile, Path.Combine(elsewhere, "storage-state.json"));
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "lab", message);
        AssertNoLeak(message, box);
        Assert.DoesNotContain("elsewhere", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task State_ThatIsADanglingLink_IsRefusedToo_AndTheTargetIsNotCreatedAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        using ParkedSandbox box = new();
        await box.WriteSitesAsync(ParkedSandbox.SitesJson());
        _ = Directory.CreateDirectory(box.State);
        string target = Path.Combine(box.Root, "nowhere-" + ParkedSandbox.DirectorySecret);
        _ = File.CreateSymbolicLink(box.StateFile, target);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "lab", message);
        AssertNoLeak(message, box);
        Assert.False(File.Exists(target));
    }
}
