using System.Globalization;
using System.IO.Pipes;
using System.Text.RegularExpressions;
using Uicheck.Acuui;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Cli.Tests;

// The site lab of a sandbox, signed in, as the plan run flow tests set it up: the fixture, the login state of lab, and a
// real host of lab in this process with the acuui layer and a headless Chromium. The test talks to the host over its
// pipe, in any session, and reads its session count from its ping.
internal sealed partial class SignedInLab : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private HostServer? _server;
    private Task<HostOutcome>? _outcome;

    private SignedInLab(HostPaths paths) => Paths = paths;

    public HostPaths Paths { get; }

    // The number of requests the fixture answered so far.
    public int Requests => Fixture.RequestedPaths.Count;

    // The fixture of the lab: its fault switches and the paths it was asked for.
    public FixtureServer Fixture { get; private set; } = null!;

    // Tells whether the host still runs.
    public bool HostRuns => _outcome is { IsCompleted: false };

    // Starts the fixture, signs lab in and starts its host on the state directory of the sandbox; the host answers.
    public static async Task<SignedInLab> StartAsync(CliSandbox sandbox)
    {
        HostPaths paths = new(sandbox.StateOf("lab"), "lab");
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        SignedInLab lab = new(paths);
        try
        {
            await lab.RunAsync(sandbox);
            return lab;
        }
        catch
        {
            await lab.DisposeAsync();
            throw;
        }
    }

    // One request to the host over its pipe, in a session.
    public async Task<HostReply> AskAsync(string session, string command, params string[] args)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        await using NamedPipeClientStream pipe = new(".", Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, timeout.Token);
        HostReply? reply = await HostProtocol.SendAsync(pipe, command, args, session, timeout.Token);
        Assert.NotNull(reply);
        return reply;
    }

    // The number of sessions the host knows, as its ping says (the session of the ping, default, among them).
    public async Task<int> SessionsAsync()
    {
        HostReply ping = await AskAsync("default", "ping");
        Assert.Equal(0, ping.Code);
        Match match = SessionCount.Match(ping.Line);
        Assert.True(match.Success, ping.Line);
        return int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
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
        if (Fixture is not null)
        {
            await Fixture.DisposeAsync();
        }
    }

    // The fixture, the login and the host, in that order.
    private async Task RunAsync(CliSandbox sandbox)
    {
        Fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        sandbox.MakeStateDirectory("lab");
        SiteProfile profile = LabProfile(Fixture.BaseAddress);
        Answer login = await SiteLogin.SignInAsync(
            profile, Paths, TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.True(login.Line is "login saved: lab", Diagnostic(login));
        HostOptions options = new()
        {
            Profile = profile,
            SiteLayer = LabLayer(),
            BrowserFactory = made => BrowserFactory.Create(made, Environment.GetEnvironmentVariables()),
        };
        HostServer server = new(Paths, options, Environment.ProcessId);
        _server = server;
        _outcome = Task.Run(async () => await server.RunAsync(_cancel.Token), CancellationToken.None);
        HostReply ping = await AskAsync("default", "ping");
        Assert.Equal(0, ping.Code);
    }

    [GeneratedRegex(@"\bsessions=(?<count>\d+)\b", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex SessionCount { get; }

    // The profile of the lab: the layer, the login of the fixture, and the system Chrome where the bundled Chromium is
    // missing (BundledBrowser).
    private static SiteProfile LabProfile(Uri baseAddress)
    {
        return new SiteProfile
        {
            Name = "lab",
            Layer = "acuui",
            Channel = BundledBrowser.Channel,
            BaseUrl = baseAddress,
            LoginUrl = new Uri(baseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(baseAddress, "/__login/home"), Selector = "#signed-in" },
        };
    }

    // The message of a failed sign-in: its answer and the browser it used (one line).
    private static string Diagnostic(Answer login) => "lab sign-in answered '" + login.Line + "' (" + BundledBrowser.Describe() + ")";

    // The layer of the lab, without the environment of a host: it reads the base table alone, no overlay of a site.
    // The factory keeps the clock of the layer out of the coupling of the lab.
    private static AcuuiLayer LabLayer() => new(new WithoutUser(), TimeProvider.System);

    // The environment of no user: no variable of the process and no directory of a user, so the layer of the lab reads
    // the base table of the markers alone, no overlay of a site.
    private sealed class WithoutUser : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) => null;
    }
}
