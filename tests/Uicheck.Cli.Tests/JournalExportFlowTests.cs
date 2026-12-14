using System.IO.Pipes;
using System.Text.Json;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck journal export` end to end: a real fixture session driven through the host (open, get, set, act, two shots and a
// command that ends exit 4), exported to a record and a plan, then the plan run against the same fixture. The entry point
// in this process against a real host of the site lab (the real pipe, the real commands, a headless Chromium).
[Collection("console")]
public sealed class JournalExportFlowTests : IAsyncLifetime
{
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
        };
        Answer login = await SiteLogin.SignInAsync(
            profile, paths, TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.Equal("login saved: lab", login.Line);
        HostOptions options = new()
        {
            Profile = profile,
            BrowserFactory = made => BrowserFactory.Create(made, Environment.GetEnvironmentVariables()),
        };
        HostServer server = new(paths, options, Environment.ProcessId);
        _server = server;
        _outcome = Task.Run(async () => await server.RunAsync(_cancel.Token), CancellationToken.None);
        await PingAsync(paths);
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

    private (int Code, string Output) Run(string session, params string[] arguments)
    {
        (int code, string output, string error) = _sandbox.Run(["--site", "lab", "--session", session, .. arguments]);
        Assert.Equal(string.Empty, error);
        return (code, output);
    }

    // A session of the fixture: a mark, a page, a read, a write, a click, two pictures, then a click the page cannot answer in
    // time (exit 4). The words of the lines are those of the commands.
    private void DriveSession(string session)
    {
        Assert.Equal(0, Run(session, "mark").Code);
        Assert.Equal(0, Run(session, "open", "/").Code);
        Assert.Equal(0, Run(session, "get", "css:#f1").Code);
        Assert.Equal(0, Run(session, "set", "css:#desc", "exported text").Code);
        Assert.Equal(0, Run(session, "act", "css:#btn-refresh").Code);
        Assert.Equal(0, Run(session, "shot", "css:#hdr").Code);
        Assert.Equal(0, Run(session, "shot", "css:#btn-save").Code);
        Assert.Equal(0, Run(session, "open", FixtureServer.ReadsPath).Code);
        Assert.Equal(4, Run(session, "act", "css:#slow").Code);
    }

    [Fact]
    public void Export_OfARealSession_IsTheRecordWithItsShotsAndThePlanWithoutTheEnvLine()
    {
        DriveSession("repro");
        string md = Path.Combine(_sandbox.Root, "out", "repro.md");
        string plan = Path.Combine(_sandbox.Root, "out", "repro.plan.json");

        (int code, string output) = Run("repro", "journal", "export", "--from-mark", "1", "--to-mark", "1", "--md", md, "--plan", plan);

        Assert.Equal(0, code);
        Assert.Equal("exported " + md + " steps=9 shots=2 dropped=1 plan=" + plan + "\n", output);
        string text = File.ReadAllText(md);
        string[] lines = text.Split('\n');
        Assert.Equal(
            ["1. mark", "2. open /", "3. get css:#f1", "4. set css:#desc exported text", "5. act css:#btn-refresh", "6. shot css:#hdr", "7. shot css:#btn-save", "8. open /__reads", "9. act css:#slow"],
            lines.Where(line => line.Length > 2 && char.IsAsciiDigit(line[0]) && line[1] is '.'),
            StringComparer.Ordinal);
        string[] pictures = [.. lines.Where(line => line.StartsWith("   Picture: [shots/", StringComparison.Ordinal))];
        Assert.Equal(2, pictures.Length);
        Assert.All(pictures, line => Assert.Matches(@"^   Picture: \[shots/(\d{4}-shot\.png)\]\(shots/\1\)$", line));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_sandbox.Root, "out", "shots"), "*-shot.png").Length);
        Assert.Contains("   Answer: timeout: act (the click may have been delivered: check before repeating)", lines, StringComparer.Ordinal);
        Assert.Contains("dropped 1 env line", lines, StringComparer.Ordinal);
        Assert.Contains("The plan holds 2 steps that write (set, act, press, a new or closed tab): running the plan changes the stand.", lines, StringComparer.Ordinal);

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(plan));
        JsonElement[] steps = [.. document.RootElement.GetProperty("steps").EnumerateArray()];
        Assert.Equal(8, steps.Length);
        Assert.All(steps, step => Assert.Matches(@"^journal repro:\d+$", step.GetProperty("src").GetString()));
        Assert.DoesNotContain(steps, step => step.TryGetProperty("addr", out JsonElement addr) && addr.ValueKind is JsonValueKind.String && addr.GetString() is "css:#slow");
    }

    // The exported plan runs: the same fixture answers the steps with the codes the session saw (the env line is not in it).
    [Fact]
    public void Export_ThePlanOfARealSession_RunsAgainstTheFixtureWithTheSameCodes()
    {
        DriveSession("replay");
        string md = Path.Combine(_sandbox.Root, "out", "replay.md");
        string plan = Path.Combine(_sandbox.Root, "out", "replay.plan.json");
        (int exported, string line) = Run("replay", "journal", "export", "--from-mark", "1", "--to-mark", "1", "--md", md, "--plan", plan);
        Assert.True(exported is 0, line);

        (int code, string output, string error) = _sandbox.Run("--site", "lab", "plan", "run", plan);

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Matches(@"^plan journal-replay: 8/8 pass 0 fail 0 skip \d+\.\ds exit 0" + CliSandbox.ResultTailPattern("lab", "journal-replay").TrimEnd('$') + @"\n$", output);
    }

    // The export asks the host one word: a session busy with a command answers its busy line, exit 4, and no file is written.
    [Fact]
    public async Task Export_OfASessionTheHostIsBusyIn_AnswersTheBusyLineExitFourAsync()
    {
        Assert.Equal(0, Run("busy", "open", FixtureServer.ReadsPath).Code);
        string md = Path.Combine(_sandbox.Root, "busy.md");
        Task<(int Code, string Output)> slow = Task.Run(() => Run("busy", "act", "css:#slow"), TestContext.Current.CancellationToken);

        (int Code, string Output) answer = (-1, string.Empty);
        for (int attempt = 0; attempt < 60 && answer.Code is not 4; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
            answer = Run("busy", "journal", "export", "--from-mark", "1", "--md", md);
        }

        Assert.Equal(4, answer.Code);
        Assert.False(File.Exists(md));
        Assert.Equal(4, (await slow).Code);
    }
}
