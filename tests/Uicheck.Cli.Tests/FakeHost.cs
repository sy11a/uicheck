using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Cli.Tests;

// A host of the site in this process, on the state directory of a sandbox: the real server and pipe, but its "open" and
// "cache" are scripted (no browser), and its "shot" is the real command, which refuses its words before any browser. The stale check of `uicheck run` talks to it exactly as to a warm host. Every
// request is recorded as "<session> <command> <args...>". "cache clear [blank]" answers Clear; "cache expect <target>" answers
// the line scripted for that target ("page left the target" for a target in Left); an "open" answers
// "<target> loaded" unless its target has a scripted answer. The top a plan run sends before a phase answers "top", exit 0;
// it is no request of the list, and is counted apart.
internal sealed class FakeHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly HostServer _server;
    private readonly Task<HostOutcome> _outcome;
    private readonly Lock _gate = new();
    private readonly List<string> _requests = [];
    private string? _opened;

    private FakeHost(HostPaths paths)
    {
        HostOptions options = new()
        {
            Profile = new SiteProfile
            {
                Name = paths.Site,
                BaseUrl = new Uri("http://127.0.0.1:5000/"),
                LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:5000/p"), Selector = "#x" },
            },
            BrowserFactory = _ => (new NoBrowser(), [new Scripted("open", this), new Scripted("cache", this), new Top(this), new RecordedShot(this)]),
        };
        _server = new HostServer(paths, options, Environment.ProcessId);
        _outcome = Task.Run(async () => await _server.RunAsync(_cancel.Token), CancellationToken.None);
    }

    // The answer of "open" per target; a target missing here loads.
    public Dictionary<string, Answer> Opens { get; } = [with(StringComparer.Ordinal)];

    // The answer of "cache" per target of the last open; a target missing here is fresh.
    public Dictionary<string, Answer> Caches { get; } = [with(StringComparer.Ordinal)];

    // The requests so far, in order (the ping of the start is not among them).
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    // The number of top requests so far.
    public int Tops
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }

        private set;
    }

    private void CountTop()
    {
        lock (_gate)
        {
            Tops++;
        }
    }

    // A fresh answer of the cache command.
    public static Answer Fresh => new("build=p\"7\" page=p\"7\" stale=no from_cache=no transfer=10 delivery=network", ExitCode.Ok);

    // Starts the host on the state directory of the sandbox and waits until it answers.
    public static async Task<FakeHost> StartAsync(string stateDirectory, string site)
    {
        HostPaths paths = new(stateDirectory, site);
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        FakeHost host = new(paths);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await using System.IO.Pipes.NamedPipeClientStream pipe = new(".", paths.PipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, timeout.Token);
        HostReply? ping = await HostProtocol.SendAsync(pipe, "ping", [], "default", timeout.Token);
        Assert.Equal(0, ping?.Code);
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        await _cancel.CancelAsync();
        _ = await _outcome.WaitAsync(TimeSpan.FromSeconds(15), TimeProvider.System, CancellationToken.None);
        _server.Dispose();
        _cancel.Dispose();
    }

    // The answer of "cache clear": a fresh context, the target of the last open forgotten.
    public Answer Clear { get; set; } = new("cache cleared origin=http://127.0.0.1:5000 context=new", ExitCode.Ok);

    // The targets whose page left by the time "cache expect <target>" judges it: that answer is "page left the target".
    public HashSet<string> Left { get; } = [with(StringComparer.Ordinal)];

    // How long every request waits before it answers (the wait ends with the host).
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    // Runs inside every "open", before it answers: the run that asked waits meanwhile.
    public Action<string>? DuringOpen { get; set; }

    private async Task<Answer> AnswerAsync(HostSession session, string command, string[] args, CancellationToken cancellationToken)
    {
        Record(session, command, args);

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, TimeProvider.System, cancellationToken);
        }

        if (command is "open")
        {
            DuringOpen?.Invoke(args.Length > 0 ? args[0] : string.Empty);
        }

        return Answer(command, args);
    }

    private void Record(HostSession session, string command, string[] args)
    {
        lock (_gate)
        {
            _requests.Add(string.Join(' ', [session.Name, command, .. args]));
        }
    }

    private Answer Answer(string command, string[] args)
    {
        lock (_gate)
        {
            if (command is "open")
            {
                string target = args.Length > 0 ? args[0] : string.Empty;
                _opened = target;
                return Opens.TryGetValue(target, out Answer? opened) ? opened : new Answer(target + " loaded", ExitCode.Ok);
            }

            // "cache clear blank" (what the stale check sends) and "cache clear" both forget the last open.
            if (args is ["clear"] or ["clear", "blank"])
            {
                _opened = null;
                return Clear;
            }

            // "cache expect <target>" judges the page of that target; a bare "cache" the page of the last open.
            string? judged = args is ["expect", string expected] ? expected : _opened;
            if (judged is not null && Left.Contains(judged))
            {
                return new Answer("page left the target", ExitCode.Unavailable);
            }

            return judged is not null && Caches.TryGetValue(judged, out Answer? cache) ? cache : Fresh;
        }
    }

    // A browser that never launches: the host only needs it for the table of its commands.
    private sealed class NoBrowser : IHostBrowser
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

    // The top command: the session is at its top; it answers top, exit 0, and is counted.
    private sealed class Top(FakeHost host) : IHostCommand
    {
        public string Name => "top";

        public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            host.CountTop();
            return Task.FromResult(new Answer("top", ExitCode.Ok));
        }
    }

    // The real shot command on a browser that never launches: the request is recorded, and the command itself refuses the
    // words it cannot take before it asks for the browser.
    private sealed class RecordedShot(FakeHost host) : IHostCommand
    {
        private readonly ShotCommand _shot = new(new NoBrowser());

        public string Name => _shot.Name;

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            host.Record(session, Name, args);
            return await _shot.RunAsync(session, args, cancellationToken);
        }
    }

    // A command whose answer the fake host gives.
    private sealed class Scripted(string name, FakeHost host) : IHostCommand
    {
        public string Name => name;

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken) =>
            await host.AnswerAsync(session, name, args, cancellationToken);
    }
}
