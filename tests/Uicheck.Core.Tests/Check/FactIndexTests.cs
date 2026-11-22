using System.Globalization;
using System.Text;
using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The fact index of check run (docs/cases/0003-feedback-loop, section 2.6, slice S6) on a temporary state directory:
// its place and mode, its open and verdict lines and their keys, plan text only, {run} and {nonce} kept unexpanded, a
// line that does not read skipped and counted, its age in the verdict file, the roll at its cap, a lock that stays
// taken, and many runs appending at once. The cap is 4 MB unless the index is made with another: one roll row writes an
// index past the product's cap by hand, the small-cap rows roll a few lines through the open and through the close.
public sealed class FactIndexTests : IDisposable
{
    // The cap of the index (section 2.6 names none; the writer's report and the product: 4 MB).
    private const long Cap = 4L * 1024 * 1024;

    private readonly TempDirectory _state = new();

    public FactIndexTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    private string IndexPath => Path.Combine(_state.Path, "checks", IndexName);

    // <state>/checks/facts.jsonl, 0600 when made; one open line per run, then one verdict line per judged main step with
    // an expectation (the open of the plan has none), each with its keys.
    [Fact]
    public async Task Lines_OneOpenAndOneVerdictLinePerJudgedStep_WithTheirKeysAsync()
    {
        string steps = GreenSteps + "," + Get("s3", "Order.Total", "12", ",\"premise\":\"p1\"");
        string json = Doc("\"premises\":[" + Premise("p1", basis: "data") + "]," + Verify(RouteOf("field")) + "," + Limits(), PlanOf(steps));
        CheckHosts hosts = Green().On("get Order.Total", "p\"12\"");

        using CheckRan ran = await RunAsync(_state.Path, json, hosts);

        Assert.True(File.Exists(IndexPath), IndexPath);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(IndexPath));
        }

        List<JsonDocument> lines = IndexLines(_state.Path);
        Assert.Equal(["open", "verdict", "verdict"], lines.Select(line => line.RootElement.GetProperty("t").GetString()), StringComparer.Ordinal);
        JsonElement open = lines[0].RootElement;
        Assert.Equal(["t", "time", "check", "checkSha256", "run"], Keys(open));
        Assert.Equal(("c1", ran.Check.Sha256, ran.Check.Plan.RunId), (open.GetProperty("check").GetString(), open.GetProperty("checkSha256").GetString(), open.GetProperty("run").GetString()));

        string[] keys = ["t", "time", "check", "checkSha256", "run", "step", "screen", "cmd", "addr", "expect", "basis", "status", "verdict", "file"];
        JsonElement[] verdicts = [.. lines.Skip(1).Select(line => line.RootElement)];
        Assert.All(verdicts, line => Assert.Equal(keys.Order(StringComparer.Ordinal), Keys(line).Order(StringComparer.Ordinal)));
        Assert.Equal(["s2", "s3"], verdicts.Select(line => line.GetProperty("step").GetString()), StringComparer.Ordinal);
        Assert.Equal(["Order.Status", "Order.Total"], verdicts.Select(line => line.GetProperty("addr").GetString()), StringComparer.Ordinal);
        Assert.All(verdicts, line =>
        {
            Assert.Equal(("SO301000", "get", "pass"), (line.GetProperty("screen").GetString(), line.GetProperty("cmd").GetString(), line.GetProperty("status").GetString()));
            Assert.Equal(("verified-pass", ran.VerdictName), (line.GetProperty("verdict").GetString(), line.GetProperty("file").GetString()));
            Assert.Equal(("c1", ran.Check.Sha256), (line.GetProperty("check").GetString(), line.GetProperty("checkSha256").GetString()));
        });
        Assert.Equal("{\"value\":\"Open\"}", verdicts[0].GetProperty("expect").GetRawText());
        Assert.Equal([JsonValueKind.Null, JsonValueKind.String], verdicts.Select(line => line.GetProperty("basis").ValueKind));
        Assert.Equal("data", verdicts[1].GetProperty("basis").GetString());
        lines.ForEach(line => line.Dispose());
    }

    // A second run appends: two open lines, and the verdict file of the second names the index as the run found it.
    [Fact]
    public async Task Lines_ASecondRunAppends_AndItsVerdictFileNamesTheIndexAgeAsync()
    {
        using CheckRan first = await RunAsync(_state.Path, Doc(Limits()), Green(), nonce: "n1");
        using CheckRan second = await RunAsync(_state.Path, Doc(Limits()), Green(), nonce: "n2");

        List<JsonDocument> lines = IndexLines(_state.Path);
        Assert.Equal(["open", "verdict", "open", "verdict"], lines.Select(line => line.RootElement.GetProperty("t").GetString()), StringComparer.Ordinal);
        Assert.Equal(0, first.Root.GetProperty("indexLines").GetInt32());
        Assert.Equal(JsonValueKind.Null, first.Root.GetProperty("indexFirst").ValueKind);
        Assert.Equal(2, second.Root.GetProperty("indexLines").GetInt32());
        Assert.Equal(lines[0].RootElement.GetProperty("time").GetString(), second.Root.GetProperty("indexFirst").GetString());
        Assert.Equal(0, second.Root.GetProperty("indexSkipped").GetInt32());
        Assert.Equal(JsonValueKind.Null, second.Root.GetProperty("indexError").ValueKind);
        lines.ForEach(line => line.Dispose());
    }

    // Section 5: the index holds plan text only. The page shows a marker the plan never names; the verdict file quotes
    // it, the index never holds it.
    [Fact]
    public async Task Lines_NeverHoldPageTextAsync()
    {
        const string Marker = "Zq9marker";
        CheckHosts hosts = Green().On(Status, "p\"" + Marker + " On Hold\"").On(StatusText, "p\"" + Marker + " On Hold\"");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        Assert.Contains(Marker, await File.ReadAllTextAsync(ran.VerdictPath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        string index = await File.ReadAllTextAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.Contains("\"verdict\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, index, StringComparison.Ordinal);
    }

    // A fact's address and expectation are stored as the plan wrote them: {run} and {nonce} unexpanded.
    [Fact]
    public async Task Lines_KeepRunAndNonceUnexpandedAsync()
    {
        const string step = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Description\",\"expect\":{\"value\":\"{desc}\"}}";
        string plan = PlanOf(Open + "," + step, ",\"data\":{\"desc\":\"lab {nonce} {run}\"}");
        CompiledCheck check = Compiled(Doc(Limits(), plan), PlanKit.Nonce);
        string filled = "lab " + PlanKit.Nonce + " " + check.Plan.RunId;
        CheckHosts hosts = Green().On("get Order.Description", "p\"" + filled + "\"");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits(), plan), hosts);

        Assert.Equal("unverified", ran.Words.Verdict);
        using JsonDocument line = Assert.Single(IndexLines(_state.Path), line => line.RootElement.GetProperty("t").GetString() is "verdict");
        Assert.Equal("lab {nonce} {run}", line.RootElement.GetProperty("expect").GetProperty("value").GetString());
        Assert.Equal("Order.Description", line.RootElement.GetProperty("addr").GetString());
    }

    // A line that does not read (no JSON, a line cut by a crash) is skipped and counted, never fatal; the next lines are
    // never glued to a cut one; the verdict file names the index's first time, its lines and the skipped ones.
    [Fact]
    public async Task Corrupt_ALineThatDoesNotRead_IsSkippedAndCountedAsync()
    {
        _ = MakeChecks(_state.Path);
        string before = OpenLine("old", "r-old", "2025-12-01T00:00:00Z") + "\n"
            + "this is no json\n"
            + "{\"t\":\"verdict\",\"time\":\"2025-12-01T00:00:01Z\",\"check\":\"old\",\"checkSha256\":\"00\",\"run\":\"r-old\",\"step\":null,\"verdict\":\"unverified\",\"file\":null}\n"
            + "{\"t\":\"open\",\"ti";
        await File.WriteAllTextAsync(IndexPath, before, TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), Green());

        Assert.Equal(("verified-pass", 0), (ran.Words.Verdict, ran.Exit));
        Assert.Equal("2025-12-01T00:00:00Z", ran.Root.GetProperty("indexFirst").GetString());
        Assert.Equal(4, ran.Root.GetProperty("indexLines").GetInt32());
        Assert.Equal(2, ran.Root.GetProperty("indexSkipped").GetInt32());
        Assert.Equal(JsonValueKind.Null, ran.Root.GetProperty("indexError").ValueKind);
        string after = await File.ReadAllTextAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.StartsWith(before, after, StringComparison.Ordinal);
        string[] added = after[before.Length..].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, added.Length);
        Assert.All(added, text =>
        {
            using JsonDocument line = JsonDocument.Parse(text);
            Assert.Equal("c1", line.RootElement.GetProperty("check").GetString());
        });
    }

    // An index past its cap rolls to facts.1.jsonl: the new index keeps the latest verdict line of every fact and the
    // open lines no verdict closed, and stays under the cap; the run's own open line follows them.
    [Fact]
    public async Task Roll_PastTheCap_KeepsTheLatestVerdictPerFactAndTheUnclosedOpensAsync()
    {
        _ = MakeChecks(_state.Path);
        string older = FactLine("old", "r-a1", "Order.Status", "verified-mismatch", "old-a1.json");
        string latest = FactLine("old", "r-a2", "Order.Status", "verified-pass", "old-a2.json");
        string firstPad = FactLine("pad", "r-p0", "Order.Pad", "unverified", "pad-0.json");
        string crashed = OpenLine("crashy", "r-crash", "2025-12-02T00:00:00Z");
        StringBuilder text = new();
        _ = text.Append(OpenLine("old", "r-a1", "2025-12-01T00:00:00Z")).Append('\n').Append(older).Append('\n').Append(firstPad).Append('\n');
        int pads = 1;
        string lastPad = firstPad;
        while (text.Length <= Cap)
        {
            lastPad = FactLine("pad", "r-p" + pads.ToString(CultureInfo.InvariantCulture), "Order.Pad", "unverified", "pad-" + pads.ToString(CultureInfo.InvariantCulture) + ".json");
            _ = text.Append(lastPad).Append('\n');
            pads++;
        }

        _ = text.Append(crashed).Append('\n').Append(latest).Append('\n');
        await File.WriteAllTextAsync(IndexPath, text.ToString(), TestContext.Current.CancellationToken);

        FactIndex index = new(_state.Path, new StepClock());
        FactIndex.Lookup lookup = await index.OpenAsync(Compiled(Doc(Limits()), "n1"), TestContext.Current.CancellationToken);

        Assert.Null(lookup.Error);
        Assert.Empty(lookup.Flags);
        string rolled = Path.Combine(_state.Path, "checks", RolledName);
        Assert.True(File.Exists(rolled), rolled);
        Assert.Contains(older, await File.ReadAllTextAsync(rolled, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        string[] kept = await File.ReadAllLinesAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.True(new FileInfo(IndexPath).Length < Cap, new FileInfo(IndexPath).Length.ToString(CultureInfo.InvariantCulture));
        Assert.Contains(latest, kept, StringComparer.Ordinal);
        Assert.Contains(lastPad, kept, StringComparer.Ordinal);
        Assert.Contains(crashed, kept, StringComparer.Ordinal);
        Assert.DoesNotContain(older, kept, StringComparer.Ordinal);
        Assert.DoesNotContain(firstPad, kept, StringComparer.Ordinal);
        using (JsonDocument own = JsonDocument.Parse(kept[^1]))
        {
            Assert.Equal(("open", "c1"), (own.RootElement.GetProperty("t").GetString(), own.RootElement.GetProperty("check").GetString()));
        }

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(IndexPath));
        }

        // The open line kept still reports the crash to the next run of its id.
        FactIndex.Lookup next = await index.OpenAsync(Compiled(Doc(Limits(), id: "\"crashy\""), "n2"), TestContext.Current.CancellationToken);
        Assert.Contains("crashed", next.Flags, StringComparer.Ordinal);
    }

    // A cap of a few hundred bytes: the open line that would take a few hand-written lines past it rolls them to facts.1.jsonl (all of
    // them, as they were); the index keeps the latest verdict line of each fact and the open line no verdict closed, in
    // their order, then the run's own open line, and is under the cap.
    [Fact]
    public async Task Roll_AsmallCap_RollsThroughTheOpenAsync()
    {
        _ = MakeChecks(_state.Path);
        string[] before =
        [
            OpenLine("old", "r-a1", "2025-12-01T00:00:00Z"),
            FactLine("old", "r-a1", "Order.Status", "verified-mismatch", "old-a1.json"),
            FactLine("pad", "r-p1", "Order.Pad", "unverified", "pad-1.json"),
            OpenLine("crashy", "r-crash", "2025-12-02T00:00:00Z"),
            FactLine("pad", "r-p2", "Order.Pad", "unverified", "pad-2.json"),
            FactLine("old", "r-a2", "Order.Status", "verified-pass", "old-a2.json"),
            FactLine("pad", "r-p3", "Order.Pad", "unverified", "pad-3.json"),
        ];
        string text = string.Concat(before.Select(line => line + "\n"));

        // The lines fit under the cap; the open line of a run (over 50 bytes) does not.
        long smallCap = text.Length + 50;
        await File.WriteAllTextAsync(IndexPath, text, TestContext.Current.CancellationToken);

        FactIndex index = new(_state.Path, new StepClock(), smallCap);
        FactIndex.Lookup lookup = await index.OpenAsync(Compiled(Doc(Limits()), "n1"), TestContext.Current.CancellationToken);

        Assert.Null(lookup.Error);
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(_state.Path, "checks", RolledName), TestContext.Current.CancellationToken));
        string[] kept = await File.ReadAllLinesAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.Equal([before[3], before[5], before[6]], kept[..^1]);
        using (JsonDocument own = JsonDocument.Parse(kept[^1]))
        {
            Assert.Equal(("open", "c1"), (own.RootElement.GetProperty("t").GetString(), own.RootElement.GetProperty("check").GetString()));
        }

        Assert.True(new FileInfo(IndexPath).Length <= smallCap, new FileInfo(IndexPath).Length.ToString(CultureInfo.InvariantCulture));
    }

    // A cap the open line of a run fits under but its closing line does not: the close rolls, keeps the run's own open
    // line (no verdict closed it yet) and appends the closing line after it, so the next run of the id is no crash; the
    // index under the cap after every run.
    [Fact]
    public async Task Roll_AsmallCap_RollsThroughTheCloseAndKeepsTheRunsOwnOpenLineAsync()
    {
        FrozenClock clock = new();
        CheckVerdict verdict = new("unverified", "single-route", "human", 1, Step: null, Kind: null);
        CompiledCheck first = Compiled(Doc(Limits()), "n1");
        FactIndex measure = new(_state.Path, clock);
        _ = await measure.OpenAsync(first, TestContext.Current.CancellationToken);
        long openBytes = new FileInfo(IndexPath).Length;
        Assert.Null(await measure.CloseAsync(first, verdict, last: null, "c1-1.json"));
        long cycleBytes = new FileInfo(IndexPath).Length;

        // The second run's open fits (2 lines + 1 open, with 16 bytes to spare), its close (longer than 16) does not.
        long cap = cycleBytes + openBytes + 16;
        FactIndex index = new(_state.Path, clock, cap);
        CompiledCheck second = Compiled(Doc(Limits()), "n2");
        FactIndex.Lookup open = await index.OpenAsync(second, TestContext.Current.CancellationToken);
        Assert.Empty(open.Flags);
        Assert.False(File.Exists(Path.Combine(_state.Path, "checks", RolledName)));
        Assert.Null(await index.CloseAsync(second, verdict, last: null, "c1-2.json"));

        Assert.True(File.Exists(Path.Combine(_state.Path, "checks", RolledName)));
        List<JsonDocument> lines = IndexLines(_state.Path);
        Assert.Equal(["open", "verdict"], lines.Select(line => line.RootElement.GetProperty("t").GetString()), StringComparer.Ordinal);
        Assert.All(lines, line => Assert.Equal(second.Plan.RunId, line.RootElement.GetProperty("run").GetString()));
        lines.ForEach(line => line.Dispose());
        Assert.True(new FileInfo(IndexPath).Length <= cap);

        FactIndex.Lookup third = await index.OpenAsync(Compiled(Doc(Limits()), "n3"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("crashed", third.Flags, StringComparer.Ordinal);
    }

    // The lock of the index taken by another for the whole wait: the run still gives its verdict, and the verdict file
    // says indexError busy.
    [Fact]
    public async Task Busy_TheLockStaysTaken_TheRunStillGivesItsVerdictAsync()
    {
        string checks = MakeChecks(_state.Path);
        await using FileStream held = new(Path.Combine(checks, "checks.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), Green());

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("busy", ran.Root.GetProperty("indexError").GetString());
        Assert.Empty(ran.Flags);
        Assert.True(held.CanWrite);
    }

    // N runs of other ids appending through the index at once: N open lines and N closing lines, every line JSON, none
    // lost or torn, each lookup and close with no error.
    [Fact]
    public async Task Concurrency_NRunsAppendingAtOnce_LoseNoLineAsync()
    {
        const int N = 8;
        FrozenClock clock = new();
        CheckVerdict verdict = new("unverified", "single-route", "human", 1, Step: null, Kind: null);
        List<CompiledCheck> checks = [];
        List<Task<(FactIndex.Lookup Open, string? Close)>> runs = [];
        for (int i = 0; i < N; i++)
        {
            string n = i.ToString(CultureInfo.InvariantCulture);
            CompiledCheck check = Compiled(Doc(Limits(), id: "\"c" + n + "\""), "n" + n);
            checks.Add(check);
            runs.Add(Task.Run(
                async () =>
                {
                    FactIndex index = new(_state.Path, clock);
                    FactIndex.Lookup open = await index.OpenAsync(check, TestContext.Current.CancellationToken);
                    string? close = await index.CloseAsync(check, verdict, last: null, check.Id + ".json");
                    return (open, close);
                },
                TestContext.Current.CancellationToken));
        }

        (FactIndex.Lookup Open, string? Close)[] results = await Task.WhenAll(runs);

        Assert.All(results, result => Assert.Null(result.Open.Error));
        Assert.All(results, result => Assert.Null(result.Close));
        List<JsonDocument> lines = IndexLines(_state.Path);
        Assert.Equal(2 * N, lines.Count);
        string[] opens = [.. lines.Where(line => line.RootElement.GetProperty("t").GetString() is "open").Select(line => line.RootElement.GetProperty("check").GetString()!)];
        string[] closes = [.. lines.Where(line => line.RootElement.GetProperty("t").GetString() is "verdict").Select(line => line.RootElement.GetProperty("check").GetString()!)];
        string[] ids = [.. checks.Select(check => check.Id).Order(StringComparer.Ordinal)];
        Assert.Equal(ids, opens.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(ids, closes.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        lines.ForEach(line => line.Dispose());
    }

    // An open line of the index, written by hand.
    private static string OpenLine(string check, string run, string time) =>
        "{\"t\":\"open\",\"time\":\"" + time + "\",\"check\":\"" + check + "\",\"checkSha256\":\"00\",\"run\":\"" + run + "\"}";

    // A verdict line with its fact on SO301000, written by hand.
    private static string FactLine(string check, string run, string addr, string verdict, string file)
    {
        return "{\"t\":\"verdict\",\"time\":\"2025-12-01T00:00:00Z\",\"check\":\"" + check + "\",\"checkSha256\":\"00\",\"run\":\"" + run
            + "\",\"step\":\"s2\",\"screen\":\"SO301000\",\"cmd\":\"get\",\"addr\":\"" + addr + "\",\"expect\":{\"value\":\"Open\"},\"basis\":null,"
            + "\"status\":\"pass\",\"verdict\":\"" + verdict + "\",\"file\":\"" + file + "\"}";
    }
}
