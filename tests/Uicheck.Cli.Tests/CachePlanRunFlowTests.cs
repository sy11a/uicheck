using System.IO.Pipes;
using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Cli.Tests;

// `cache` around `uicheck plan run` end to end: the entry point in this process against a real host of the site lab in
// this process (the real pipe, the real commands of the browser, a headless Chromium), signed in, with the build
// settings of the lab page (its bundle sets window.__BUILD__, the server tells its build at /__build). A page that
// shows no build (about:blank before any open) is judged unknown with exit 0, never stale.
[Collection("console")]
public sealed partial class CachePlanRunFlowTests : IAsyncLifetime
{
    private const string Head = "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"/\"],";

    // The line of a page that shows no build: the server's build is b1, the page has no bundle.
    private const string NoPageBuild =
        "build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown";

    private readonly CancellationTokenSource _cancel = new();
    private readonly CliSandbox _sandbox = new();
    private FixtureServer _fixture = null!;
    private HostServer? _server;
    private Task<HostOutcome>? _outcome;

    public async ValueTask InitializeAsync()
    {
        _fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        HostPaths paths = new(_sandbox.StateOf("lab"), "lab");
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        _sandbox.MakeStateDirectory("lab");
        SiteProfile profile = new()
        {
            Name = "lab",
            Channel = BundledBrowser.Channel,
            BaseUrl = _fixture.BaseAddress,
            LoginUrl = new Uri(_fixture.BaseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(_fixture.BaseAddress, "/__login/home"), Selector = "#signed-in" },
            Build = new SiteBuild
            {
                Page = "js:window.__BUILD__",
                Server = new Uri(_fixture.BaseAddress, "/__build"),
                ServerJson = "build",
                Bundle = "/static/app.*.js",
            },
        };
        Answer login = await SiteLogin.SignInAsync(
            profile, paths, TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.Equal("login saved: lab", login.Line);
        StartHost(paths, profile);
        await PingAsync(paths);
    }

    // The host of the site lab with the commands of the browser, as the host of the executable makes it.
    private void StartHost(HostPaths paths, SiteProfile profile)
    {
        HostOptions options = new()
        {
            Profile = profile,
            BrowserFactory = made => BrowserFactory.Create(made, Environment.GetEnvironmentVariables()),
        };
        HostServer server = new(paths, options, Environment.ProcessId);
        _server = server;
        _outcome = Task.Run(async () => await server.RunAsync(_cancel.Token), CancellationToken.None);
    }

    // The host answers before the first command: the client never starts a host of its own.
    private static async Task PingAsync(HostPaths paths)
    {
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await using NamedPipeClientStream pipe = new(".", paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, timeout.Token);
        HostReply? ping = await HostProtocol.SendAsync(pipe, "ping", [], "default", timeout.Token);
        Assert.Equal(0, ping?.Code);
    }

    public async ValueTask DisposeAsync()
    {
        await _cancel.CancelAsync();
        if (_outcome is not null)
        {
            _ = await _outcome.WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);
        }

        _server?.Dispose();
        _cancel.Dispose();
        await _fixture.DisposeAsync();
        _sandbox.Dispose();
    }

    // The measured case: a plan run that passed and ended, then cache as a single command. Its session never opened a
    // page: unknown, exit 0.
    [Fact]
    public void CacheAfterAPlanRun_SingleCommand_IsStaleUnknownExit0()
    {
        const string plan = Head + "\"id\":\"fresh\",\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"/\"},"
            + "{\"id\":\"s2\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}}]}";
        (int planCode, string[] planLines) = RunPlan(plan);
        Assert.Equal(0, planCode);
        Assert.Matches(SummaryOf("fresh", @"2/2 pass 0 fail 0 skip \d+\.\ds exit 0"), Assert.Single(planLines));

        (int code, string output, string error) = _sandbox.Run("--site", "lab", "cache");

        Assert.Equal((0, NoPageBuild + "\n", string.Empty), (code, output, error));
    }

    // A cache step of a plan on its blank page (no open before it): the verdict is unknown, so an expectation of stale
    // yes or of stale no fails on it with the line as its got.
    [Theory]
    [InlineData("yes")]
    [InlineData("no")]
    public void PlanCacheStepOnABlankPage_ExpectingAVerdict_Fails(string stale)
    {
        string plan = Head + "\"id\":\"blank\",\"steps\":[{\"id\":\"s1\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"" + stale + "\"}}]}";

        (int code, string[] lines) = RunPlan(plan);

        Assert.Equal(1, code);
        Assert.Equal(2, lines.Length);
        Assert.Matches(SummaryOf("blank", @"0/1 pass 1 fail \(s1 stale\) 0 skip \d+\.\ds exit 1"), lines[0]);
        Assert.Equal("s1 cache fail stale: want \"stale=" + stale + "\" got " + NoPageBuild, TimeTail.Replace(lines[1], string.Empty));
    }

    [GeneratedRegex(@" \d+\.\ds$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex TimeTail { get; }

    private static string SummaryOf(string id, string middle) => "^plan " + id + ": " + middle + CliSandbox.ResultTailPattern("lab", id);

    // One plan run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) RunPlan(string plan)
    {
        string file = Path.Combine(_sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, plan);
        (int code, string output, string error) = _sandbox.Run(["plan", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
