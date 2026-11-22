using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Host.Tests;

// The end command of the host (docs/cases/0003-feedback-loop, section 2.3, objection 13, slice S3): it ends the session of
// its request alone; the host and its other sessions go on; the next request of the name gets a fresh session, also one
// that waited in the queue behind the end; the cap of the sessions counts the ended one as free. In process, no browser:
// the state of a session is its mark count, and a session's browser is a stand-in that notes its close.
[Collection("host")]
public sealed partial class HostEndTests
{
    [Fact]
    public async Task End_EndsOnlyTheSessionOfTheRequest_TheHostAndTheOthersGoOnAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        _ = await AskAsync(host, "a", "mark");
        Assert.Equal("mark 2", (await AskAsync(host, "a", "mark")).Line);
        Assert.Equal("mark 1", (await AskAsync(host, "b", "mark")).Line);
        int before = await SessionsAsync(host);

        HostReply ended = await AskAsync(host, "a", "end");

        Assert.Equal(("ended a", 0), (ended.Line, ended.Code));
        Assert.Equal(before - 1, await SessionsAsync(host));
        Assert.Equal("mark 2", (await AskAsync(host, "b", "mark")).Line);
        Assert.False(host.Outcome.IsCompleted);
    }

    // The state of the ended session is gone: the next request of its name gets a session of its own.
    [Fact]
    public async Task End_ALaterRequestOfTheSameName_GetsAFreshSessionAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        _ = await AskAsync(host, "a", "mark");
        _ = await AskAsync(host, "a", "mark");
        string first = (await AskAsync(host, "a", "who")).Line;
        int before = await SessionsAsync(host);

        _ = await AskAsync(host, "a", "end");
        HostReply mark = await AskAsync(host, "a", "mark");
        string second = (await AskAsync(host, "a", "who")).Line;

        Assert.Equal(("mark 1", 0), (mark.Line, mark.Code));
        Assert.NotEqual(first, second, StringComparer.Ordinal);
        Assert.Equal(before, await SessionsAsync(host));
    }

    // The browser of the ended session closes; the browser of another session does not.
    [Fact]
    public async Task End_ClosesTheBrowserOfItsSessionAloneAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        Assert.Equal("attached 1", (await AskAsync(host, "a", "attach")).Line);
        Assert.Equal("attached 2", (await AskAsync(host, "b", "attach")).Line);

        HostReply ended = await AskAsync(host, "a", "end");

        Assert.Equal(("ended a", 0), (ended.Line, ended.Code));
        Assert.Equal((1, 0), (commands.Browsers[0].Closes, commands.Browsers[1].Closes));
        Assert.Equal("browser=yes", (await AskAsync(host, "b", "has")).Line);
        Assert.Equal("browser=no", (await AskAsync(host, "a", "has")).Line);
    }

    [Fact]
    public async Task End_ASessionWithNoBrowser_AnswersOkAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        _ = await AskAsync(host, "c", "mark");

        HostReply ended = await AskAsync(host, "c", "end");

        Assert.Equal(("ended c", 0), (ended.Line, ended.Code));
        Assert.Equal(0, (await AskAsync(host, "default", "ping")).Code);
    }

    // The cap of 32 sessions: full, a new name is refused; after an end, the ended session's place is free.
    [Fact]
    public async Task End_TheCapCountsTheEndedSessionAsFreeAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        for (int index = await SessionsAsync(host); index < HostContext.MaxSessions; index++)
        {
            HostReply made = await AskAsync(host, "s" + index.ToString(CultureInfo.InvariantCulture), "mark");
            Assert.Equal(0, made.Code);
        }

        Assert.Equal(HostContext.MaxSessions, await SessionsAsync(host));
        HostReply refused = await AskAsync(host, "extra", "mark");
        Assert.NotEqual(0, refused.Code);
        Assert.Contains("too many sessions", refused.Line, StringComparison.Ordinal);

        HostReply ended = await AskAsync(host, "s5", "end");
        HostReply taken = await AskAsync(host, "extra", "mark");

        Assert.Equal(0, ended.Code);
        Assert.Equal(("mark 1", 0), (taken.Line, taken.Code));
        Assert.Equal(HostContext.MaxSessions, await SessionsAsync(host));
    }

    // A request that took the session before the end and waited in the queue behind it runs on a fresh session, never
    // on the ended one. The queue is held by a gate on another session while the end and then the probe are sent; the
    // probe answers which session it ran on and whether that session still has the browser the test attached. A round
    // whose probe overtook the end (it ran on the old session, its browser still there) proves nothing and is run again;
    // a probe on the old session after its browser closed is the failure.
    [Fact]
    public async Task End_ARequestQueuedBehindTheEnd_RunsOnAFreshSessionAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands, TimeSpan.FromMinutes(2));
        string? outcome = null;
        for (int round = 0; round < 5 && outcome is null; round++)
        {
            string name = "q" + round.ToString(CultureInfo.InvariantCulture);
            _ = await AskAsync(host, name, "attach");
            string old = (await AskAsync(host, name, "who")).Line;
            commands.Gate.Arm();
            Task<HostReply> gate = AskAsync(host, "gate", "wait");
            await commands.Gate.Started.WaitAsync(TimeSpan.FromSeconds(60), TimeProvider.System, TestContext.Current.CancellationToken);
            Task<HostReply> end = AskAsync(host, name, "end");
            await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
            Task<HostReply> probe = AskAsync(host, name, "probe");
            await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
            commands.Gate.Release();

            HostReply held = await gate;
            HostReply ended = await end;
            HostReply answer = await probe;
            Assert.Equal(("waited", 0), (held.Line, held.Code));
            Assert.Equal(("ended " + name, 0), (ended.Line, ended.Code));
            Assert.Equal(0, answer.Code);
            Match match = Probe.Match(answer.Line);
            Assert.True(match.Success, answer.Line);
            bool sameSession = string.Equals(match.Groups["who"].Value, old, StringComparison.Ordinal);
            bool browser = match.Groups["browser"].Value is "yes";
            Assert.False(sameSession && !browser, "the probe ran on the ended session: " + answer.Line);
            if (!sameSession)
            {
                outcome = answer.Line;
            }
        }

        Assert.NotNull(outcome);
    }

    // The end of a session the host does not know: "ended <name>", exit 0, and no session is made for it.
    [Fact]
    public async Task End_AnUnknownSession_AnswersEndedAndMakesNoneAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        int before = await SessionsAsync(host);

        HostReply ended = await AskAsync(host, "ghost", "end");

        Assert.Equal(("ended ghost", 0), (ended.Line, ended.Code));
        Assert.Equal(before, await SessionsAsync(host));
        Assert.False(host.Outcome.IsCompleted);
    }

    // The close of the browser throws: the session is still ended, out of the table, and the host goes on.
    [Fact]
    public async Task End_ABrowserWhoseCloseThrows_StillAnswersEndedAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands);
        Assert.Equal("attached bad", (await AskAsync(host, "a", "attach-bad")).Line);
        _ = await AskAsync(host, "a", "mark");
        int before = await SessionsAsync(host);

        HostReply ended = await AskAsync(host, "a", "end");

        Assert.Equal(("ended a", 0), (ended.Line, ended.Code));
        Assert.Equal(before - 1, await SessionsAsync(host));
        Assert.Equal("mark 1", (await AskAsync(host, "a", "mark")).Line);
        Assert.False(host.Outcome.IsCompleted);
    }

    // A stale end, one that took the session before an earlier end ended it and a newer session of the name was made,
    // never ends the newer one. The queue is held by a gate while the first end, a mark and the second end are sent in
    // that order: the first end ends the old session, the mark makes the newer one (mark 1), the second end is stale. A
    // round whose mark overtook the first end (it ran on the old session) proves nothing and is run again.
    [Fact]
    public async Task End_AStaleEnd_NeverEndsANewerSessionOfTheNameAsync()
    {
        using TempState state = new();
        Commands commands = new();
        await using RunningHost host = await StartAsync(state, commands, TimeSpan.FromMinutes(2));
        bool proven = false;
        for (int round = 0; round < 5 && !proven; round++)
        {
            string name = "r" + round.ToString(CultureInfo.InvariantCulture);
            _ = await AskAsync(host, name, "mark");
            _ = await AskAsync(host, name, "mark");
            commands.Gate.Arm();
            Task<HostReply> gate = AskAsync(host, "gate", "wait");
            await commands.Gate.Started.WaitAsync(TimeSpan.FromSeconds(60), TimeProvider.System, TestContext.Current.CancellationToken);
            Task<HostReply> firstEnd = AskAsync(host, name, "end");
            await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
            Task<HostReply> mark = AskAsync(host, name, "mark");
            await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
            Task<HostReply> staleEnd = AskAsync(host, name, "end");
            await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
            commands.Gate.Release();

            _ = await gate;
            HostReply first = await firstEnd;
            Assert.Equal(("ended " + name, 0), (first.Line, first.Code));
            HostReply marked = await mark;
            HostReply stale = await staleEnd;
            Assert.Equal(("ended " + name, 0), (stale.Line, stale.Code));
            if (marked.Line is not "mark 1")
            {
                // The mark ran on the old session before the first end: nothing to prove in this round.
                continue;
            }

            Assert.Equal("mark 2", (await AskAsync(host, name, "mark")).Line);
            proven = true;
        }

        Assert.True(proven, "no round kept the order end, mark, end");
    }

    [GeneratedRegex(@"^(?<who>who \d+) browser=(?<browser>yes|no)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Probe { get; }

    [GeneratedRegex(@"\bsessions=(?<count>\d+)\b", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SessionCount { get; }

    // Starts a host with the commands of the test; it is up.
    private static async Task<RunningHost> StartAsync(TempState state, Commands commands, TimeSpan? busyWait = null)
    {
        HostOptions options = new()
        {
            BusyWait = busyWait ?? TimeSpan.FromSeconds(30),
            Profile = new SiteProfile
            {
                Name = state.Paths.Site,
                BaseUrl = new Uri("http://127.0.0.1:5000/"),
                LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:5000/p"), Selector = "#x" },
            },
            BrowserFactory = _ => (new NoBrowser(), commands.All),
        };
        RunningHost host = await RunningHost.StartAsync(state, options);
        Assert.False(host.Outcome.IsCompleted);
        return host;
    }

    // One request in a session; the host answers it with a line.
    private static async Task<HostReply> AskAsync(RunningHost host, string session, string command)
    {
        HostReply reply = await Wire.AskAsync(host.Paths, session, 15_000, command);
        Assert.NotNull(reply.Line);
        return reply;
    }

    // The number of sessions the host knows, as its ping says (the session of the ping, default, among them).
    private static async Task<int> SessionsAsync(RunningHost host)
    {
        HostReply ping = await AskAsync(host, "default", "ping");
        Match match = SessionCount.Match(ping.Line);
        Assert.True(match.Success, ping.Line);
        return int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
    }

    // The commands of the test: who (a number per session object), attach (a stand-in browser on the session), has
    // (whether the session has a browser), probe (who and has at once) and wait (a gate that holds the queue).
    private sealed class Commands
    {
        private readonly ConditionalWeakTable<HostSession, string> _numbers = [];
        private readonly Lock _gate = new();
        private readonly List<NotedBrowser> _browsers = [];
        private int _next;

        public Commands()
        {
            All =
            [
                new Command("who", session => Who(session)),
                new Command("attach", session => Attach(session)),
                new Command("has", session => Has(session)),
                new Command("probe", session => Who(session) + " " + Has(session)),
                new Command("attach-bad", session => AttachBad(session)),
                Gate,
            ];
        }

        public IReadOnlyList<IHostCommand> All { get; }

        public GateCommand Gate { get; } = new();

        public IReadOnlyList<NotedBrowser> Browsers
        {
            get
            {
                lock (_gate)
                {
                    return [.. _browsers];
                }
            }
        }

        private static string Has(HostSession session) => session.Browser is null ? "browser=no" : "browser=yes";

        // A stand-in browser whose close throws.
        private static string AttachBad(HostSession session)
        {
            session.Browser = new ThrowingBrowser();
            return "attached bad";
        }

        private string Who(HostSession session) =>
            _numbers.GetValue(session, _ => "who " + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture));

        private string Attach(HostSession session)
        {
            NotedBrowser browser = new();
            session.Browser = browser;
            lock (_gate)
            {
                _browsers.Add(browser);
                return "attached " + _browsers.Count.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    // A command that answers a line made from its session.
    private sealed class Command(string name, Func<HostSession, string> answer) : IHostCommand
    {
        public string Name => name;

        public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken) =>
            Task.FromResult(new Answer(answer(session), ExitCode.Ok));
    }

    // A command named "wait" that holds the queue of the host until the test releases it, then answers "waited". Armed
    // anew for each use.
    private sealed class GateCommand : IHostCommand
    {
        private TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => "wait";

        public Task Started => Volatile.Read(ref _started).Task;

        public void Arm()
        {
            Volatile.Write(ref _started, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            Volatile.Write(ref _release, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }

        public void Release() => _ = Volatile.Read(ref _release).TrySetResult();

        public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
        {
            Task release = Volatile.Read(ref _release).Task;
            _ = Volatile.Read(ref _started).TrySetResult();
            await release.WaitAsync(cancellationToken);
            return new Answer("waited", ExitCode.Ok);
        }
    }

    // The browser of a session, a stand-in: no page, and it notes how often it was closed.
    private sealed class NotedBrowser : ISessionBrowser
    {
        private int _closes;

        public int Closes => Volatile.Read(ref _closes);

        public IBrowserContext? Context => null;

        public IPage? Page => null;

        public IReadOnlyList<NetEntry> Net => [];

        public IReadOnlyList<ErrorEntry> Errors => [];

        public bool IsDead => false;

        public int Generation => 0;

        public void MarkDead()
        {
        }

        public void Reset()
        {
        }

        public Task<Answer?> OpenAsync(SiteProfile profile, HostPaths paths, CancellationToken cancellationToken) =>
            Task.FromResult<Answer?>(null);

        public Task<bool> ReopenAsync(Uri url, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(false);

        public void Dispose() => _ = Interlocked.Increment(ref _closes);
    }

    // The browser of a session, a stand-in whose close (its dispose) throws.
    private sealed class ThrowingBrowser : ISessionBrowser
    {
        public IBrowserContext? Context => null;

        public IPage? Page => null;

        public IReadOnlyList<NetEntry> Net => [];

        public IReadOnlyList<ErrorEntry> Errors => [];

        public bool IsDead => false;

        public int Generation => 0;

        public void MarkDead()
        {
        }

        public void Reset()
        {
        }

        public Task<Answer?> OpenAsync(SiteProfile profile, HostPaths paths, CancellationToken cancellationToken) =>
            Task.FromResult<Answer?>(null);

        public Task<bool> ReopenAsync(Uri url, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(false);

        public void Dispose() => throw new InvalidOperationException("the close of this browser fails");
    }

    // A browser of the host that never launches: the host only needs it for the table of its commands.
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
}
