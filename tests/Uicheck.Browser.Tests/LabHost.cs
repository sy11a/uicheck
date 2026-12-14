using System.IO.Pipes;
using System.Runtime.Versioning;
using Uicheck.Acuui;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Browser.Tests;

// The fixture site, a state directory, a running host in this process and a pipe client.
internal sealed class LabHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private HostServer? _server;
    private Task<HostOutcome>? _outcome;

    public FixtureServer Fixture { get; private set; } = null!;

    public HostPaths Paths { get; private set; } = null!;

    // The state directory of the site lab: the directory "lab" below a root of its own, the layout of
    // UICHECK_STATE_DIR, so a child given StateRoot finds this directory again for the site lab.
    public string StatePath => Paths.StateDirectory;

    // The root of the state of the sites (what UICHECK_STATE_DIR names): the parent of StatePath.
    public string StateRoot => Path.GetDirectoryName(Paths.StateDirectory)!;

    // The browser of the host with its count of contexts (made and still open).
    public CountingBrowser? Counting { get; private set; }

    // The browser of the host. Its RestartAsync makes it go away and come back (a new generation): the pages of
    // the sessions are closed, the way a crash leaves them.
    public IHostBrowser Browser => Counting ?? throw new InvalidOperationException("no browser yet");

    // The work the command "__probe" runs on the queue of the host with the session it is asked in: a test reaches the
    // internal seams of the core with a live session this way (e.g. the clear of the cache with its deadline and step).
    public Func<HostSession, CancellationToken, Task<Answer>>? Probe { get; set; }

    // The host gets the profile of the fixture; shape changes it after the login (the login always signs in on the
    // fixture), e.g. to give the site another base URL. Its browser is launched as the host of the executable launches
    // it: with the environment of this process given, so without the variables of the desktop (BrowserDesktop). There
    // is no launch with the environment as it is any more: every HostBrowser is given the environment.
    public static async Task<LabHost> StartAsync(
        bool login,
        bool withBuild = true,
        bool acuui = false,
        TimeSpan? busyWait = null,
        Func<SiteProfile, SiteProfile>? shape = null)
    {
        LabHost lab = new();
        await lab.InitAsync(login, withBuild, acuui, busyWait, shape, new LabSite());
        return lab;
    }

    // A lab whose profile differs from the plain one: its base URL (another host name of the
    // loopback, another path) or the layer the host is given.
    public static async Task<LabHost> StartAsync(bool login, bool acuui, LabSite site)
    {
        LabHost lab = new();
        await lab.InitAsync(login, withBuild: false, acuui, busyWait: null, shape: null, site);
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

    // The site goes away (its address refuses connections) ...
    public async Task SiteDownAsync() => await Fixture.DisposeAsync();

    // ... and comes back on the same address with its login sessions.
    public async Task SiteBackAsync() =>
        Fixture = await FixtureServer.StartAsync(Fixture.BaseAddress.Port, Fixture.LoginSessions, TestContext.Current.CancellationToken);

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
        if (Paths is not null)
        {
            LabRoot.Release(Path.GetDirectoryName(StateRoot)!);
        }
    }

    // A short state directory (the socket of the host lies in it, see LabRoot), owner-only: the directory of the site
    // lab below a root of its own, in a folder of the short root claimed for this test process.
    private static string MakeStateDirectory()
    {
        string root = Path.Combine(LabRoot.Claim(), "s");
        return OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(Path.Combine(root, "lab")).FullName
            : MakeOwnerOnly(MakeOwnerOnly(root), "lab");
    }

    [UnsupportedOSPlatform("windows")]
    private static string MakeOwnerOnly(string parent, string name) => MakeOwnerOnly(Path.Combine(parent, name));

    [UnsupportedOSPlatform("windows")]
    private static string MakeOwnerOnly(string dir)
    {
        _ = Directory.CreateDirectory(
            dir,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return dir;
    }

    private async Task InitAsync(
        bool login,
        bool withBuild,
        bool acuui,
        TimeSpan? busyWait,
        Func<SiteProfile, SiteProfile>? shape,
        LabSite site)
    {
        Fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        Paths = new HostPaths(MakeStateDirectory(), site.Name);
        _ = LabRoot.Fitting(Paths.SocketPath);
        SiteProfile profile = LabProfile.Make(site.BaseAddress(Fixture.BaseAddress), withBuild, acuui ? "acuui" : null, site.Name);

        if (login)
        {
            Answer answer = await SiteLogin.SignInAsync(
                profile,
                Paths,
                TimeSpan.FromSeconds(30),
                headless: true,
                TestContext.Current.CancellationToken);
            Assert.True(
                answer.Line == "login saved: " + site.Name,
                "lab sign-in answered '" + answer.Line + "' (" + BundledBrowser.Describe() + ")");
        }

        if (shape is not null)
        {
            profile = shape(profile);
        }

        _server = new HostServer(Paths, MakeOptions(profile, acuui, busyWait, site), Environment.ProcessId);
        _outcome = Task.Run(async () => await _server.RunAsync(_cancel.Token), CancellationToken.None);

        // The client waits for the host to come up.
        HostReply ping = await AskAsync("default", "ping");
        Assert.Equal(0, ping.Code);
    }

    // The options of the host: the profile, the layer and a browser that counts its contexts.
    private HostOptions MakeOptions(SiteProfile profile, bool acuui, TimeSpan? busyWait, LabSite site)
    {
        HostOptions options = new()
        {
            Profile = profile,
            SiteLayer = site.Layer ?? (acuui ? new AcuuiLayer(new WithoutUser(), TimeProvider.System) : null),
            BrowserFactory = made =>
            {
                // The same pair as BrowserFactory.Create gives with the environment of the process (as the host of the
                // executable makes it), with the count of the contexts in between.
                HostBrowser browser = new(made, Environment.GetEnvironmentVariables());
                CountingBrowser counting = new(browser);
                Counting = counting;
                return (counting, [.. BrowserRegistration.Commands(counting), new PageGoneCommand(), new ThrowCommand(counting), new ProbeCommand(this)]);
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

        return options;
    }

    // A command of the tests only: the page of the session is gone, as the close or the crash of the page tells the
    // session (both end in MarkDead). The page itself cannot be closed from this tier: the members of Playwright are
    // banned here, and a script of the page may not close a window it did not open.
    private sealed class PageGoneCommand : IHostCommand
    {
        public string Name => "__page-gone";

        public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            if (session.Browser is not { } browser)
            {
                return Task.FromResult(new Answer("no page", ExitCode.Unavailable));
            }

            browser.MarkDead();
            return Task.FromResult(new Answer("page gone", ExitCode.Ok));
        }
    }

    // A command of the tests only: runs the probe the test set, in the session it is asked in, on the queue of the
    // host like any other command (a session that never opened a page has no browser yet).
    private sealed class ProbeCommand(LabHost lab) : IHostCommand
    {
        public string Name => "__probe";

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            Func<HostSession, CancellationToken, Task<Answer>> probe =
                lab.Probe ?? throw new InvalidOperationException("no probe set");
            return await probe(session, cancellationToken);
        }
    }

    // A command of the tests only: a command of the browser whose work in the page throws, so the failure goes through
    // the map of the failures every command of the browser has. "closed" and "net-error" throw a failure that is not
    // one of Playwright but whose text says closed or net::ERR_. (A failure of Playwright itself cannot be made here:
    // the members of Playwright are banned in this tier.)
    private sealed class ThrowCommand(IHostBrowser host) : BrowserCommand(host)
    {
        public override string Name => "__throw";

        protected override Task<Answer> RunInPageAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            string kind = args.Length > 0 ? args[0] : string.Empty;
            throw kind switch
            {
                "closed" => new InvalidOperationException("the page was closed under the command (Target closed, crashed)"),
                "net-error" => new InvalidOperationException("net::ERR_CONNECTION_REFUSED NS_ERROR_CONNECTION_REFUSED at the page"),
                _ => new InvalidOperationException("no such kind"),
            };
        }
    }

    // The environment of no user: no variable of the process and no directory of a user, so the layer the host of the
    // lab is given reads the base table of the markers alone, no overlay of a site.
    private sealed class WithoutUser : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) => null;
    }
}
