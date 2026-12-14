using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The result file uicheck-result/1: <state>/plans/results/<id>-<ts>-<nonce>.json, made new for the user alone under
// directories of the user alone, never through a link, at most 64 KB with its records cut in a fixed order.
// The modes are Unix permissions: their tests are skipped on Windows.
public sealed class PlanResultFileTests : IDisposable
{
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerOnlyDirectory = OwnerOnlyFile | UnixFileMode.UserExecute;

    private readonly TempDirectory _temp = new();

    public PlanResultFileTests() => _ = Directory.CreateDirectory(_temp.Path);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Write_Run_MakesTheFileUnderPlansResultsAsync()
    {
        ScriptHost host = new();
        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        string? refusal = PlanResultFile.Write(_temp.Path, result, out string? path);

        Assert.Null(refusal);
        Assert.Equal(Path.Combine(_temp.Path, "plans", "results", "p1-20260101-120000000-abc123.json"), path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Write_Run_MakesTheFileForTheUserAloneUnderPlansResultsAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        ScriptHost host = new();
        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        string? refusal = PlanResultFile.Write(_temp.Path, result, out string? path);

        Assert.Null(refusal);
        string results = Path.Combine(_temp.Path, "plans", "results");
        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(path!));
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(results));
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(Path.Combine(_temp.Path, "plans")));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Write_DirectoriesOpenToOthers_AreMadeTheUsersAloneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string results = Path.Combine(_temp.Path, "plans", "results");
        _ = Directory.CreateDirectory(results);
        File.SetUnixFileMode(Path.Combine(_temp.Path, "plans"), OwnerOnlyDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.SetUnixFileMode(results, OwnerOnlyDirectory | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);

        ScriptHost host = new();
        Assert.Null(PlanResultFile.Write(_temp.Path, await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), out _));

        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(results));
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(Path.Combine(_temp.Path, "plans")));
    }

    [Theory]
    [InlineData("plans")]
    [InlineData("plans/results")]
    public async Task Write_LinkWhereADirectoryGoes_WritesNothingThroughItAsync(string link)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string elsewhere = Path.Combine(_temp.Path, "elsewhere");
        _ = Directory.CreateDirectory(elsewhere);
        _ = Directory.CreateDirectory(Path.Combine(_temp.Path, "plans"));
        if (link is "plans")
        {
            Directory.Delete(Path.Combine(_temp.Path, "plans"));
        }

        _ = Directory.CreateSymbolicLink(Path.Combine(_temp.Path, link), elsewhere);

        ScriptHost host = new();
        string? refusal = PlanResultFile.Write(_temp.Path, await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), out string? path);

        Assert.Equal("result file not written: IOException", refusal);
        Assert.Null(path);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere, "*", SearchOption.AllDirectories));
    }

    // A link (dangling or not) or a file of the same name stands where the file goes: it is never written through or over.
    [Theory]
    [InlineData("dangling")]
    [InlineData("file")]
    [InlineData("existing")]
    public async Task Write_SomethingWhereTheFileGoes_IsNeverWrittenThroughOrOverAsync(string what)
    {
        // Every case but "existing" plants a link.
        Assert.SkipWhen(OperatingSystem.IsWindows() && what is not "existing", "Unix symbolic links");
        string results = Path.Combine(_temp.Path, "plans", "results");
        _ = Directory.CreateDirectory(results);
        string target = Path.Combine(results, "p1-20260101-120000000-abc123.json");
        string victim = Path.Combine(_temp.Path, "victim");
        if (what is "file")
        {
            await File.WriteAllTextAsync(victim, "keep", TestContext.Current.CancellationToken);
        }

        if (what is "existing")
        {
            await File.WriteAllTextAsync(target, "keep", TestContext.Current.CancellationToken);
        }
        else
        {
            _ = File.CreateSymbolicLink(target, victim);
        }

        ScriptHost host = new();
        string? refusal = PlanResultFile.Write(_temp.Path, await PlanRunner.RunAsync(Compiled(Json(Step("s1", "mark"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken), out _);

        Assert.Equal("result file not written: IOException", refusal);
        string kept = what is "dangling" ? "(none)" : await File.ReadAllTextAsync(what is "file" ? victim : target, TestContext.Current.CancellationToken);
        Assert.Equal(what is "dangling" ? "(none)" : "keep", kept);
        Assert.Equal(what is "file", File.Exists(victim));
    }

    [Fact]
    public async Task Bytes_Run_HoldTheHeadOfTheResultAsync()
    {
        string json = Json(
            Step("s1", "open", ",\"addr\":\"SO301000\"") + "," + Step("s2", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"src\":\"SOOrder.cs:12\"")
                + "," + Step("s3", "mark"),
            ",\"briefKey\":\"26.200/3f9a\",\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");
        ScriptHost host = new ScriptHost()
            .On("open SO301000", "opened x build=p\"51c8\"").On("get Order.Status", "p\"On Hold\"").On("act Cancel", "busy", 4);
        host.Cost["get Order.Status"] = TimeSpan.FromMilliseconds(1234);
        CompiledPlan plan = Compiled(json, from: null, resumedFrom: "r-20251231-235959999-abc123");

        using JsonDocument document = JsonDocument.Parse(PlanResultFile.Bytes(await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken)));

        JsonElement root = document.RootElement;
        Assert.Equal("uicheck-result/1", Text(root, "contract"));
        Assert.Equal("p1", Text(root, "plan"));
        Assert.Equal(plan.Sha256, Text(root, "planSha256"));
        Assert.Matches("^[0-9a-f]{64}$", Text(root, "planSha256"));
        Assert.Equal(RunId, Text(root, "run"));
        Assert.Equal("lab", Text(root, "site"));
        Assert.Equal("plan-p1", Text(root, "session"));
        Assert.Equal("r-20251231-235959999-abc123", Text(root, "resumedFrom"));
        Assert.Equal("p\"51c8\"", Text(root, "build"));
        Assert.Equal("26.200/3f9a", Text(root, "briefKey"));
        Assert.Equal(["cleanup c1 error timeout"], root.GetProperty("warnings").EnumerateArray().Select(item => item.GetString()), StringComparer.Ordinal);
        Assert.Equal(1, root.GetProperty("exit").GetInt32());
        Assert.Equal(1234, root.GetProperty("ms").GetInt64());
        Assert.Equal(
            "{\"pass\":1,\"fail\":1,\"error\":0,\"skipped\":1}",
            root.GetProperty("counts").GetRawText());
        Assert.False(root.TryGetProperty("truncated", out _));
    }

    // A passing step keeps {id, status, ms}; a non-pass, a kept or an evidence step the whole record; a skipped one no exit.
    [Fact]
    public async Task Bytes_Records_KeepWhatTheirStatusAsksForAsync()
    {
        string json = Json(
            Step("s1", "mark") + "," + Step("s2", "get", ",\"addr\":\"A\",\"keep\":true") + ","
                + Step("s3", "get", ",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"src\":\"SOOrder.cs:12\"") + "," + Step("s4", "mark"),
            ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\"") + "]");
        ScriptHost host = new ScriptHost()
            .On("get A", "p\"kept\"").On("get Order.Status", "p\"On Hold\"").On("shot A", "/s/out/plan-p1/0001-shot.png 185x21 tokens=6");

        using JsonDocument document = JsonDocument.Parse(PlanResultFile.Bytes(await PlanRunner.RunAsync(Compiled(json), host, host.Clock, asks: null, TestContext.Current.CancellationToken)));

        JsonElement[] steps = [.. document.RootElement.GetProperty("steps").EnumerateArray()];
        Assert.Equal("{\"id\":\"s1\",\"status\":\"pass\",\"ms\":0}", steps[0].GetRawText());
        Assert.Equal(
            "{\"id\":\"s2\",\"phase\":\"steps\",\"cmd\":\"get\",\"status\":\"pass\",\"why\":null,\"exit\":0,\"ms\":0,\"answer\":\"p\\u0022kept\\u0022\",\"want\":null,\"src\":null,\"ask\":null,\"shot\":null,\"spill\":null}",
            steps[1].GetRawText());
        Assert.Equal(
            "{\"id\":\"s3\",\"phase\":\"steps\",\"cmd\":\"get\",\"status\":\"fail\",\"why\":\"value\",\"exit\":0,\"ms\":0,\"answer\":\"p\\u0022On Hold\\u0022\",\"want\":\"Open\",\"src\":\"SOOrder.cs:12\",\"ask\":null,\"shot\":null,\"spill\":null}",
            steps[2].GetRawText());
        Assert.Equal("{\"id\":\"s4\",\"phase\":\"steps\",\"cmd\":\"mark\",\"status\":\"skipped\",\"why\":\"stopped\"}", steps[3].GetRawText());
        Assert.Equal("evidence", Text(steps[4], "phase"));
        Assert.Equal("/s/out/plan-p1/0001-shot.png", Text(steps[4], "shot"));
        Assert.Equal("/s/out/plan-p1/0001-shot.png 185x21 tokens=6", Text(steps[4], "answer"));
    }

    [Fact]
    public async Task Bytes_LongAnswer_IsCutToFourHundredWithTheRestCountedAsync()
    {
        ScriptHost host = new ScriptHost().On("get A", new string('x', 1000));

        using JsonDocument document = JsonDocument.Parse(
            PlanResultFile.Bytes(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "get", ",\"addr\":\"A\",\"keep\":true"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken)));

        string answer = Text(document.RootElement.GetProperty("steps")[0], "answer")!;
        Assert.InRange(answer.Length, 1, 400);
        Assert.Equal(new string('x', 388) + "…(+612)", answer);
    }

    [Theory]
    [InlineData("12 nodes … (spilled /s/out/plan-p1/0003-get.txt; uicheck more 3)", "/s/out/plan-p1/0003-get.txt; uicheck more 3")]
    [InlineData("12 nodes … (spilled /s/out/plan-p1/0003-get.txt; uicheck more 3 --session plan-p1)", "/s/out/plan-p1/0003-get.txt; uicheck more 3 --session plan-p1")]
    [InlineData("p\"x … (spilled /etc/passwd; uicheck more 1)\"", null)]
    [InlineData("p\"x … (spilled /etc/passwd; uicheck more 1\"", null)]
    [InlineData("p\"see (spilled /etc/passwd; uicheck more 1)\" … (spilled /s/a.txt; uicheck more 2)", "/s/a.txt; uicheck more 2")]
    [InlineData("p\"a\" … (spilled /etc/\"x; uicheck more 1)", null)]
    [InlineData("p\"a\" … (spilled /etc/x; uicheck more one)", null)]
    [InlineData("p\"a … (spilled /etc/x; uicheck more 1)", null)]
    [InlineData("no spill (spilled /etc/x; uicheck more 1)", null)]
    [InlineData("12 nodes … (spilled /s/a.txt; uicheck more 2); opened tab t2 http://h.example/child", "/s/a.txt; uicheck more 2")]
    [InlineData("12 nodes … (spilled /s/a.txt; uicheck more 2 --session p1); closed tab t3 (cap); +4 more tab notes: tabs", "/s/a.txt; uicheck more 2 --session p1")]
    [InlineData("p\"x … (spilled /etc/passwd; uicheck more 1)\"; opened tab t2 http://h.example/child", null)]
    [InlineData("12 nodes … (spilled /s/a.txt; uicheck more 2); not a note", null)]
    public async Task Bytes_Spill_IsOnlyTheUnquotedTailOfTheWriterAsync(string answer, string? spill)
    {
        ScriptHost host = new ScriptHost().On("get A", answer);

        using JsonDocument document = JsonDocument.Parse(
            PlanResultFile.Bytes(await PlanRunner.RunAsync(Compiled(Json(Step("s1", "get", ",\"addr\":\"A\",\"keep\":true"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken)));

        Assert.Equal(spill, Text(document.RootElement.GetProperty("steps")[0], "spill"));
    }

    // Over 64 KB: trailing passing records go first, then skipped ones; non-pass records stay; the file says how many went.
    [Fact]
    public async Task Bytes_OverSixtyFourKilobytes_DropsTrailingPassingRecordsFirstAsync()
    {
        string answer = new('<', 400);
        List<string> steps = [];
        ScriptHost host = new();
        for (int index = 1; index <= 60; index++)
        {
            string id = "s" + index.ToString(CultureInfo.InvariantCulture);
            steps.Add(Step(id, "get", ",\"addr\":\"A" + id + "\",\"keep\":true,\"src\":\"" + new string('<', 160) + "\""));
            _ = host.On("get A" + id, answer, index is 30 or 40 ? 1 : 0);
        }

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(string.Join(',', steps), ",\"limits\":{\"on_fail\":\"continue\",\"steps\":100}")), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        byte[] bytes = PlanResultFile.Bytes(result);

        Assert.InRange(bytes.Length, 1, 64 * 1024);
        using JsonDocument document = JsonDocument.Parse(bytes);
        string[] ids = [.. document.RootElement.GetProperty("steps").EnumerateArray().Select(step => Text(step, "id")!)];
        int dropped = document.RootElement.GetProperty("truncated").GetProperty("steps").GetInt32();
        Assert.Equal(60 - ids.Length, dropped);
        Assert.Contains("s30", ids, StringComparer.Ordinal);
        Assert.Contains("s40", ids, StringComparer.Ordinal);
        int kept = ids.Length - 2;
        string[] expected = [.. Enumerable.Range(1, 60).Select(index => "s" + index.ToString(CultureInfo.InvariantCulture))
            .Where((id, index) => index < kept + (index >= 30 ? 1 : 0) + (index >= 40 ? 1 : 0) || id is "s30" or "s40"),];
        Assert.Equal(expected, ids);
        Assert.Equal(60, document.RootElement.GetProperty("counts").GetProperty("pass").GetInt32() + 2);
    }

    [Fact]
    public async Task Bytes_OverSixtyFourKilobytesWithSkips_DropsPassingThenSkippedAsync()
    {
        string answer = new('<', 400);
        List<string> steps = [];
        ScriptHost host = new();
        for (int index = 1; index <= 40; index++)
        {
            string id = "s" + index.ToString(CultureInfo.InvariantCulture);
            steps.Add(Step(id, "get", ",\"addr\":\"A" + id + "\",\"keep\":true,\"src\":\"" + new string('<', 160) + "\""));
            _ = host.On("get A" + id, answer, index is 39 ? 1 : 0);
        }

        PlanRunResult result = await PlanRunner.RunAsync(Compiled(Json(string.Join(',', steps))), host, host.Clock, asks: null, TestContext.Current.CancellationToken);

        using JsonDocument document = JsonDocument.Parse(PlanResultFile.Bytes(result));
        string[] ids = [.. document.RootElement.GetProperty("steps").EnumerateArray().Select(step => Text(step, "id")!)];
        Assert.Contains("s39", ids, StringComparer.Ordinal);
        Assert.Contains("s40", ids, StringComparer.Ordinal);
        Assert.True(document.RootElement.TryGetProperty("truncated", out _));
        Assert.DoesNotContain("s38", ids, StringComparer.Ordinal);
    }

    // A set of an address that looks like a secret never writes its value to the file.
    [Fact]
    public async Task Bytes_SetOfASecretLikeAddress_HoldsNoValueAsync()
    {
        ScriptHost host = new ScriptHost().On("set User.Password hunter2", "set User.Password=p\"hunter2\"");

        byte[] bytes = PlanResultFile.Bytes(
            await PlanRunner.RunAsync(Compiled(Json(Step("s1", "set", ",\"addr\":\"User.Password\",\"value\":\"hunter2\",\"keep\":true"))), host, host.Clock, asks: null, TestContext.Current.CancellationToken));

        Assert.DoesNotContain("hunter2", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    private static string? Text(JsonElement element, string key) =>
        element.TryGetProperty(key, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;
}
