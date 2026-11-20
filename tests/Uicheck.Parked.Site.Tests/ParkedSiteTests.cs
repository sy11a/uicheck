using System.Runtime.Versioning;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The site and the login state of a parked test: the options of the context are read at run time from
// the state directory of the user, and no failure line names the state directory, the file or a cookie
// (decision 0002 B4, B11). No browser: the options come from the override of the helper.
[Collection(ParkedSerial.Name)]
public sealed class ParkedSiteTests
{
    private const string RefusedLine = "login state refused: run uicheck login ";

    private const string OtherSiteLine = "state directory holds another site";

    private const string OldLayoutLine =
        "UICHECK_STATE_DIR is now a root: move storage-state.json into UICHECK_STATE_DIR/<site>/";

    // The state root of the user below a folder of the test (<xdg>/uicheck): without UICHECK_STATE_DIR, through the
    // XDG state root. On Windows that root is the local application data, which no variable of the test moves: the
    // variable names the same root there.
    private static ParkedEnv UserStateRoot(ParkedEnv env, string xdg)
    {
        return OperatingSystem.IsWindows()
            ? env.Set("UICHECK_STATE_DIR", Path.Combine(xdg, "uicheck"))
            : env.Set("UICHECK_STATE_DIR", value: null).Set("XDG_STATE_HOME", xdg);
    }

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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        string xdg = Path.Combine(box.Root, "xdg");
        // The login state of the site alt only: the test says lab, the variable says alt.
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "alt"));
        using ParkedEnv env = UserStateRoot(box.Env(), xdg);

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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", string.Empty);

        object options = new LabParked("lab").ContextOptions();

        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(options, "StorageState"));
    }

    [Fact]
    public async Task Site_ATooLongVariable_FailsWithBadSiteNameAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked(site));

        Assert.Equal("no site", message);
        AssertNoLeak(message, box);
    }

    [Fact]
    public async Task Site_AValidNameThatTheFileDoesNotHave_IsNoSiteNamedAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        // The roots on Windows come from Environment.GetFolderPath, which a cleared environment does not change.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a home that the environment takes away (Unix)");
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
        await File.WriteAllTextAsync(box.SitesFile, "{ \"sites\": { \"lab\": s3cr3t-" + ParkedSandbox.CookieSecret + " ", TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lay"));

        Assert.Equal("unknown layer: zzz", message);
        AssertNoLeak(message, box);
    }

    // ---- one UICHECK_STATE_DIR, a directory per site below it (#32; was fix #45 item 1) ----

    // The login of lab never goes into the context of alt (848a290): alt reads its own directory below the root, which
    // has no login, so alt is the expired line and lab keeps loading its own.
    [Fact]
    public async Task State_ASecondSiteUnderOneRootWithoutALogin_IsTheExpiredLineNotTheLoginOfTheFirstAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        _ = new LabParked("lab").ContextOptions();

        string bySite = Failure(new LabParked("alt"));
        object again = new LabParked("lab").ContextOptions();

        Assert.Equal(LoginProbe.Expired(box.Profile("alt")).Line, bySite);
        AssertNoLeak(bySite, box);
        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(again, "StorageState"));
        Assert.False(Directory.Exists(box.StateOf("alt")));
    }

    // Two sites under one UICHECK_STATE_DIR: two directories, each with its own login, both load in either order.
    [Fact]
    public async Task State_TwoSitesUnderOneRoot_EachLoadsTheLoginOfItsOwnDirectoryAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        string altJson = ParkedSandbox.StateJson.Replace("lab_session", "alt_session", StringComparison.Ordinal);
        _ = Directory.CreateDirectory(box.StateOf("alt"));
        string altFile = Path.Combine(box.StateOf("alt"), "storage-state.json");
        await File.WriteAllTextAsync(altFile, altJson, TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(altFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        using ParkedEnv env = box.Env();

        object alt = new LabParked("alt").ContextOptions();
        object lab = new LabParked("lab").ContextOptions();
        object altAgain = new LabParked("alt").ContextOptions();

        Assert.Equal(altJson, ParkedSandbox.Property(alt, "StorageState"));
        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(lab, "StorageState"));
        Assert.Equal(altJson, ParkedSandbox.Property(altAgain, "StorageState"));
        Assert.Equal(box.StateRoot, Path.GetDirectoryName(box.State));
    }

    // The second site named by UICHECK_SITE instead of by the test: its own directory too. (One failure per test: the
    // NUnit context outside NUnit gathers a second one into a "multiple failures" message.)
    [Fact]
    public async Task State_ASecondSiteByTheVariableUnderOneRoot_ReadsItsOwnDirectoryAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        _ = new LabParked("lab").ContextOptions();
        _ = env.Set("UICHECK_SITE", "alt");

        string message = Failure(new LabParked("lab"));

        Assert.Equal(LoginProbe.Expired(box.Profile("alt")).Line, message);
        AssertNoLeak(message, box);
    }

    // ---- the old layout: a login state right in UICHECK_STATE_DIR (#32) ----

    // The variable still names the directory of one site: the test fails on the line that says to move the file, with
    // neither the directory nor the file nor a cookie in it, and the file is left where it is.
    [Fact]
    public async Task State_ALoginStateRightInTheRoot_IsTheOldLayoutLineAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.StateRoot);
        using ParkedEnv env = box.Env();
        string[] before = ParkedSandbox.Listing(box.Root);

        string message = Failure(new LabParked("lab"));

        Assert.Equal(OldLayoutLine, message);
        AssertNoLeak(WithoutTheMoveInstruction(message), box);
        Assert.DoesNotContain(box.StateRoot, message, StringComparison.Ordinal);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    // The old layout is said before anything else of the site: a site the file does not have gets the same line, even
    // with a login in the directory of a site beside the old one.
    [Fact]
    public async Task State_ALoginStateRightInTheRoot_IsTheOldLayoutLineBeforeTheSiteIsLookedUpAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.StateRoot);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("ghost"));

        Assert.Equal(OldLayoutLine, message);
        AssertNoLeak(WithoutTheMoveInstruction(message), box);
    }

    // The line of the old layout names the file to move by its bare name, on purpose: that one instruction is taken
    // out before the look for a leak, so that any other mention of the file or a path is still seen.
    private static string WithoutTheMoveInstruction(string message) =>
        message.Replace("move storage-state.json into", "move into", StringComparison.Ordinal);

    [Fact]
    public async Task State_TheSameSiteTwiceFromOneOverriddenStateDirectory_LoadsBothTimesAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();

        object first = new LabParked("lab").ContextOptions();
        object second = new LabParked("lab").ContextOptions();

        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(first, "StorageState"));
        Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(second, "StorageState"));
    }

    // Without the variable each site has its own directory below the state root: both load, in either order.
    [Fact]
    public async Task State_TwoSitesWithoutTheVariable_BothLoadAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        string xdg = Path.Combine(box.Root, "xdg");
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "lab"));
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "alt"));
        using ParkedEnv env = UserStateRoot(box.Env(), xdg);

        object[] options =
        [
            new LabParked("lab").ContextOptions(),
            new LabParked("alt").ContextOptions(),
            new LabParked("lab").ContextOptions(),
        ];

        Assert.All(options, option => Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(option, "StorageState")));
    }

    [Fact]
    public async Task State_Missing_IsExactlyTheExpiredLineOfTheProbeAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.StateOf("alt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
        using ParkedEnv env = box.Env().Set("UICHECK_SITE", "alt");

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "alt", message);
    }

    [Fact]
    public async Task State_ThatIsALink_IsRefusedWithoutAPathOrACookieAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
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
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        _ = Directory.CreateDirectory(box.State);
        string target = Path.Combine(box.Root, "nowhere-" + ParkedSandbox.DirectorySecret);
        _ = File.CreateSymbolicLink(box.StateFile, target);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("lab"));

        Assert.Equal(RefusedLine + "lab", message);
        AssertNoLeak(message, box);
        Assert.False(File.Exists(target));
    }

    // ---- the claim without the variable, and the case of the path (fix #45 round 2, item 3) ----

    // The sites of the claim tests: lab and alt, and Lab, a name that differs from lab in case only.
    private static string CaseSitesJson()
    {
        const string plain = "\"baseUrl\": \"http://127.0.0.1:9\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" }";
        return "{ \"sites\": { \"lab\": { " + plain + " }, \"alt\": { " + plain + " }, \"Lab\": { " + plain + " } } }";
    }

    // Without the variable two sites still load from their own directories, and the first keeps loading after the
    // second.
    [Fact]
    public async Task State_TwoSitesWithoutTheVariable_StillLoadAfterTheClaimOfEveryDirectoryAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, CaseSitesJson(), TestContext.Current.CancellationToken);
        string xdg = Path.Combine(box.Root, "xdg");
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "alt"));
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "lab"));
        using ParkedEnv env = UserStateRoot(box.Env(), xdg);

        object[] options =
        [
            new LabParked("alt").ContextOptions(),
            new LabParked("lab").ContextOptions(),
            new LabParked("alt").ContextOptions(),
        ];

        Assert.All(options, option => Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(option, "StorageState")));
    }

    // Two site names that differ in case only: without the variable they are two directories on Linux (uicheck/lab
    // and uicheck/Lab), yet the claim ignores the case of the path, so the second is refused with the line of
    // another site. What the code does, on every system.
    [Fact]
    public async Task State_TwoSiteNamesThatDifferInCaseOnlyWithoutTheVariable_TheSecondIsRefusedAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, CaseSitesJson(), TestContext.Current.CancellationToken);
        string xdg = Path.Combine(box.Root, "xdg");
        await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "lab"));
        if (!File.Exists(Path.Combine(xdg, "uicheck", "Lab", "storage-state.json")))
        {
            await ParkedSandbox.WriteStateAsync(Path.Combine(xdg, "uicheck", "Lab"));
        }

        using ParkedEnv env = UserStateRoot(box.Env(), xdg);
        _ = new LabParked("lab").ContextOptions();

        string message = Failure(new LabParked("Lab"));

        Assert.Equal(OtherSiteLine, message);
        AssertNoLeak(message, box);
    }

    // The root reached by a path in another case: a second site gets a directory of its own below it, so it is never
    // refused for the first (on Linux the root in upper case has no state: expired; where the file system ignores the
    // case alt has no login either).
    [Fact]
    public async Task State_TheRootInAnotherCaseForASecondSite_IsNotTheOtherSiteLineAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        string otherCase = Path.Combine(box.Root, Path.GetFileName(box.StateRoot).ToUpperInvariant());
        using ParkedEnv env = box.Env();
        _ = new LabParked("lab").ContextOptions();
        _ = env.Set("UICHECK_STATE_DIR", otherCase);

        string message = Failure(new LabParked("alt"));

        Assert.Equal(LoginProbe.Expired(box.Profile("alt")).Line, message);
        AssertNoLeak(message, box);
        Assert.DoesNotContain(otherCase, message, StringComparison.Ordinal);
    }

    // The same site from the root in another case: still its own claim, so it is not refused for another site
    // (it loads where the file system ignores case; on Linux the root in upper case has no state: expired).
    [Fact]
    public async Task State_TheRootInAnotherCaseForTheSameSite_IsNotTheOtherSiteLineAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        string otherCase = Path.Combine(box.Root, Path.GetFileName(box.StateRoot).ToUpperInvariant());
        using ParkedEnv env = box.Env();
        _ = new LabParked("lab").ContextOptions();
        _ = env.Set("UICHECK_STATE_DIR", otherCase);

        if (Directory.Exists(otherCase))
        {
            object options = new LabParked("lab").ContextOptions();
            Assert.Equal(ParkedSandbox.StateJson, ParkedSandbox.Property(options, "StorageState"));
            return;
        }

        Assert.Equal(LoginProbe.Expired(box.Profile("lab")).Line, Failure(new LabParked("lab")));
    }

    // ---- the login state bound to its site (fix #45 round 2, item 4) ----

    private const string AnotherSiteLine = "login state is for another site: run uicheck login ";

    private const string OtherDomain = "elsewhere-domain.test";

    // The sites of the binding tests: named hosts (one of them a domain of two labels, and the same with a trailing
    // dot), localhost, an IPv4 and an IPv6 host.
    private static string HostSitesJson()
    {
        static string Site(string name, string baseUrl) =>
            "\"" + name + "\": { \"baseUrl\": \"" + baseUrl + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }";
        return "{ \"sites\": { "
            + Site("web", "https://app.example.com") + ", "
            + Site("loc", "http://localhost:9") + ", "
            + Site("ip4", "http://127.0.0.1:9") + ", "
            + Site("ip6", "http://[::1]:9") + ", "
            + Site("shop", "https://shop.example.com") + ", "
            + Site("apex", "https://example.com") + ", "
            + Site("apexdot", "https://example.com.") + ", "
            + Site("intra", "http://intranet")
            + " } }";
    }

    // A state with one cookie per domain, each with the recognisable value and a path.
    private static string CookieState(params string[] domains)
    {
        IEnumerable<string> cookies = domains.Select(domain =>
            "{\"name\":\"s\",\"value\":\"" + ParkedSandbox.CookieSecret + "\",\"domain\":\"" + domain
            + "\",\"path\":\"/" + ParkedSandbox.DirectorySecret + "\",\"expires\":-1,\"httpOnly\":true,\"secure\":false,\"sameSite\":\"Lax\"}");
        return "{\"cookies\":[" + string.Join(',', cookies) + "],\"origins\":[]}";
    }

    // The state of the login of the site, as the file holds it, owner-only.
    private static async Task WriteRawStateAsync(string directory, string json)
    {
        _ = Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "storage-state.json");
        await File.WriteAllTextAsync(file, json, TestContext.Current.CancellationToken);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    // The options of the context of that site for that state; null and the message when the test fails.
    private static async Task<(object? Options, string? Message)> OptionsForAsync(string site, string json)
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, HostSitesJson(), TestContext.Current.CancellationToken);
        await WriteRawStateAsync(box.StateOf(site), json);
        using ParkedEnv env = box.Env();
        try
        {
            return (new LabParked(site).ContextOptions(), null);
        }
        catch (NUnit.Framework.AssertionException failure)
        {
            AssertNoLeak(failure.Message, box);
            return (null, failure.Message);
        }
    }

    // Every cookie for another host: exactly the line, with no domain, no path and no cookie value in it. Fails on
    // 7165f5c (the state of another site went into the context).
    [Theory]
    [InlineData("web", OtherDomain)]
    [InlineData("web", "evilexample.com")]
    [InlineData("web", ".evilexample.com")]
    [InlineData("web", "ample.com")]
    [InlineData("web", "sub.app.example.com")]
    [InlineData("web", "app.example.com.evil.test")]
    [InlineData("web", "")]
    [InlineData("web", ".")]
    [InlineData("loc", OtherDomain)]
    [InlineData("loc", "sub.localhost")]
    [InlineData("ip4", "0.0.1")]
    [InlineData("ip4", ".0.0.1")]
    [InlineData("ip4", "localhost")]
    [InlineData("ip4", "127.0.0.2")]
    [InlineData("ip6", "::2")]
    public async Task ContextOptions_AStateWhoseCookiesAreAllForAnotherHost_FailsWithTheLineOnlyAsync(string site, string domain)
    {
        (object? options, string? message) = await OptionsForAsync(site, CookieState(domain, OtherDomain));

        Assert.Null(options);
        Assert.Equal(AnotherSiteLine + site, message);
        Assert.DoesNotContain(OtherDomain, message, StringComparison.Ordinal);
        Assert.DoesNotContain("example", message, StringComparison.Ordinal);
        Assert.DoesNotContain("/", message, StringComparison.Ordinal);
        Assert.DoesNotContain("expires", message, StringComparison.Ordinal);
    }

    // A cookie for the host itself, or a domain cookie (leading dot) for a parent domain (a named host only): the
    // state loads as it is. Localhost and an IP host match exactly; the case of the domain does not matter.
    [Theory]
    [InlineData("web", "app.example.com")]
    [InlineData("web", ".app.example.com")]
    [InlineData("web", ".example.com")]
    [InlineData("web", "APP.Example.COM")]
    [InlineData("loc", "localhost")]
    [InlineData("loc", ".localhost")]
    [InlineData("ip4", "127.0.0.1")]
    [InlineData("ip6", "::1")]
    [InlineData("ip6", "[::1]")]
    public async Task ContextOptions_AStateWithACookieForTheHost_LoadsAsItIsAsync(string site, string domain)
    {
        string json = CookieState(OtherDomain, domain);

        (object? options, string? message) = await OptionsForAsync(site, json);

        Assert.Null(message);
        Assert.Equal(json, ParkedSandbox.Property(options!, "StorageState"));
    }

    // A state with no cookies, one that is not JSON, not an object, without a cookies array, or with cookies that are
    // no objects or have a domain that is no string beside one for the host: today's path, the state loads as it is.
    [Theory]
    [InlineData("{\"cookies\":[],\"origins\":[]}")]
    [InlineData("not json " + ParkedSandbox.CookieSecret)]
    [InlineData("[]")]
    [InlineData("{\"origins\":[]}")]
    [InlineData("{\"cookies\":{\"domain\":\"elsewhere-domain.test\"}}")]
    [InlineData("{\"cookies\":null}")]
    [InlineData("{\"cookies\":[\"x\",{\"domain\":7},{\"domain\":\"127.0.0.1\"}]}")]
    public async Task ContextOptions_AStateWithNoCookiesOrThatDoesNotParse_LoadsAsTodayAsync(string json)
    {
        (object? options, string? message) = await OptionsForAsync("ip4", json);

        Assert.Null(message);
        Assert.Equal(json, ParkedSandbox.Property(options!, "StorageState"));
    }

    // Cookies none of which has a domain (no domain, a domain that is no string, a cookie that is no object): no
    // cookie matches the host, so the code refuses the state with the line of another site. What it does today.
    [Theory]
    [InlineData("{\"cookies\":[{\"name\":\"s\",\"value\":\"" + ParkedSandbox.CookieSecret + "\"}]}")]
    [InlineData("{\"cookies\":[{\"name\":\"s\",\"domain\":7}]}")]
    [InlineData("{\"cookies\":[\"" + ParkedSandbox.CookieSecret + "\"]}")]
    public async Task ContextOptions_AStateWhoseCookiesHaveNoDomain_IsRefusedAsForAnotherSiteAsync(string json)
    {
        (object? options, string? message) = await OptionsForAsync("ip4", json);

        Assert.Null(options);
        Assert.Equal(AnotherSiteLine + "ip4", message);
    }

    // ---- a cookie domain of one label (#45) ----

    // The only cookie of the state is for a bare top-level domain: a domain of one label matches the host exactly,
    // never as a suffix, so the state is for another site. Fails before #45 (com passed as a dot-suffix of the host).
    [Theory]
    [InlineData("shop", "com")]
    [InlineData("shop", ".com")]
    [InlineData("shop", "COM")]
    [InlineData("web", "com")]
    [InlineData("web", ".com")]
    [InlineData("intra", "other")]
    [InlineData("intra", "localhost")]
    [InlineData("loc", "com")]
    public async Task ContextOptions_AStateWhoseOnlyCookieIsForOneLabelThatIsNotTheHost_FailsWithTheLineOnlyAsync(string site, string domain)
    {
        (object? options, string? message) = await OptionsForAsync(site, CookieState(domain));

        Assert.Null(options);
        Assert.Equal(AnotherSiteLine + site, message);
        Assert.DoesNotContain("com", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/", message, StringComparison.Ordinal);
    }

    // A domain cookie (leading dot) for a parent of more labels still matches as a dot-suffix, a one-label host still
    // matches itself, and localhost still matches exactly: the state loads as it is.
    [Theory]
    [InlineData("shop", ".example.com")]
    [InlineData("shop", ".EXAMPLE.COM")]
    [InlineData("shop", "shop.example.com")]
    [InlineData("intra", "intranet")]
    [InlineData("intra", ".intranet")]
    [InlineData("intra", "INTRANET")]
    [InlineData("loc", "localhost")]
    public async Task ContextOptions_AStateWhoseOnlyCookieIsForTheHostOrAParentOfMoreLabels_LoadsAsItIsAsync(string site, string domain)
    {
        string json = CookieState(domain);

        (object? options, string? message) = await OptionsForAsync(site, json);

        Assert.Null(message);
        Assert.Equal(json, ParkedSandbox.Property(options!, "StorageState"));
    }

    // A cookie of one label beside a domain cookie for a parent: the state is this site's, as any matching cookie
    // makes it.
    [Fact]
    public async Task ContextOptions_ACookieOfOneLabelBesideOneForAParent_LoadsAsItIsAsync()
    {
        string json = CookieState("com", ".example.com");

        (object? options, string? message) = await OptionsForAsync("shop", json);

        Assert.Null(message);
        Assert.Equal(json, ParkedSandbox.Property(options!, "StorageState"));
    }

    // ---- a host-only cookie and a trailing dot (#45 round 2) ----

    // A domain without a leading dot is a host-only cookie: a parent domain of the host without the dot matches the
    // host exactly only, so the state is for another site. Fails before 267591f (a parent passed as a dot-suffix).
    [Theory]
    [InlineData("shop", "example.com")]
    [InlineData("shop", "EXAMPLE.COM")]
    [InlineData("shop", "example.com.")]
    [InlineData("web", "example.com")]
    public async Task ContextOptions_AStateWhoseOnlyCookieIsHostOnlyForAParent_FailsWithTheLineOnlyAsync(string site, string domain)
    {
        (object? options, string? message) = await OptionsForAsync(site, CookieState(domain));

        Assert.Null(options);
        Assert.Equal(AnotherSiteLine + site, message);
        Assert.DoesNotContain("example", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/", message, StringComparison.Ordinal);
    }

    // A crafted domain with a trailing dot (com., .com.) is a one-label domain once the dot is dropped: it matches
    // the host exactly only, never as a suffix of example.com, so the state is for another site.
    [Theory]
    [InlineData("apex", "com.")]
    [InlineData("apex", ".com.")]
    [InlineData("apex", "COM.")]
    [InlineData("apexdot", "com.")]
    [InlineData("apexdot", ".com.")]
    public async Task ContextOptions_AStateWhoseOnlyCookieIsATopLevelDomainWithATrailingDot_FailsWithTheLineOnlyAsync(string site, string domain)
    {
        (object? options, string? message) = await OptionsForAsync(site, CookieState(domain));

        Assert.Null(options);
        Assert.Equal(AnotherSiteLine + site, message);
        Assert.DoesNotContain("com", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/", message, StringComparison.Ordinal);
    }

    // One trailing dot is dropped from both the cookie domain and the host: a host-only cookie for example.com. or
    // example.com matches the host example.com, with or without the trailing dot in its base URL.
    [Theory]
    [InlineData("apex", "example.com.")]
    [InlineData("apex", "example.com")]
    [InlineData("apex", ".example.com.")]
    [InlineData("apexdot", "example.com")]
    [InlineData("apexdot", "example.com.")]
    public async Task ContextOptions_AStateWhoseOnlyCookieIsForTheHostWithATrailingDot_LoadsAsItIsAsync(string site, string domain)
    {
        string json = CookieState(domain);

        (object? options, string? message) = await OptionsForAsync(site, json);

        Assert.Null(message);
        Assert.Equal(json, ParkedSandbox.Property(options!, "StorageState"));
    }

    // A public suffix of more labels is not detected, by design (no list of the public suffixes): a domain cookie for
    // .co.uk passes for shop.example.co.uk as a dot-suffix (Chromium never stores such a cookie). What the code does.
    [Fact]
    public async Task ContextOptions_ACookieForAPublicSuffixOfTwoLabels_IsNotDetectedAsync()
    {
        using ParkedSandbox box = new();
        string json = CookieState(".co.uk");
        await File.WriteAllTextAsync(box.SitesFile, "{ \"sites\": { \"uk\": { \"baseUrl\": \"https://shop.example.co.uk\", "
            + "\"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }", TestContext.Current.CancellationToken);
        await WriteRawStateAsync(box.StateOf("uk"), json);
        using ParkedEnv env = box.Env();

        object options = new LabParked("uk").ContextOptions();

        Assert.Equal(json, ParkedSandbox.Property(options, "StorageState"));
    }

    // The check comes after the refusals of the file: a state that is not owner-only is still refused as before.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ContextOptions_AStateForAnotherSiteThatIsNotOwnerOnly_IsTheRefusedLineAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, HostSitesJson(), TestContext.Current.CancellationToken);
        await WriteRawStateAsync(box.StateOf("web"), CookieState(OtherDomain));
        File.SetUnixFileMode(Path.Combine(box.StateOf("web"), "storage-state.json"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
        using ParkedEnv env = box.Env();

        string message = Failure(new LabParked("web"));

        Assert.Equal(RefusedLine + "web", message);
    }
}
