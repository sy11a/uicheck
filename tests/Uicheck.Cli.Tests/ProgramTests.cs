using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Cli.Tests;

// The console and the environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class ProgramTests
{
    [Fact]
    public void Run_Version_ReturnsZero()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string _) = sandbox.Run("--version");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_Help_ReturnsZero()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string _) = sandbox.Run("--help");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_UnknownOption_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string error) = sandbox.Run("--no-such-option");

        Assert.Equal(2, exitCode);
        _ = Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Run_UnknownCommand_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string error) = sandbox.Run("frobnicate");

        Assert.Equal(2, exitCode);
        _ = Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Run_MoreWithBadOption_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string _) = sandbox.Run("more", "1", "--bogus");

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void Run_MoreWithNonNumericSequence_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string _) = sandbox.Run("more", "abc");

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void Run_MoreOnPreparedSpill_ReturnsZeroAndOneLine()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(12));

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(0, exitCode);
        Assert.Equal("1 lines 0-11 of 12: " + string.Join("; ", Items(12)) + "\n", output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_MoreWithFrom_ReadsFromThatLine()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(12));

        (int exitCode, string output, string _) = sandbox.Run("more", "1", "--from", "10");

        Assert.Equal(0, exitCode);
        Assert.Equal("1 lines 10-11 of 12: item11; item12", output.TrimEnd());
    }

    [Fact]
    public void Run_MoreWithMissingSequence_ReturnsUnavailable()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(12));

        (int exitCode, string output, string _) = sandbox.Run("more", "9");

        Assert.Equal(3, exitCode);
        Assert.Equal("no output 9", output.TrimEnd());
    }

    [Fact]
    public void Run_Session_ReadsThatSessionsOutDirectory()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("x", Items(12));

        (int exitCode, string output, string _) = sandbox.Run("--session", "x", "more", "1");
        (int otherCode, string _, string _) = sandbox.Run("more", "1");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("1 lines 0-11 of 12: item1;", output, StringComparison.Ordinal);
        Assert.Equal(3, otherCode);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a b")]
    [InlineData("a\u001b[31m")]
    public void Run_BadSiteName_ReturnsUsageOnEveryCommand(string site)
    {
        using CliSandbox sandbox = new();

        (int moreCode, string _, string moreError) = sandbox.Run("--site", site, "more", "1");
        (int pingCode, string _, string pingError) = sandbox.Run("--site", site, "ping");

        Assert.Equal(2, moreCode);
        // Only a plain name (letters, digits, dot, underscore, dash) is echoed.
        string expected = site is ".." or "." ? "bad site name: " + site : "bad site name";
        Assert.Equal(expected, moreError.Trim());
        Assert.Equal(2, pingCode);
        Assert.Equal(expected, pingError.Trim());
        Assert.DoesNotContain('\u001b', moreError + pingError);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // m11: a session name breaks the rule of a site name -> the fixed line "bad session name", exit 2, on the
    // host commands and on more; the name is never echoed, and no state directory (so no host) is made.
    [Theory]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a b")]
    [InlineData("-a")]
    [InlineData("a\u001b[31m")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Run_BadSessionName_ReturnsUsageWithAFixedLineOnEveryCommand(string session)
    {
        using CliSandbox sandbox = new();

        (int moreCode, string moreOut, string moreError) = sandbox.Run("--session", session, "more", "1");
        (int pingCode, string pingOut, string pingError) = sandbox.Run("--session", session, "ping");
        (int stopCode, string stopOut, string stopError) = sandbox.Run("--session", session, "stop");
        (int openCode, string openOut, string openError) = sandbox.Run("--session", session, "open", "x");

        Assert.Equal((2, "bad session name"), (moreCode, moreOut.Trim()));
        Assert.Equal((2, "bad session name"), (pingCode, pingOut.Trim()));
        Assert.Equal((2, "bad session name"), (stopCode, stopOut.Trim()));
        Assert.Equal((2, "bad session name"), (openCode, openOut.Trim()));
        Assert.Equal(string.Empty, moreError + pingError + stopError + openError);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_EmptySessionName_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int moreCode, string moreOut, string _) = sandbox.Run("--session", string.Empty, "more", "1");
        (int pingCode, string pingOut, string _) = sandbox.Run("--session", string.Empty, "ping");

        Assert.Equal((2, "bad session name"), (moreCode, moreOut.Trim()));
        Assert.Equal((2, "bad session name"), (pingCode, pingOut.Trim()));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // The longest session name (64 characters) and one with every allowed kind of character are sessions.
    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("A9.b_c-d")]
    public void Run_ValidSessionName_ReadsThatSession(string session)
    {
        using CliSandbox sandbox = new();
        sandbox.Spill(session, Items(12));

        (int exitCode, string output, string _) = sandbox.Run("--session", session, "more", "1");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("1 lines 0-11 of 12: item1;", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_BadSiteNameOf65Characters_ReturnsUsage()
    {
        using CliSandbox sandbox = new();
        string site = new('a', 65);

        (int exitCode, string _, string error) = sandbox.Run("--site", site, "more", "1");

        Assert.Equal(2, exitCode);
        Assert.Equal("bad site name", error.Trim());
    }

    [Fact]
    public void Run_SitesFileWithAnUnknownProperty_ReturnsUsageWithItsLine()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites("{ \"sites\": { \"a\": { \"bogus\": 1 } } }");

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(2, exitCode);
        Assert.Equal("sites.json: unknown property 'bogus' (line 1)", output.Trim());
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_SitesFileThatIsNotJson_ReturnsUsageForEveryCommand()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites("{ not json");

        (int moreCode, string moreOutput, string _) = sandbox.Run("more", "1");
        (int pingCode, string pingOutput, string _) = sandbox.Run("ping");

        Assert.Equal(2, moreCode);
        Assert.Equal(2, pingCode);
        Assert.StartsWith("sites.json: ", moreOutput, StringComparison.Ordinal);
        Assert.StartsWith("sites.json: ", pingOutput, StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_SiteWithALayerThatIsNotCompiled_ReturnsUsage()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(
            "{ \"sites\": { \"default\": { \"baseUrl\": \"http://x/\", \"layer\": \"nolayer\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }");

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(2, exitCode);
        Assert.Equal("unknown layer: nolayer", output.Trim());
    }

    [Fact]
    public void Run_MoreWithoutASitesFile_StillWorks()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(12));

        (int exitCode, string _, string _) = sandbox.Run("more", "1");

        Assert.Equal(0, exitCode);
        Assert.False(File.Exists(sandbox.SitesFile));
    }

    [Fact]
    public void Run_LoginWithoutASitesFile_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string _) = sandbox.Run("login", "lab");

        Assert.Equal(2, exitCode);
        Assert.Equal("no sites.json: " + sandbox.SitesFile, output.Trim());
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_LoginWithAnUnknownSite_ReturnsUsage()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(
            "{ \"sites\": { \"lab\": { \"baseUrl\": \"http://127.0.0.1:1/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }");

        (int exitCode, string output, string _) = sandbox.Run("login", "other");

        Assert.Equal(2, exitCode);
        Assert.Equal("unknown site: other", output.Trim());
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_LoginWithABadSiteName_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string error) = sandbox.Run("login", "a/b");

        Assert.Equal(2, exitCode);
        Assert.Equal("bad site name", error.Trim());
    }

    [Fact]
    public void Run_LoginWithoutASite_ReturnsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string _) = sandbox.Run("login");

        Assert.Equal(2, exitCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    public void Run_LoginWithTimeoutOutOfRange_ReturnsUsage(string minutes)
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(
            "{ \"sites\": { \"lab\": { \"baseUrl\": \"http://127.0.0.1:1/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }");

        (int exitCode, string _, string _) = sandbox.Run("login", "lab", "--timeout-minutes", minutes);

        Assert.Equal(2, exitCode);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_MoreWithASymlinkedStateDirectory_ReturnsUnavailable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "target");
        _ = Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        sandbox.MakeStateRoot();
        _ = Directory.CreateSymbolicLink(sandbox.StatePath, target);

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(3, exitCode);
        Assert.Equal("state directory is a symbolic link: " + sandbox.StatePath, output.Trim());
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_MoreWithAStateDirectoryThatIsNotOwnerOnly_ReturnsUnavailable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(3));
        File.SetUnixFileMode(
            sandbox.StatePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(3, exitCode);
        Assert.Equal("state directory is not owner-only: " + sandbox.StatePath, output.Trim());
    }

    // UICHECK_STATE_DIR is a root: the state of the default site is the directory "default" below it.
    [Fact]
    public void Run_MoreReadsTheSpillOfTheDirectoryOfTheSiteBelowTheRoot()
    {
        using CliSandbox sandbox = new();
        sandbox.Spill("default", Items(12));

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("1 lines 0-11 of 12: item1;", output, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(sandbox.StateRoot, "default"), sandbox.StatePath);
        Assert.Equal([sandbox.StatePath], Directory.GetFileSystemEntries(sandbox.StateRoot));
    }

    // Two sites under one UICHECK_STATE_DIR: two directories, and each reads only its own spills.
    [Fact]
    public void Run_TwoSitesUnderOneRoot_EachReadsItsOwnDirectory()
    {
        using CliSandbox sandbox = new();
        sandbox.SpillFor("lab", "default", Items(12));
        sandbox.SpillFor("alt", "default", Items(11));

        (int labCode, string labOutput, string _) = sandbox.Run("--site", "lab", "more", "1");
        (int altCode, string altOutput, string _) = sandbox.Run("--site", "alt", "more", "1");
        (int otherCode, string otherOutput, string _) = sandbox.Run("--site", "other", "more", "1");

        Assert.Equal((0, "1 lines 0-11 of 12: " + string.Join("; ", Items(12))), (labCode, labOutput.TrimEnd()));
        Assert.Equal((0, "1 lines 0-10 of 11: " + string.Join("; ", Items(11))), (altCode, altOutput.TrimEnd()));
        Assert.Equal((3, "no output 1"), (otherCode, otherOutput.TrimEnd()));
        string[] entries = [.. Directory.GetFileSystemEntries(sandbox.StateRoot).Order(StringComparer.Ordinal)];
        Assert.Equal([sandbox.StateOf("alt"), sandbox.StateOf("lab"), sandbox.StateOf("other")], entries);
    }

    // The old layout (a login state right in UICHECK_STATE_DIR): the command stops on one line that says where to move
    // it, exit 3, and nothing is made or moved.
    [Fact]
    public void Run_MoreWithALoginStateRightInTheRoot_ReturnsTheOldLayoutLine()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateRoot();
        string old = Path.Combine(sandbox.StateRoot, "storage-state.json");
        File.WriteAllText(old, "{\"cookies\":[]}");

        (int exitCode, string output, string error) = sandbox.Run("more", "1");
        (int siteCode, string siteOutput, string _) = sandbox.Run("--site", "lab", "more", "1");

        Assert.Equal(3, exitCode);
        Assert.Equal(
            "UICHECK_STATE_DIR is now a root: move " + old + " into " + sandbox.StatePath + Path.DirectorySeparatorChar,
            output.Trim());
        Assert.Equal(string.Empty, error);
        Assert.Equal(3, siteCode);
        Assert.Equal(
            "UICHECK_STATE_DIR is now a root: move " + old + " into " + sandbox.StateOf("lab") + Path.DirectorySeparatorChar,
            siteOutput.Trim());
        Assert.Equal([old], Directory.GetFileSystemEntries(sandbox.StateRoot));
        Assert.Equal("{\"cookies\":[]}", File.ReadAllText(old));
    }

    [Fact]
    public void Run_MoreWithAStateDirectoryInsideAGitWorkTree_ReturnsUsage()
    {
        using CliSandbox sandbox = new();
        _ = Directory.CreateDirectory(Path.Combine(sandbox.Root, ".git"));

        (int exitCode, string output, string _) = sandbox.Run("more", "1");

        Assert.Equal(2, exitCode);
        Assert.Equal("state directory is inside a git work tree: " + sandbox.StatePath, output.Trim());
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Layers_HoldExactlyOneSiteLayer_NamedAcuui()
    {
        ISiteLayer layer = Assert.Single(Program.Layers);

        Assert.Equal("acuui", layer.Name);
    }

    // The overlay of the lab in the test of the layer of the CLI: the counter row of the base
    // stays, but it holds for no build.
    private const string StaleCounterOverlay =
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n"
        + "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \".records-counter\", \"builds\": [\"zzzz\"] } ] }\n}\n}";

    // The host of the lab site of the sandbox, signed in and served by the layer of the CLI: the
    // fixture of the lab, the login state of lab, and a real host of lab in this process that
    // serves the layer the entry point picks for the profile. Gives the fixture, the running
    // server, the task that serves it and the switch that stops it.
    private static async Task<(FixtureServer Fixture, HostServer Server, Task<HostOutcome> Served, CancellationTokenSource Cancel)> ServeAsync(
        CliSandbox sandbox)
    {
        HostPaths paths = new(sandbox.StateOf("lab"), "lab");
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        FixtureServer fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        HostServer? server = null;
        CancellationTokenSource? cancel = null;
        try
        {
            sandbox.MakeStateDirectory("lab");
            SiteProfile profile = await SignInAsync(fixture, paths);
            HostOptions options = new()
            {
                Profile = profile,
                SiteLayer = Program.LayerFor(profile),
                BrowserFactory = made => BrowserFactory.Create(made, Environment.GetEnvironmentVariables()),
            };
            server = new HostServer(paths, options, Environment.ProcessId);
            cancel = new CancellationTokenSource();
            Task<HostOutcome> served = Task.Run(async () => await server.RunAsync(cancel.Token), CancellationToken.None);
            return (fixture, server, served, cancel);
        }
        catch
        {
            cancel?.Dispose();
            server?.Dispose();
            await fixture.DisposeAsync();
            throw;
        }
    }

    // The profile of the lab site on the fixture, with lab signed in on it: the login state lands
    // in the state directory the paths name.
    private static async Task<SiteProfile> SignInAsync(FixtureServer fixture, HostPaths paths)
    {
        SiteProfile profile = new()
        {
            Name = "lab",
            Layer = "acuui",
            Channel = BundledBrowser.Channel,
            BaseUrl = fixture.BaseAddress,
            LoginUrl = new Uri(fixture.BaseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(fixture.BaseAddress, "/__login/home"), Selector = "#signed-in" },
        };
        Answer login = await SiteLogin.SignInAsync(
            profile, paths, TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.Equal("login saved: lab", login.Line);
        return profile;
    }

    // Stops the host the ServeAsync helper started: the switch first, then the task that serves
    // the server, the server, the switch itself and the fixture.
    private static async Task StopAsync(
        FixtureServer fixture, HostServer server, Task<HostOutcome> served, CancellationTokenSource cancel)
    {
        await cancel.CancelAsync();
        _ = await served.WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);
        server.Dispose();
        cancel.Dispose();
        await fixture.DisposeAsync();
    }

    // The layer of the CLI is the one the host of a site serves: it reads the overlay of the site
    // out of the config directory of the user's environment, the environment of this process. With
    // lab.candidates.json in the temporary config directory of the sandbox, the commands of the
    // entry point answer by it; without the file they answer by the base.
    [Fact]
    public async Task Layers_TheLayerOfTheCli_AnswersByTheOverlayOfTheConfigDirectoryAsync()
    {
        using CliSandbox sandbox = new();
        (FixtureServer fixture, HostServer server, Task<HostOutcome> served, CancellationTokenSource cancel) =
            await ServeAsync(sandbox);
        try
        {
            (int openCode, string _, string _) = sandbox.Run("--site", "lab", "open", "TS301000");
            Assert.Equal(0, openCode);
            (int baseCode, string baseOutput, string _) = sandbox.Run("--site", "lab", "get", "Transactions");
            Assert.Equal((0, "10 rows"), (baseCode, baseOutput.TrimEnd()));

            Directory.CreateDirectory(sandbox.ConfigPath);
            await File.WriteAllTextAsync(
                Path.Combine(sandbox.ConfigPath, "lab.candidates.json"),
                StaleCounterOverlay,
                TestContext.Current.CancellationToken);

            (int overlayCode, string overlayOutput, string _) = sandbox.Run("--site", "lab", "get", "Transactions");
            Assert.Equal((0, "10 rows; candidates stale counter"), (overlayCode, overlayOutput.TrimEnd()));
        }
        finally
        {
            await StopAsync(fixture, server, served, cancel);
        }
    }

    private static List<string> Items(int count) =>
        [.. Enumerable.Range(1, count).Select(i => "item" + i.ToString(CultureInfo.InvariantCulture))];
}
