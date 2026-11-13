using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Uicheck.Acuui;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Browser.Tests;

// The fixture site, a state directory, a running host in this process and a pipe client.
internal sealed class LabHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private IHostBrowser? _browser;
    private HostServer? _server;
    private Task<HostOutcome>? _outcome;

    public FixtureServer Fixture { get; private set; } = null!;

    public HostPaths Paths { get; private set; } = null!;

    public string StatePath => Paths.StateDirectory;

    // The browser of the host with its count of contexts (made and still open).
    public CountingBrowser? Counting { get; private set; }

    public static async Task<LabHost> StartAsync(bool login, bool withBuild = true, bool acuui = false, TimeSpan? busyWait = null)
    {
        LabHost lab = new();
        await lab.InitAsync(login, withBuild, acuui, busyWait);
        return lab;
    }

    // Asks the host to stop and waits until it has left.
    public async Task StopAsync()
    {
        HostReply reply = await AskAsync("default", "stop");
        Assert.Equal(0, reply.Code);
        _ = await (_outcome ?? throw new InvalidOperationException("no host"))
            .WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);
    }

    // Asks the host one command in a session.
    public async Task<HostReply> AskAsync(string session, params string[] command)
    {
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        await using NamedPipeClientStream pipe = new(".", Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, timeout.Token);
        HostReply? reply = await HostProtocol.SendAsync(pipe, command[0], command[1..], session, timeout.Token);
        return reply ?? throw new InvalidOperationException("the host did not answer");
    }

    // The browser of the host goes away and comes back (a new generation): the pages of
    // the sessions are closed, the way a crash leaves them.
    public async Task<bool> CrashBrowserAsync()
    {
        IHostBrowser browser = _browser ?? throw new InvalidOperationException("no browser yet");
        return await browser.RestartAsync(TestContext.Current.CancellationToken);
    }

    // The site goes away (its address refuses connections) ...
    public async Task SiteDownAsync() => await Fixture.DisposeAsync();

    // ... and comes back on the same address with its login sessions.
    public async Task SiteBackAsync() =>
        Fixture = await FixtureServer.RestartAsync(Fixture, TestContext.Current.CancellationToken);

    public Uri Url(string path) => new(Fixture.BaseAddress, path);

    public async ValueTask DisposeAsync()
    {
        await _cancel.CancelAsync();
        if (_outcome is not null)
        {
            _ = await _outcome.WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);
        }

        _server?.Dispose();
        _cancel.Dispose();
        await Fixture.DisposeAsync();
        if (Directory.Exists(Paths.StateDirectory))
        {
            Directory.Delete(Paths.StateDirectory, recursive: true);
        }
    }

    // A short state directory (a Unix socket path is limited to 107 bytes), owner-only.
    private static string MakeStateDirectory()
    {
        string name = "uct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        return OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), name)).FullName
            : MakeOwnerOnly(Path.Combine("/tmp", name));
    }

    [UnsupportedOSPlatform("windows")]
    private static string MakeOwnerOnly(string dir)
    {
        _ = Directory.CreateDirectory(
            dir,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return dir;
    }

    private async Task InitAsync(bool login, bool withBuild, bool acuui, TimeSpan? busyWait)
    {
        Fixture = await FixtureServer.StartAsync(TestContext.Current.CancellationToken);
        Paths = new HostPaths(MakeStateDirectory(), "lab");
        SiteProfile profile = LabProfile.Make(Fixture.BaseAddress, withBuild, acuui ? "acuui" : null);

        if (login)
        {
            Answer answer = await SiteLogin.SignInAsync(
                profile,
                Paths,
                TimeSpan.FromSeconds(30),
                headless: true,
                TestContext.Current.CancellationToken);
            Assert.Equal("login saved: lab", answer.Line);
        }

        HostOptions options = new()
        {
            Profile = profile,
            SiteLayer = acuui ? new AcuuiLayer() : null,
            BrowserFactory = made =>
            {
                // The same pair as BrowserFactory.Create gives, with the count of the contexts in between.
                CountingBrowser counting = new(new HostBrowser(made));
                Counting = counting;
                _browser = counting;
                return (counting, BrowserRegistration.Commands(counting));
            },
        };
        if (busyWait is { } wait)
        {
            options = new HostOptions
            {
                Profile = options.Profile,
                SiteLayer = options.SiteLayer,
                BrowserFactory = options.BrowserFactory,
                BusyWait = wait,
            };
        }

        _server = new HostServer(Paths, options, Environment.ProcessId);
        _outcome = Task.Run(async () => await _server.RunAsync(_cancel.Token), CancellationToken.None);

        // The client waits for the host to come up.
        HostReply ping = await AskAsync("default", "ping");
        Assert.Equal(0, ping.Code);
    }
}
