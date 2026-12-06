using System.Text.RegularExpressions;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck plan run` end to end on the frames lab of the site lab, signed in, as PlanTopFlowTests: a step that expects a
// value in a frame the page may not reach, or the miss of an element there, never passes. The switch into a sandboxed
// frame is refused as cross-origin, and a frame that turns sandboxed while it is current answers frame cross-origin to
// the step after it: both are errors of the site, exit 3.
[Collection("console")]
public sealed partial class PlanFrameReachFlowTests : IAsyncLifetime
{
    private const string ValueId = "frames-reach-value";

    private const string MissId = "frames-reach-miss";

    // s1 goes into the sandboxed iframe#sbsame, s2 reads its document.
    private const string ValuePlan =
        "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"id\":\"" + ValueId + "\",\"steps\":["
        + "{\"id\":\"s1\",\"cmd\":\"frame\",\"value\":\"#sbsame\"},"
        + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"doc sbsame\"}}]}";

    // s1 goes into iframe#t, s2 seals it, s3 wants an element the sealed document has not.
    private const string MissPlan =
        "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"id\":\"" + MissId + "\",\"steps\":["
        + "{\"id\":\"s1\",\"cmd\":\"frame\",\"value\":\"#t\"},"
        + "{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"css:#seal\"},"
        + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"css:#nothere\",\"expect\":{\"exit\":1}}]}";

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
    public async Task PlanRun_AValueInASandboxedFrame_DoesNotPassAsync()
    {
        Assert.Equal(0, (await Lab.AskAsync("plan-" + ValueId, "open", FixtureServer.FramesSandboxPath)).Code);

        (int code, string[] lines) = Run(ValuePlan);

        Assert.Equal(3, code);
        Assert.Equal(2, lines.Length);
        Assert.True(Regex.IsMatch(lines[0], SummaryOf(ValueId, @"0/2 pass 0 fail \(s1 site\) 1 error 1 skip \d+\.\ds exit 3"), RegexOptions.None, TimeSpan.FromSeconds(10)), lines[0]);
        Assert.Equal("s1 frame #sbsame error site: frame #sbsame cross-origin", TimeTail.Replace(lines[1], string.Empty));
    }

    [Fact]
    public async Task PlanRun_AMissInAFrameThatTurnedSandboxed_DoesNotPassAsync()
    {
        Assert.Equal(0, (await Lab.AskAsync("plan-" + MissId, "open", FixtureServer.FramesTurnPath)).Code);

        (int code, string[] lines) = Run(MissPlan);

        Assert.Equal(3, code);
        Assert.Equal(2, lines.Length);
        Assert.True(Regex.IsMatch(lines[0], SummaryOf(MissId, @"2/3 pass 0 fail \(s3 site\) 1 error 0 skip \d+\.\ds exit 3"), RegexOptions.None, TimeSpan.FromSeconds(10)), lines[0]);
        Assert.Equal("s3 get css:#nothere error site: frame cross-origin: css:#nothere", TimeTail.Replace(lines[1], string.Empty));
    }

    // The time a line of a step ends with.
    [GeneratedRegex(@" \d+\.\ds$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex TimeTail { get; }

    private static string SummaryOf(string id, string middle) => "^plan " + id + ": " + middle + CliSandbox.ResultTailPattern("lab", id);

    // One plan run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) Run(string plan)
    {
        string file = Path.Combine(_sandbox.Root, "plan-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, plan);
        (int code, string output, string error) = _sandbox.Run(["plan", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
