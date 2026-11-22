using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Fault.Tests;

// The write guard of `uicheck check run` end to end (docs/cases/0003-feedback-loop, section 2.4, slice S4), against a
// real host of the site lab with the acuui layer, signed in: the save of TB301000 lands with its answer cut, then the
// site stalls, and the open of the stall waits out its navigation timeout of 30 s. Both rows assert on the one run of
// CutSaveRun (the same check; the watcher of the first row only counts), so the stall is waited out once.
public sealed partial class CheckRunCutSaveFlowTests(CutSaveRun run) : IClassFixture<CutSaveRun>
{
    private const string SavePath = CutSaveRun.SavePath;

    // The rerun is refused; no save request reaches the fixture after attempt 1's own (counted 5 s into its stall, when
    // its page is long gone); unverified write-ran, next=human, exit 1, naming the save.
    [Fact]
    public async Task CutSave_ThenAStall_RefusesTheRerunAndSendsNoSaveAfterTheAttemptAsync()
    {
        (int code, string[] lines, int? duringStall) = await run.RanAsync();

        Assert.Equal(1, code);
        Assert.Matches(@"^check so-cut: unverified s3 act reason=write-ran attempts=1 next=human verdict \S+$", lines[0]);
        int counted = Assert.NotNull(duringStall);
        Assert.True(counted >= 1, "the save never reached the fixture");
        Assert.Equal(counted, SaveCount());
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        Assert.Equal("s3", verdict.RootElement.GetProperty("write").GetProperty("step").GetString());
        Assert.Equal(1, ResultCount());
    }

    // The same run, as S4 states it: the tool sends no second save, no second click and no rerun. Every save request
    // that reaches the fixture carries the first click of one page load (x-click "<page>.1"), and the verdict holds one
    // attempt. The number of those requests is not the tool's: Chromium sends a POST again, with the same click, when
    // the keep-alive connection it reused is cut before any answer byte.
    [Fact]
    public async Task CutSave_ThenAStall_EverySaveRequestCarriesTheOneClickOfAttemptOneAsync()
    {
        (int code, string[] lines, _) = await run.RanAsync();

        FixtureRequest[] saves = [.. run.Lab.Fixture.RequestLog.Where(request => request.Path is SavePath)];
        string seen = string.Join(" | ", run.Lab.Fixture.RequestLog.Select(request =>
            request.Path + " conn=" + request.Connection + " #" + request.OnConnection.ToString(CultureInfo.InvariantCulture)
            + " at=" + request.At.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " click=" + request.Click));
        Assert.Equal(1, code);
        Assert.Contains(" reason=write-ran attempts=1 ", lines[0], StringComparison.Ordinal);
        Assert.True(saves.Length > 0, seen);
        string?[] clicks = [.. saves.Select(save => save.Click).Distinct(StringComparer.Ordinal)];
        Assert.True(clicks is [{ } click] && click.EndsWith(".1", StringComparison.Ordinal), seen);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        _ = Assert.Single(Attempts(verdict));
    }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VerdictTail { get; }

    private static JsonElement[] Attempts(JsonDocument verdict) => [.. verdict.RootElement.GetProperty("attempts").EnumerateArray()];

    // The save requests of TB301000 the fixture was asked for.
    private int SaveCount() => run.Lab.Fixture.RequestedPaths.Count(path => path is SavePath);

    // The plan result files written so far: one per attempt that ran.
    private int ResultCount() => Directory.Exists(run.Results) ? Directory.GetFiles(run.Results, "*.json").Length : 0;

    // The verdict file line 1 names, read (owner-only).
    private async Task<JsonDocument> VerdictAsync(string line)
    {
        Match match = VerdictTail.Match(line);
        Assert.True(match.Success, line);
        string shown = match.Groups["path"].Value;
        string path = Path.IsPathRooted(shown) ? shown : Path.Combine(run.Sandbox.StateOf("lab"), "checks", "results", shown);
        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }
}
