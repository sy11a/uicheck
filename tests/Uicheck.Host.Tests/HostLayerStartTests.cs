using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Host.Tests;

// The start of a host with a layer (#34): the layer gets the profile before the first command and may take
// only the listed names of the core; a refused layer fails the start with exit 2 and one line.
[Collection("host")]
public sealed class HostLayerStartTests
{
    private static SiteProfile Profile(string origin = "http://127.0.0.1:41234/")
    {
        return new()
        {
            Name = "default",
            BaseUrl = new Uri(origin),
            LoginProbe = new SiteLoginProbe { Url = new Uri(new Uri(origin), "/p"), Selector = "#x" },
        };
    }

    // The names of the core of a host with a browser: the commands of the host and of the browser. This
    // pins the list of the names a layer may take to map alone: every other name of the core refuses the
    // start, and map over a core map starts; widening the list is a deliberate edit of these tests.
    public static TheoryData<string> CoreNames()
    {
        using FakeBrowser browser = new();
        TheoryData<string> names = ["ping", "stop", "mark"];
        foreach (IHostCommand command in BrowserRegistration.Commands(browser))
        {
            names.Add(command.Name);
        }

        return names;
    }

    private static HostOptions Options(FakeLayer layer, SiteProfile? profile, params string[] browserNames)
    {
        return new()
        {
            Profile = profile,
            SiteLayer = layer,
            BrowserFactory = _ =>
            {
                FakeBrowser browser = new();
                IHostCommand[] commands = [.. BrowserRegistration.Commands(browser), .. browserNames.Select(name => new FakeCommand(name))];
                return (browser, commands);
            },
        };
    }

    private static async Task<HostOutcome> RunAsync(TempState state, HostOptions options)
    {
        using HostServer server = new(state.Paths, options, Environment.ProcessId);
        return await server.RunAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(15), TimeProvider.System, TestContext.Current.CancellationToken);
    }

    [Theory]
    [MemberData(nameof(CoreNames))]
    public async Task Start_ALayerCommandWithANameOfTheCore_ExitsCode2WithTheLineAsync(string name)
    {
        using TempState state = new();
        FakeLayer layer = new(name);

        HostOutcome outcome = await RunAsync(state, Options(layer, Profile()));

        Assert.Equal(2, outcome.Code);
        Assert.Equal("layer command takes a core name: " + name, outcome.Message);
        Assert.False(File.Exists(state.Paths.LogPath));
    }

    // Two commands of the layer under one name: the start fails, whether the name is a new one or the one
    // name of the core a layer may take.
    [Theory]
    [InlineData("extra", "extra")]
    [InlineData("map", "map")]
    [InlineData("extra", "other", "extra")]
    public async Task Start_TwoLayerCommandsWithOneName_ExitsCode2WithTheLineAsync(params string[] names)
    {
        using TempState state = new();
        FakeLayer layer = new(names);
        string twice = names.GroupBy(name => name, StringComparer.Ordinal).Single(group => group.Skip(1).Any()).Key;

        HostOutcome outcome = await RunAsync(state, Options(layer, Profile(), "map"));

        Assert.Equal(2, outcome.Code);
        Assert.Equal("layer command named twice: " + twice, outcome.Message);
        Assert.False(File.Exists(state.Paths.LogPath));
    }

    [Fact]
    public async Task Start_ALayerCommandNamedMapOverACoreMap_StartsAndTheLayerAnswersAsync()
    {
        using TempState state = new();
        FakeLayer layer = new("map", "extra");
        await using RunningHost host = await RunningHost.StartAsync(state, Options(layer, Profile(), "map"));

        HostReply map = await Wire.AskAsync(host.Paths, "default", 15_000, "map");
        HostReply extra = await Wire.AskAsync(host.Paths, "default", 15_000, "extra");

        Assert.False(host.Outcome.IsCompleted);
        Assert.Equal("layer map", map.Line);
        Assert.Equal("layer extra", extra.Line);
    }

    [Fact]
    public async Task Start_TheLayerGetsTheProfileBeforeTheFirstCommandAsync()
    {
        using TempState state = new();
        FakeLayer layer = new();
        SiteProfile profile = Profile();
        await using RunningHost host = await RunningHost.StartAsync(state, Options(layer, profile));

        Assert.False(host.Outcome.IsCompleted);
        Assert.Same(profile, Assert.Single(layer.Given));
    }

    [Fact]
    public async Task Start_ALayerThatServesAnotherSite_ExitsCode2WithTheLineAsync()
    {
        using TempState state = new();
        FakeLayer layer = new();
        Assert.True(layer.ForSite(Profile("http://127.0.0.1:41235/")));

        HostOutcome outcome = await RunAsync(state, Options(layer, Profile()));

        Assert.Equal(2, outcome.Code);
        Assert.Equal("the layer serves another site", outcome.Message);
        Assert.False(File.Exists(state.Paths.LogPath));
    }

    [Fact]
    public async Task Start_ALayerAndNoProfile_StartsWithoutAskingTheLayerAsync()
    {
        using TempState state = new();
        FakeLayer layer = new();
        await using RunningHost host = await RunningHost.StartAsync(state, Options(layer, profile: null));

        HostReply ping = await Wire.AskAsync(host.Paths, "default", 15_000, "ping");

        Assert.Equal(0, ping.Code);
        Assert.Empty(layer.Given);
    }

    // A site without a profile (#99): a command of the browser answers the line of the setup with exit 3, not 2,
    // before its arguments and before any browser comes up.
    [Theory]
    [InlineData("open", "http://127.0.0.1:41234/")]
    [InlineData("get", "#x")]
    public async Task BrowserCommand_ASiteWithoutAProfile_AnswersNoProfileExit3Async(params string[] args)
    {
        using TempState state = new();
        HostOptions options = new()
        {
            BrowserFactory = _ =>
            {
                FakeBrowser browser = new();
                return (browser, BrowserRegistration.Commands(browser));
            },
        };
        await using RunningHost host = await RunningHost.StartAsync(state, options);

        HostReply reply = await Wire.AskAsync(host.Paths, "default", 15_000, args);

        Assert.Equal(("no profile for site default: add it to sites.json", 3), (reply.Line, reply.Code));
    }

    // A browser that never launches: the host only needs it to make the table of the commands.
    private sealed class FakeBrowser : IHostBrowser
    {
        public int Generation => 0;

        public bool IsAlive => false;

        public Task<bool> EnsureAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> RestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) =>
            throw new InvalidOperationException("no browser in this test");

        public void Dispose()
        {
        }
    }

    // A command that answers its own name: "layer <name>".
    private sealed class FakeCommand(string name) : IHostCommand
    {
        public string Name => name;

        public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken) =>
            Task.FromResult(new Answer("layer " + name, ExitCode.Ok));
    }

    // A layer with commands of the given names that serves the origin of the first profile it is given.
    private sealed class FakeLayer(params string[] names) : IHostLayer
    {
        private Uri? _site;

        public List<SiteProfile> Given { get; } = [];

        public string Name => "fake";

        public bool ForSite(SiteProfile profile)
        {
            Given.Add(profile);
            _site ??= profile.BaseUrl;
            return SiteOrigin.Same(_site, profile.BaseUrl);
        }

        public IReadOnlyList<IHostCommand> Commands(IHostBrowser host) => [.. names.Select(name => new FakeCommand(name))];

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);
    }
}
