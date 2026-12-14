using System.Reflection;
using Uicheck.Cli.Tests;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Cli.Fault.Tests;

// The dogfood of the elephant guide: a headless Claude Code session (the real `claude` binary) follows "The dogfood scenario"
// of docs/elephant-guide.md against the fixture, with the real uicheck executable (its host a child process of that run).
// The guide is the test: the prompt only names the guide, the site and the vault. Run only when UICHECK_DOGFOOD=1 (the
// release gate sets it): one `claude -p` per run of the class, no retry. The assertions are the contract: uicheck's answers
// in the journal, the shape of Report.md, the known words of the picture, the exported plan runs. It lives in this project
// because it starts processes (large tier, R-025).
//
// The adapter is thin: the scenario knowledge (gate, guide, prompt, tools, budget, pins) is data in elephant-dogfood.json,
// the invocation and the contract checks are the universal AgentDogfoodEngine; what stays here is the setup that needs
// uicheck's own APIs (sites.json, login, skill install, the launcher), as a delegate.
public sealed class ElephantDogfoodTests
{
    private const string Config = "elephant-dogfood.json";

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task TheElephant_FollowingTheGuide_AnswersReportsAndExportsAPlanThatRunsAsync()
    {
        AgentDogfoodConfig config = AgentDogfoodConfig.Load(Path.Combine(AppContext.BaseDirectory, Config));
        AgentDogfoodEngine engine = new(config, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")));
        if (!engine.IsEnabled)
        {
            return;
        }

        Assert.SkipWhen(engine.SkipReason is not null, engine.SkipReason ?? string.Empty);
        engine.EnsureGuide();

        string site = config.Variables["site"];
        using CliSandbox sandbox = new();
        Assert.SkipWhen(new HostPaths(sandbox.StateOf(site), site).SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        await using FixtureServer fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        DogfoodPaths paths = engine.CreatePaths();
        DogfoodTool tool = await SetUpAsync(sandbox, fixture, site, paths);

        DogfoodResult result = await engine.RunAsync(paths, tool);
        Assert.True(result.Passed, result.Failure);
    }

    // The sandbox of the run: the sites.json of the fixture, the login, the skill, the launcher of uicheck.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task<DogfoodTool> SetUpAsync(CliSandbox sandbox, FixtureServer fixture, string site, DogfoodPaths paths)
    {
        string launcher = Path.Combine(paths.Bin, "uicheck");
        WriteLauncher(launcher);

        sandbox.WriteSites("{ \"sites\": { \"" + site + "\": { \"baseUrl\": \"" + fixture.BaseAddress.AbsoluteUri + "\"" + BundledBrowser.ChannelJson() +
            ", \"loginUrl\": \"/__login/auto\", \"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" } } } }");
        sandbox.MakeStateDirectory(site);
        SiteProfile profile = new()
        {
            Name = site,
            Channel = BundledBrowser.Channel,
            BaseUrl = fixture.BaseAddress,
            LoginUrl = new Uri(fixture.BaseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(fixture.BaseAddress, "/__login/home"), Selector = "#signed-in" },
        };
        Answer login = await SiteLogin.SignInAsync(
            profile, new HostPaths(sandbox.StateOf(site), site), TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.Equal("login saved: " + site, login.Line);

        (int skillCode, string skillOut, string skillError) = sandbox.Run("skill", "install", "--claude", "--dir", paths.Work);
        Assert.True(skillCode is 0, "skill install: " + skillOut + skillError);
        return new DogfoodTool(
            launcher,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["UICHECK_STATE_DIR"] = sandbox.StateRoot,
                ["UICHECK_CONFIG_DIR"] = sandbox.ConfigPath,
                ["PATH"] = paths.Bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });
    }

    // The `uicheck` the elephant runs: the built uicheck.dll, started by the dotnet of the outer run.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void WriteLauncher(string launcher)
    {
        string dll = Path.Combine(UicheckOutputDirectory(), "uicheck.dll");
        Assert.True(File.Exists(dll), "uicheck.dll is not built: " + dll);
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host) ? host : "dotnet";
        File.WriteAllText(launcher, "#!/bin/sh\nexec '" + dotnet + "' '" + dll + "' \"$@\"\n");
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the launcher is a shell script");
        File.SetUnixFileMode(launcher, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // Where the referenced project built uicheck.dll.
    private static string UicheckOutputDirectory()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(ElephantDogfoodTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }
}
