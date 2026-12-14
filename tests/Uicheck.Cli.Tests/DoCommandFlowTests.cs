using System.IO.Pipes;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck do` end to end: the entry point in this process against a real host of the site lab in this process (the
// real pipe, the real commands of the browser, a headless Chromium), on the lab page of the fixture, signed in. The
// answers of a do are compared with the answers of the same single commands in a session of their own.
[Collection("console")]
public sealed class DoCommandFlowTests : IAsyncLifetime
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

    [Fact]
    public void Do_FourSteps_PrintsTheAnswersOfTheSingleCommandsInOrder()
    {
        string[] steps = ["open /", "mark", "find 'Description'", "get \"Description\""];
        string[][] singles = [["open", "/"], ["mark"], ["find", "Description"], ["get", "Description"]];
        string expected = string.Empty;
        foreach (string[] single in singles)
        {
            (int singleCode, string singleOutput) = Run("single", single);
            Assert.Equal(0, singleCode);
            expected += singleOutput;
        }

        (int code, string output) = Run("flow", ["do", .. steps]);

        Assert.Equal(0, code);
        Assert.Equal(expected, output);
        string[] lines = Lines(output);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("opened ", lines[0], StringComparison.Ordinal);
        Assert.Equal("mark 1", lines[1]);
        Assert.Equal("1 match: textbox p\"Description\" e1", lines[2]);
    }

    // The second step finds no element: the first answer, the answer of the failure, the line of the stop, and the exit
    // of that step. The third step (a mark) did not run: the next mark of the session is its first.
    [Fact]
    public void Do_SecondStepFails_StopsThereWithItsExitAndRunsNoMore()
    {
        (int openCode, string open) = Run("single", "open", "/");
        (int actCode, string act) = Run("single", "act", "css:#no-such");
        Assert.Equal(0, openCode);
        Assert.NotEqual(0, actCode);

        (int code, string output) = Run("flow", "do", "open /", "act css:#no-such", "mark");
        (int markCode, string mark) = Run("flow", "mark");

        Assert.Equal(actCode, code);
        Assert.Equal(open + act + "stopped at step 2 of 3\n", output);
        Assert.Equal("not found: css:#no-such", Lines(output)[1]);
        Assert.Equal((0, "mark 1\n"), (markCode, mark));
    }

    // A --depth inside a step goes to the host as the single command forwards it.
    [Fact]
    public void Do_TreeWithDepth_ForwardsTheDepthLikeTheSingleCommand()
    {
        (int _, string open) = Run("single", "open", "/");
        (int fullCode, string full) = Run("single", "tree", "css:#hdr");
        (int oneCode, string one) = Run("single", "tree", "css:#hdr", "--depth", "1");
        (int twoCode, string two) = Run("single", "tree", "css:#hdr", "--depth", "2");
        Assert.Equal((0, 0, 0), (fullCode, oneCode, twoCode));
        Assert.True(one.Length < full.Length, one);

        (int code, string output) = Run(
            "flow", "do", "open /", "tree css:#hdr", "tree css:#hdr --depth 1", "tree 'css:#hdr' --depth 2");

        Assert.Equal(0, code);
        Assert.Equal(open + full + one + two, output);
    }

    // A step with --within reaches the host with the pair of words: the late element of the reads lab is read and the answer
    // carries the word of the wait.
    [Fact]
    public void Do_GetWithWithin_WaitsForTheLateElementAndSaysSo()
    {
        (int code, string output) = Run("flow", "do", "open " + FixtureServer.ReadsPath, "act css:#appear", "get Latecomer --within 2");

        Assert.Equal(0, code);
        string[] lines = Lines(output);
        Assert.Equal(3, lines.Length);
        Assert.Equal("clicked css:#appear", lines[1]);
        Assert.Matches(@"^p""Latecomer"" waited-\d+$", lines[2]);
    }

    // A step of an element command with a word too many is refused before the first step runs: nothing of the page changes.
    [Fact]
    public void Do_AStepWithAStrayWord_RunsNoStepAndNamesTheBadOne()
    {
        (int code, string output) = Run("flow", "do", "open " + FixtureServer.ReadsPath, "get css:#cell-inherit b");

        Assert.Equal((2, "bad step 2: get takes one argument\n"), (code, output));
    }

    // The options of the picture of the shot reach the host from the command line (the pad as invariant text, the mark
    // as its word) and from a step of a do (which forwards them as typed); the strict count does not count them.
    [Theory]
    [InlineData("--context", "css:#panel", "300x200 tokens=80 marked css:#inner")]
    [InlineData("--pad", "10", "100x50 tokens=7 marked css:#inner")]
    [InlineData("--mark", null, "160x110 tokens=24 marked css:#inner")]
    public void Shot_WithItsOptions_ForwardsThemToTheHostFromTheCommandLineAndFromAStep(string option, string? value, string tail)
    {
        string[] options = value is null ? [option] : [option, value];
        string[] flags = option is "--mark" ? options : [.. options, "--mark"];
        (int _, string _) = Run("shot-opts", "open", FixtureServer.ShotsPath);

        (int code, string single) = Run("shot-opts", ["shot", "css:#inner", .. flags]);
        (int stepCode, string step) = Run("shot-opts", "do", "shot css:#inner " + string.Join(' ', flags));

        Assert.Equal((0, 0), (code, stepCode));
        Assert.EndsWith(" " + tail + "\n", single, StringComparison.Ordinal);
        Assert.EndsWith(" " + tail + "\n", step, StringComparison.Ordinal);
    }

    // A pad the command line refuses never reaches the host.
    [Theory]
    [InlineData("501")]
    [InlineData("-1")]
    [InlineData("junk")]
    public void Shot_WithABadPad_IsAUsageErrorOfTheCommandLine(string pad)
    {
        (int code, string output, string error) = _sandbox.Run("--site", "lab", "--session", "shot-bad-pad", "shot", "css:#inner", "--pad", pad);

        Assert.Equal(2, code);
        Assert.Contains(ShotCommand.BadPad, output + error, StringComparison.Ordinal);
    }

    private static string[] Lines(string output) => output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    // One command line of the site lab in a session; nothing goes to stderr.
    private (int Code, string Output) Run(string session, params string[] arguments)
    {
        (int code, string output, string error) = _sandbox.Run(["--site", "lab", "--session", session, .. arguments]);
        Assert.Equal(string.Empty, error);
        return (code, output);
    }
}
