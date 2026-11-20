using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The stdout of a run (section 3): the summary line (at most 200 characters), one line per failed or errored step of pre
// and steps (at most 300 characters, at most 5), then "+N more: <path>"; the whole within limits.out_chars.
public sealed class PlanStdoutTests
{
    private const string Path = "/state/lab/plans/results/p1-20260101-120000000-abc123.json";

    [Fact]
    public async Task Lines_AFailAndASkip_AreTheSummaryAndOneNonPassLineAsync()
    {
        string json = Json(Step("s1", "open", ",\"addr\":\"SO301000\"") + "," + Get("s2") + "," + Step("s3", "mark"));
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"On Hold\"");

        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(
            [
                "plan p1: 1/3 pass 1 fail (s2 value) 1 skip 0.0s exit 1 result " + Path,
                "s2 get Order.Status fail value: want \"Open\" got p\"On Hold\" 0.0s",
            ],
            lines);
    }

    [Fact]
    public async Task Lines_AllPass_AreTheSummaryAloneAsync()
    {
        ScriptHost host = new();
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(["plan p1: 1/1 pass 0 fail 0 skip 0.0s exit 0 result " + Path], lines);
    }

    [Fact]
    public async Task Lines_ErrorWarningAndResume_AreCountedInTheSummaryAsync()
    {
        string json = Json(
            Step("s1", "mark") + "," + Step("s2", "act", ",\"addr\":\"Save\"") + "," + Step("s3", "mark"),
            ",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("act Save", "timeout after 10s", 4).On("act Cancel", "0 matches: \"Cancel\"", 1);
        host.Cost["act Save"] = TimeSpan.FromMilliseconds(10_040);

        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(json, from: "s2"), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(
            [
                "plan p1: 0/2 pass 0 fail (s2 timeout) 1 error 1 skip 10.0s exit 4 1 warn from s2 result " + Path,
                "s2 act Save error timeout: timeout after 10s 10.0s",
            ],
            lines);
    }

    // Evidence and cleanup never get a non-pass line; skipped steps neither.
    [Fact]
    public async Task Lines_EvidenceAndCleanupFailures_GetNoLineAsync()
    {
        string json = Json(
            Step("s1", "mark"),
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost().On("shot A", "not found: A", 1).On("act Cancel", "busy", 4);

        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(["plan p1: 1/1 pass 0 fail 0 skip 0.0s exit 0 2 warn result " + Path], lines);
    }

    [Fact]
    public async Task Lines_SevenFails_ShowFiveThenTheRestAsMoreAsync()
    {
        ScriptHost host = FailingHost(7);
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Fails(7, string.Empty)), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(7, lines.Count);
        Assert.StartsWith("plan p1: 0/7 pass 7 fail (s1 value) 0 skip ", lines[0], StringComparison.Ordinal);
        Assert.Equal(["s1", "s2", "s3", "s4", "s5"], lines.Skip(1).Take(5).Select(line => line.Split(' ')[0]), StringComparer.Ordinal);
        Assert.Equal("+2 more: " + Path, lines[6]);
    }

    [Fact]
    public async Task Lines_FiveFails_ShowAllFiveAndNoMoreAsync()
    {
        ScriptHost host = FailingHost(5);
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Fails(5, string.Empty)), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(6, lines.Count);
        Assert.StartsWith("s5 ", lines[5], StringComparison.Ordinal);
    }

    // out_chars caps the whole stdout: the lines that do not fit become "+N more".
    [Theory]
    [InlineData(200)]
    [InlineData(300)]
    [InlineData(450)]
    [InlineData(2000)]
    public async Task Lines_OutChars_CapTheWholeStdoutAsync(int outChars)
    {
        string json = Fails(7, ",\"out_chars\":" + outChars.ToString(System.Globalization.CultureInfo.InvariantCulture));

        ScriptHost host = FailingHost(7);
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.InRange(string.Join('\n', lines).Length, 0, outChars);
        Assert.StartsWith("+", lines[^1], StringComparison.Ordinal);
        int shown = lines.Count - 2;
        Assert.Equal("+" + (7 - shown).ToString(System.Globalization.CultureInfo.InvariantCulture) + " more: " + Path, lines[^1]);
    }

    // A summary whose path would take it over 200 characters names the file alone.
    [Fact]
    public async Task Lines_LongResultPath_SummaryNamesTheFileAloneAsync()
    {
        string path = "/" + new string('d', 230) + "/p1-20260101-120000000-abc123.json";

        ScriptHost host = new();
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), path);

        Assert.Equal("plan p1: 1/1 pass 0 fail 0 skip 0.0s exit 0 result p1-20260101-120000000-abc123.json", lines[0]);
    }

    [Fact]
    public async Task Lines_LongEverything_SummaryStaysWithinTwoHundredAsync()
    {
        string id = new('a', 48);
        string json = Fails(7, string.Empty).Replace("\"p1\"", "\"" + id + "\"", StringComparison.Ordinal);
        string path = "/" + new string('d', 230) + "/" + id + "-20260101-120000000-abc123.json";

        ScriptHost host = FailingHost(7);
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken), path);

        Assert.InRange(lines[0].Length, 1, 200);
        Assert.StartsWith("plan " + id + ": 0/7 pass 7 fail", lines[0], StringComparison.Ordinal);
    }

    // The summary is cut at 200 between code points: a surrogate pair at the cut is dropped whole, never split.
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abc")]
    public async Task Lines_SummaryCutInsideAPair_NeverSplitsItAsync(string pad)
    {
        string id = new('a', 48);
        string json = Fails(7, string.Empty).Replace("\"p1\"", "\"" + id + "\"", StringComparison.Ordinal);
        string emoji = string.Concat(Enumerable.Repeat("\U0001F600", 40));
        string path = "/" + new string('d', 230) + "/" + pad + emoji + ".json";
        ScriptHost host = FailingHost(7);
        host.Cost["get Order.F1"] = TimeSpan.FromSeconds(1000);

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(json, from: "s2"), host, host.Clock, asks: null, TestContext.Current.CancellationToken);
        string summary = PlanStdout.Lines(result, path)[0];

        Assert.InRange(summary.Length, 150, 200);
        for (int index = 0; index < summary.Length; index++)
        {
            bool paired = char.IsHighSurrogate(summary[index])
                ? index + 1 < summary.Length && char.IsLowSurrogate(summary[index + 1])
                : !char.IsLowSurrogate(summary[index]) || (index > 0 && char.IsHighSurrogate(summary[index - 1]));
            Assert.True(paired, "a lone surrogate at " + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task Lines_LongAnswer_NonPassLineStaysWithinThreeHundredAsync()
    {
        ScriptHost host = new ScriptHost().On("get Order.Status", "p\"" + new string('x', 500) + "\"");

        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Json(Get("s1"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal(300, lines[1].Length);
        Assert.EndsWith("… 0.0s", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lines_NoResultFile_SayResultNotWrittenAsync()
    {
        ScriptHost host = FailingHost(7);
        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Fails(7, string.Empty)), host, host.Clock, asks: null, TestContext.Current.CancellationToken), resultPath: null);

        Assert.EndsWith(" exit 1 result not written", lines[0], StringComparison.Ordinal);
        Assert.Equal("+2 more: result not written", lines[^1]);
    }

    // The plan's own text with a space or a quote is quoted in a line.
    [Fact]
    public async Task Lines_AddressWithASpace_IsQuotedAsync()
    {
        ScriptHost host = new ScriptHost().On("act Save Order", "0 matches: \"Save Order\"", 1);

        IReadOnlyList<string> lines = PlanStdout.Lines(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "act", ",\"addr\":\"Save Order\""))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.Equal("s1 act \"Save Order\" fail miss: want \"exit 0\" got 0 matches: \"Save Order\" 0.0s", lines[1]);
    }

    // A set of an address that looks like a secret never shows its value (security review, finding 5).
    [Fact]
    public async Task Lines_FailedSetOfASecretLikeAddress_ShowNoValueAsync()
    {
        ScriptHost host = new ScriptHost().On("set Login.Password hunter2", "set Login.Password=p\"hunter2\" (field read back p\"hunter2\")", 1);

        IReadOnlyList<string> lines = PlanStdout.Lines(
            await PlanRunner.RunAsync(Compiled(Json(Step("s1", "set", ",\"addr\":\"Login.Password\",\"value\":\"hunter2\""))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), Path);

        Assert.All(lines, line => Assert.DoesNotContain("hunter2", line, StringComparison.Ordinal));
        Assert.Equal(2, lines.Count);
    }

    private static string Get(string id) =>
        Step(id, "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}");

    // N get steps s1..sN that each fail, under continue, with more limits.
    private static string Fails(int count, string limits)
    {
        string steps = string.Join(
            ',',
            Enumerable.Range(1, count).Select(index =>
                Step("s" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "get", ",\"addr\":\"Order.F" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\",\"expect\":{\"value\":\"Open\"}")));
        return Json(steps, ",\"limits\":{\"on_fail\":\"continue\"" + limits + "}");
    }

    private static ScriptHost FailingHost(int count)
    {
        ScriptHost host = new();
        for (int index = 1; index <= count; index++)
        {
            _ = host.On("get Order.F" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), "p\"On Hold since a long time ago in the order of things\"");
        }

        return host;
    }
}
