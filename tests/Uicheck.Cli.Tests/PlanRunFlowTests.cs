using System.IO.Pipes;
using System.Text.Json;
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

// `uicheck plan run` end to end: the entry point in this process against a real host of the site lab with the acuui
// layer (the real pipe, the real commands, a headless Chromium) on the SO301000 page of the fixture, signed in: a field
// check, a save check, a failing plan with its exact non-pass lines, a resume with --from and a CTRF report.
[Collection("console")]
public sealed partial class PlanRunFlowTests : IAsyncLifetime
{
    private const string Head = "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],";

    private const string Save =
        Head + "\"id\":\"so-save\",\"data\":{\"desc\":\"lab {nonce}\"},"
        + "\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"},"
        + "{\"id\":\"s2\",\"cmd\":\"set\",\"addr\":\"Order.Description\",\"value\":\"{desc}\"},"
        + "{\"id\":\"s3\",\"cmd\":\"mark\"},"
        + "{\"id\":\"s4\",\"cmd\":\"act\",\"addr\":\"save\"},"
        + "{\"id\":\"s5\",\"cmd\":\"net\",\"glob\":\"*SO301000/save*\",\"path\":\"status\",\"expect\":{\"status\":200,\"value\":\"Saved\",\"within_s\":5}},"
        + "{\"id\":\"s6\",\"cmd\":\"get\",\"addr\":\"Order.Description\",\"expect\":{\"value\":\"{desc}\"}},"
        + "{\"id\":\"s7\",\"cmd\":\"errors\",\"expect\":{}}],"
        + "\"evidence\":[{\"id\":\"e1\",\"cmd\":\"shot\",\"addr\":\"Order.Description\"}]}";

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
            Layer = "acuui",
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

    // The host of the site lab with the commands of the browser and a layer acuui of its own (the layer keeps the state of
    // its host).
    private void StartHost(HostPaths paths, SiteProfile profile)
    {
        HostOptions options = new()
        {
            Profile = profile,
            SiteLayer = new AcuuiLayer(),
            BrowserFactory = made => BrowserFactory.Create(made, Environment.GetEnvironmentVariables()),
        };
        HostServer server = new(paths, options, Environment.ProcessId);
        _server = server;
        _outcome = Task.Run(async () => await server.RunAsync(_cancel.Token), CancellationToken.None);
    }

    // The host answers before the first command: the client never starts a host of its own.
    private static async Task PingAsync(HostPaths paths)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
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
    public async Task PlanRun_FieldCheck_PassesWithOneLineAsync()
    {
        const string plan = Head + "\"id\":\"so-field\",\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"src\":\"fixture truth\"},"
            + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.OrderTotal\",\"expect\":{\"num\":12480,\"tol\":0},\"keep\":true},"
            + "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"Details\",\"expect\":{\"rows\":25}}]}";

        (int code, string[] lines) = Run(plan);

        Assert.Equal(0, code);
        Assert.Matches(SummaryOf("so-field", @"4/4 pass 0 fail 0 skip \d+\.\ds exit 0"), Assert.Single(lines));
        using JsonDocument result = await ResultAsync(lines[0]);
        Assert.Equal(0, result.RootElement.GetProperty("exit").GetInt32());
        Assert.Matches("^p\"[0-9a-f]{8}\"$", result.RootElement.GetProperty("build").GetString());
        JsonElement kept = result.RootElement.GetProperty("steps")[2];
        Assert.Equal(("s3", "pass"), (kept.GetProperty("id").GetString(), kept.GetProperty("status").GetString()));
        Assert.StartsWith("p\"", kept.GetProperty("answer").GetString(), StringComparison.Ordinal);
    }

    // A save check: the value reaches the server (net), reads back, no errors since the mark; the evidence is a shot.
    [Fact]
    public async Task PlanRun_SaveCheck_PassesAndKeepsTheShotAsEvidenceAsync()
    {
        (int code, string[] lines) = Run(Save);

        Assert.Equal(0, code);
        Assert.Matches(SummaryOf("so-save", @"7/7 pass 0 fail 0 skip \d+\.\ds exit 0"), Assert.Single(lines));
        using JsonDocument result = await ResultAsync(lines[0]);
        JsonElement evidence = result.RootElement.GetProperty("steps")[7];
        Assert.Equal(("e1", "evidence", "pass"), (evidence.GetProperty("id").GetString(), evidence.GetProperty("phase").GetString(), evidence.GetProperty("status").GetString()));
        string shot = evidence.GetProperty("shot").GetString()!;
        Assert.EndsWith(".png", shot, StringComparison.Ordinal);
        Assert.True(File.Exists(shot), shot);
    }

    // A failing plan under continue: the exact non-pass lines, in step order, times aside.
    [Fact]
    public async Task PlanRun_FailingPlan_PrintsTheExactNonPassLinesAsync()
    {
        const string plan = Head + "\"id\":\"so-fail\",\"limits\":{\"on_fail\":\"continue\"},"
            + "\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"On Hold\",\"within_s\":1},\"src\":\"seeded defect\"},"
            + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.NoSuchField\",\"expect\":{\"value\":\"x\"}},"
            + "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"Order.CustomerID\",\"expect\":{\"not\":\"C-00871\"}},"
            + "{\"id\":\"s5\",\"cmd\":\"get\",\"addr\":\"Order.CurrencyID\",\"expect\":{\"value\":\"USD\"}}]}";

        (int code, string[] lines) = Run(plan);

        Assert.Equal(1, code);
        Assert.Equal(4, lines.Length);
        Assert.Matches(SummaryOf("so-fail", @"2/5 pass 3 fail \(s2 value\) 0 skip \d+\.\ds exit 1"), lines[0]);
        Assert.Equal(
            [
                "s2 get Order.Status fail value: want \"On Hold\" got p\"Open\"",
                "s3 get Order.NoSuchField fail miss: want \"x\" got unknown field: Order.NoSuchField",
                "s4 get Order.CustomerID fail value: want \"not C-00871\" got p\"C-00871\"",
            ],
            lines[1..].Select(line => TimeTail.Replace(line, string.Empty)),
            StringComparer.Ordinal);
        Assert.All(lines[1..], line => Assert.Matches(TimeTail, line));
        using JsonDocument result = await ResultAsync(lines[0]);
        JsonElement s2 = result.RootElement.GetProperty("steps")[1];
        Assert.Equal(("value", "seeded defect"), (s2.GetProperty("why").GetString(), s2.GetProperty("src").GetString()));
        Assert.InRange(s2.GetProperty("ms").GetInt64(), 750, 5000);
    }

    // A resume after a run: --from s6 runs s6 and s7 alone on the live page, with the nonce of the run before.
    [Fact]
    public async Task PlanRun_FromAfterASave_ResumesOnTheLivePageWithTheSameNonceAsync()
    {
        (int first, string[] firstLines) = Run(Save);
        Assert.Equal(0, first);
        string nonce = Nonce.Match(firstLines[0]).Groups["nonce"].Value;

        (int code, string[] lines) = Run(Save, "--from", "s6");

        Assert.Equal(0, code);
        Assert.Matches(SummaryOf("so-save", @"2/2 pass 0 fail 0 skip \d+\.\ds exit 0 from s6"), Assert.Single(lines));
        Assert.EndsWith("-" + nonce + ".json", lines[0], StringComparison.Ordinal);
        using JsonDocument result = await ResultAsync(lines[0]);
        Assert.EndsWith("-" + nonce, result.RootElement.GetProperty("resumedFrom").GetString(), StringComparison.Ordinal);
        Assert.Equal(["s6", "s7", "e1"], result.RootElement.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("id").GetString()), StringComparer.Ordinal);
    }

    [Fact]
    public async Task PlanRun_Ctrf_WritesTheReportOfTheRunAsync()
    {
        string ctrf = Path.Combine(_sandbox.Root, "so-save.ctrf.json");

        (int code, string[] lines) = Run(Save, "--ctrf", ctrf);

        Assert.Equal(0, code);
        _ = Assert.Single(lines);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ctrf));
        }

        using JsonDocument report = JsonDocument.Parse(await File.ReadAllBytesAsync(ctrf, TestContext.Current.CancellationToken));
        JsonElement results = report.RootElement.GetProperty("results");
        Assert.Equal("0.2.0", report.RootElement.GetProperty("specVersion").GetString());
        Assert.Equal((7, 7), (results.GetProperty("summary").GetProperty("tests").GetInt32(), results.GetProperty("summary").GetProperty("passed").GetInt32()));
        Assert.Equal(
            ["s1 open", "s2 set", "s3 mark", "s4 act", "s5 net", "s6 get", "s7 errors"],
            results.GetProperty("tests").EnumerateArray().Select(test => test.GetProperty("name").GetString()),
            StringComparer.Ordinal);
        Assert.All(results.GetProperty("tests").EnumerateArray(), test => Assert.Equal("passed", test.GetProperty("status").GetString()));
    }

    [GeneratedRegex(@" \d+\.\ds$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex TimeTail { get; }

    [GeneratedRegex(@"-(?<nonce>[a-z0-9]{6})\.json$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Nonce { get; }

    private static string SummaryOf(string id, string middle) => "^plan " + id + ": " + middle + CliSandbox.ResultTailPattern("lab", id);

    private async Task<JsonDocument> ResultAsync(string summary)
    {
        string path = _sandbox.ResultPathOf("lab", summary);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // One plan run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) Run(string plan, params string[] more)
    {
        string file = Path.Combine(_sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, plan);
        (int code, string output, string error) = _sandbox.Run(["plan", "run", file, .. more]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
