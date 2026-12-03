using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck plan run` end to end on the frames lab of the site lab, signed in, as PlanRunFlowTests: a run from its first
// step starts at the top of the current tab of its session, though an earlier command left the session in a frame, and
// a resumed run (--from) goes on in the frame the session is in. The top is no step: no record of the result file and no
// entry of the journal.
[Collection("console")]
public sealed class PlanTopFlowTests : IAsyncLifetime
{
    private const string Id = "frames-top";

    private const string Session = "plan-" + Id;

    // s1 reads the top page, s2 goes into iframe#x, s3 reads it.
    private const string Plan =
        "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"id\":\"" + Id + "\",\"steps\":["
        + "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"top\"}},"
        + "{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"},"
        + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"doc x\"}}]}";

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    private SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    [Fact]
    public async Task PlanRun_InASessionLeftInAFrame_StartsAtTheTop_AndFromKeepsTheFrameAsync()
    {
        Assert.Equal(0, (await Lab.AskAsync(Session, "open", FixtureServer.FramesPath)).Code);
        HostReply frame = await Lab.AskAsync(Session, "frame", "#x");
        Assert.Equal(0, frame.Code);
        Assert.Equal(("p\"doc x\"", 0), Reply(await Lab.AskAsync(Session, "get", "css:#who")));

        (int code, string[] lines) = Run(Plan);
        (int fromCode, string[] fromLines) = Run(Plan, "--from", "s3");

        Assert.Equal(0, code);
        Assert.Matches(SummaryOf(@"3/3 pass 0 fail 0 skip \d+\.\ds exit 0"), Assert.Single(lines));
        using JsonDocument result = await ResultAsync(lines[0]);
        Assert.Equal(["s1", "s2", "s3"], result.RootElement.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("id").GetString()), StringComparer.Ordinal);
        Assert.DoesNotContain("\"top\"", await File.ReadAllTextAsync(_sandbox.ResultPathOf("lab", lines[0]), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, fromCode);
        Assert.Matches(SummaryOf(@"1/1 pass 0 fail 0 skip \d+\.\ds exit 0 from s3"), Assert.Single(fromLines));
        List<string> commands = await JournalCommandsAsync();
        Assert.DoesNotContain("top", commands, StringComparer.Ordinal);
        Assert.Equal(2, commands.Count(command => command is "frame"));
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    private static string SummaryOf(string middle) => "^plan " + Id + ": " + middle + CliSandbox.ResultTailPattern("lab", Id);

    private async Task<JsonDocument> ResultAsync(string summary)
    {
        string path = _sandbox.ResultPathOf("lab", summary);
        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // The command of every entry of the journal of the session of the plan, in order.
    private async Task<List<string>> JournalCommandsAsync()
    {
        string path = Path.Combine(_sandbox.StateOf("lab"), "journal", Session + ".jsonl");
        List<string> commands = [];
        foreach (string line in await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken))
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            commands.Add(entry.RootElement.GetProperty("cmd").GetString()!);
        }

        return commands;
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
