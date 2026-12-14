using System.Text.Json;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The CTRF 0.2.0 report of a run: one test per step of pre and steps, pass -> passed, fail -> failed, skipped ->
// skipped, error -> other; written new for the user alone and renamed over its path, so a link at the path is replaced,
// never followed. The modes are Unix permissions: on Windows they are neither set up nor checked.
public sealed class CtrfReportTests : IDisposable
{
    private static readonly DateTimeOffset _started = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();

    public CtrfReportTests() => _ = Directory.CreateDirectory(_temp.Path);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Bytes_Run_MapsTheStatusesOfPreAndStepsAsync()
    {
        (CompiledPlan plan, ScriptHost host) = MixedRun();
        using JsonDocument document = JsonDocument.Parse(CtrfReport.Bytes(await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        JsonElement root = document.RootElement;
        Assert.Equal(("CTRF", "0.2.0"), (root.GetProperty("reportFormat").GetString(), root.GetProperty("specVersion").GetString()));
        JsonElement results = root.GetProperty("results");
        Assert.Equal("uicheck", results.GetProperty("tool").GetProperty("name").GetString());
        Assert.Equal(
            "{\"tests\":5,\"passed\":2,\"failed\":1,\"pending\":0,\"skipped\":1,\"other\":1,\"start\":1767268800000,\"stop\":1767268801000}",
            results.GetProperty("summary").GetRawText());
        Assert.Equal(
            [
                "p1 mark passed  plan p1",
                "s1 get failed value plan p1",
                "s2 act other timeout plan p1",
                "s3 mark passed  plan p1",
                "s4 act skipped run-time plan p1",
            ],
            results.GetProperty("tests").EnumerateArray().Select(test => Test(test)),
            StringComparer.Ordinal);
        JsonElement extra = results.GetProperty("extra");
        Assert.Equal(("p1", RunId, 4), (extra.GetProperty("plan").GetString(), extra.GetProperty("run").GetString(), extra.GetProperty("exit").GetInt32()));
        Assert.Matches("^[0-9a-f]{64}$", extra.GetProperty("planSha256").GetString());
    }

    [Fact]
    public async Task Write_NewPath_MakesTheReportAndNothingElseAsync()
    {
        string path = Path.Combine(_temp.Path, "report.json");

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Null(CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal("CTRF", document.RootElement.GetProperty("reportFormat").GetString());
        Assert.Equal(["report.json"], Directory.EnumerateFileSystemEntries(_temp.Path).Select(entry => Path.GetFileName(entry)), StringComparer.Ordinal);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Write_NewPath_MakesTheFileForTheUserAloneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string path = Path.Combine(_temp.Path, "report.json");

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Null(CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task Write_ExistingFile_IsReplacedByTheReportAsync()
    {
        string path = Path.Combine(_temp.Path, "report.json");
        await File.WriteAllTextAsync(path, "old", TestContext.Current.CancellationToken);

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Null(CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        Assert.StartsWith("{\"reportFormat\":\"CTRF\"", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(["report.json"], Directory.EnumerateFileSystemEntries(_temp.Path).Select(entry => Path.GetFileName(entry)), StringComparer.Ordinal);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Write_ExistingFileOpenToOthers_EndsTheUsersAloneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string path = Path.Combine(_temp.Path, "report.json");
        await File.WriteAllTextAsync(path, "old", TestContext.Current.CancellationToken);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.OtherWrite);

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Null(CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.StartsWith("{\"reportFormat\":\"CTRF\"", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    // A link planted at the path is replaced by the report; the file it pointed at keeps its content.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Write_LinkAtThePath_IsReplacedNotFollowedAsync(bool targetExists)
    {
        string victim = Path.Combine(_temp.Path, "victim");
        if (targetExists)
        {
            await File.WriteAllTextAsync(victim, "keep", TestContext.Current.CancellationToken);
        }

        string path = Path.Combine(_temp.Path, "report.json");
        try
        {
            _ = File.CreateSymbolicLink(path, victim);
        }
        catch (Exception exception) when (OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException)
        {
            // Windows makes a symbolic link only with a privilege (or developer mode): the test is written for it.
            Assert.Skip("symbolic links need a privilege on Windows");
        }

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Null(CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        Assert.Null(new FileInfo(path).LinkTarget);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        Assert.StartsWith("{\"reportFormat\":\"CTRF\"", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(targetExists, File.Exists(victim));
        Assert.Equal(targetExists ? "keep" : null, targetExists ? await File.ReadAllTextAsync(victim, TestContext.Current.CancellationToken) : null);
    }

    [Fact]
    public async Task Write_MissingDirectory_SaysSoAndLeavesNothingAsync()
    {
        string path = Path.Combine(_temp.Path, "no", "report.json");

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        Assert.Equal("ctrf not written: DirectoryNotFoundException", CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_temp.Path));
    }

    [Fact]
    public async Task Write_DirectoryAtThePath_SaysSoAndLeavesNoTemporaryFileAsync()
    {
        string path = Path.Combine(_temp.Path, "report.json");
        _ = Directory.CreateDirectory(path);

        (CompiledPlan plan, ScriptHost host) = MixedRun();
        string? refusal = CtrfReport.Write(path, await PlanRunner.RunAsync(plan, host, host.Clock, asks: null, TestContext.Current.CancellationToken), _started);

        Assert.StartsWith("ctrf not written: ", refusal, StringComparison.Ordinal);
        Assert.Equal(["report.json"], Directory.EnumerateFileSystemEntries(_temp.Path).Select(entry => Path.GetFileName(entry)), StringComparer.Ordinal);
    }

    private static string Test(JsonElement test)
    {
        string message = test.TryGetProperty("message", out JsonElement value) ? value.GetString()! : string.Empty;
        return test.GetProperty("name").GetString() + " " + test.GetProperty("status").GetString() + " " + message + " "
            + test.GetProperty("suite").GetString();
    }

    // The plan and host of a mixed run: pre p1 passes; under continue s1 fails, s2 errors, s3 passes and s4 is skipped
    // by the run time. Evidence is no test.
    private static (CompiledPlan Plan, ScriptHost Host) MixedRun()
    {
        string json = Json(
            Step("s1", "get", ",\"addr\":\"A\",\"expect\":{\"value\":\"Open\"}") + "," + Step("s2", "act", ",\"addr\":\"Save\"") + ","
                + Step("s3", "mark") + "," + Step("s4", "act", ",\"addr\":\"Later\""),
            ",\"limits\":{\"on_fail\":\"continue\",\"run_s\":1},\"pre\":[" + Step("p1", "mark") + "],\"evidence\":["
                + Step("e1", "shot", ",\"addr\":\"A\"") + "]");
        ScriptHost host = new ScriptHost().On("get A", "p\"On Hold\"").On("act Save", "timeout", 4);
        host.Cost["mark"] = TimeSpan.FromMilliseconds(500);
        return (Compiled(json), host);
    }
}
