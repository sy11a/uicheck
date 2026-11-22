using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Cli.Tests;

// Evidence shots, `uicheck check report` and its lint end to end (docs/cases/0003-feedback-loop, sections 2.7, 2.9, slice
// S8): the entry point in this process against a real host of the site lab with the acuui layer and a headless Chromium
// on the SO301000 page of the fixture, signed in, as CheckRunFlowTests. Real shots after a passing and a missing step, one
// picture per attempt; a shot that misses changes nothing; a second run keeps the first run's pictures; the report of a
// run with --lint is clean against the host's own journal; a changed picture, a removed journal line, and review
// finding 8 (an earlier run's identical journal line never satisfies a later run).
[Collection("console")]
public sealed partial class CheckReportFlowTests : IAsyncLifetime
{
    private const string PlanHead = "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],";
    private const string OpenStep = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    // Two reads that pass on the fixture.
    private const string GreenPlan = PlanHead + "\"id\":\"rep-green-plan\",\"steps\":[" + OpenStep + ","
        + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"premise\":\"p1\"},"
        + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.OrderTotal\",\"expect\":{\"num\":12480,\"tol\":0}}]}";

    // A value miss at s2 (the fixture shows Open): verified-mismatch in two attempts.
    private const string MissPlan = PlanHead + "\"id\":\"rep-miss-plan\",\"steps\":[" + OpenStep + ","
        + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"On Hold\"},\"premise\":\"p1\"}]}";

    // A shot after s2 and one at the end.
    private const string TwoShots = "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\"},"
        + "{\"id\":\"e2\",\"after\":\"end\",\"addr\":\"Order.OrderTotal\"}]";

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    // ---- evidence (2.9) ----

    // A value miss with two shots: a shot after s2 whatever its status, one at the end, in both attempts: four pictures
    // at checks/results/<verdict name>/<id>-<n>.png, 0600 in a 0700 folder, PNG bytes, sha256 and bytes in the verdict
    // file those of the file; stdout ends with one evidence line per evidence of the last attempt.
    [Fact]
    public async Task Evidence_AfterAMissAndAtTheEnd_KeepsOnePicturePerAttemptAsync()
    {
        (int code, string[] lines, _) = Run(Check("rep-miss", MissPlan, TwoShots));

        Assert.Equal(1, code);
        Assert.Matches(@"^check rep-miss: verified-mismatch s2 value attempts=2 next=human verdict \S+$", lines[0]);
        string verdictPath = VerdictPathOf(lines[0]);
        string folder = Path.Combine(Results, Path.GetFileNameWithoutExtension(verdictPath));
        using JsonDocument verdict = await ReadJsonAsync(verdictPath);
        JsonElement[] shots = [.. verdict.RootElement.GetProperty("evidence").EnumerateArray()];
        Assert.Equal(
            ["e1 1", "e1 2", "e2 1", "e2 2"],
            shots.Select(shot => Text(shot, "id") + " " + shot.GetProperty("attempt").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        foreach (JsonElement shot in shots)
        {
            Assert.Equal(JsonValueKind.Null, shot.GetProperty("failed").ValueKind);
            string path = Text(shot, "path")!;
            Assert.Equal(Path.Combine(folder, Text(shot, "id") + "-" + shot.GetProperty("attempt").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png"), path);
            byte[] bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(_png, bytes[..8]);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), Text(shot, "sha256"));
            Assert.Equal(bytes.LongLength, shot.GetProperty("bytes").GetInt64());
            Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(path) is (UnixFileMode.UserRead | UnixFileMode.UserWrite), path);
        }

        Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(folder) is (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), folder);
        Assert.Equal(4, Directory.GetFiles(folder).Length);
        Assert.Matches(@"^evidence e1 \S+[/\\]e1-2\.png tokens=\d+$", lines[^2]);
        Assert.Matches(@"^evidence e2 \S+[/\\]e2-2\.png tokens=\d+$", lines[^1]);
    }

    // A shot whose address misses changes nothing: exit, line 1 and verdict are those of the same check without
    // evidence; the shot is recorded failed miss.
    [Fact]
    public async Task Evidence_AShotThatMisses_ChangesNothingAsync()
    {
        const string missing = "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.NoSuchField\"}]";

        (int plainCode, string[] plain, _) = Run(Check("rep-shot", GreenPlan));
        ForgetFacts();
        (int code, string[] lines, _) = Run(Check("rep-shot", GreenPlan, missing));

        Assert.Equal(plainCode, code);
        Assert.Equal(Unpathed(plain[0]), Unpathed(lines[0]));
        Assert.Equal("evidence e1 failed miss", lines[^1]);
        Assert.Equal(plain.Length + 1, lines.Length);
        using JsonDocument verdict = await ReadJsonAsync(VerdictPathOf(lines[0]));
        using JsonDocument without = await ReadJsonAsync(VerdictPathOf(plain[0]));
        Assert.Equal(Words(without), Words(verdict));
        JsonElement shot = Assert.Single(verdict.RootElement.GetProperty("evidence").EnumerateArray());
        Assert.Equal("miss", Text(shot, "failed"));
    }

    // A second run of the same check keeps the first run's pictures byte for byte; its own go to its own folder.
    [Fact]
    public async Task Evidence_ASecondRun_KeepsTheFirstRunsPicturesAsync()
    {
        (_, string[] first, _) = Run(Check("rep-twice", GreenPlan, TwoShots));
        string firstFolder = Path.Combine(Results, Path.GetFileNameWithoutExtension(VerdictPathOf(first[0])));
        Dictionary<string, byte[]> before = await PicturesAsync(firstFolder);

        (_, string[] second, _) = Run(Check("rep-twice", GreenPlan, TwoShots));

        string secondFolder = Path.Combine(Results, Path.GetFileNameWithoutExtension(VerdictPathOf(second[0])));
        Assert.NotEqual(firstFolder, secondFolder, StringComparer.Ordinal);
        Assert.Equal(2, before.Count);
        Dictionary<string, byte[]> after = await PicturesAsync(firstFolder);
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), after.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.All(before, pair => Assert.Equal(pair.Value, after[pair.Key]));
        Assert.Equal(2, (await PicturesAsync(secondFolder)).Count);
    }

    // ---- report and lint (2.7) ----

    // The report of a run with --lint: the block, then lint clean, exit 0, against the host's own journal; the block within
    // 2,000 characters with the pictures under evidence. Without --site the site lab is not read.
    [Fact]
    public async Task Report_WithLintAfterARun_IsCleanAgainstTheHostsJournalAsync()
    {
        (_, string[] run, _) = Run(Check("rep-clean", GreenPlan, TwoShots));
        using JsonDocument verdict = await ReadJsonAsync(VerdictPathOf(run[0]));

        (int code, string output, string error) = _sandbox.Run("check", "report", "rep-clean", "--site", "lab", "--lint");

        Assert.Equal((0, string.Empty), (code, error));
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("lint clean", lines[^1]);
        Assert.DoesNotContain(lines, line => line.StartsWith("journal-missing", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("lint ", StringComparison.Ordinal) && line is not "lint clean");
        Assert.InRange(output.Length - lines[^1].Length - 1, 1, 2000);
        Assert.Equal(Unpathed(run[0]), lines[0]);
        foreach (JsonElement shot in verdict.RootElement.GetProperty("evidence").EnumerateArray())
        {
            Assert.Contains(lines, line => line.EndsWith(" " + Text(shot, "path") + " tokens=" + shot.GetProperty("tokens").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        (int defaultCode, string defaultOutput, _) = _sandbox.Run("check", "report", "rep-clean");
        Assert.Equal((2, "no verdict for check rep-clean\n"), (defaultCode, defaultOutput));
    }

    // Review 3, new defect 6: UICHECK_STATE_DIR given not in its full form ("//", "/./", a trailing slash). check run
    // stores the paths of its files in full form under the full state directory, and check report --lint with the same
    // setting is lint clean, exit 0.
    [Fact]
    public async Task Report_WithLintAfterARunOnAStateDirectoryNotInFullForm_IsCleanAsync()
    {
        string root = Path.GetDirectoryName(_sandbox.Root) + "//" + Path.GetFileName(_sandbox.Root) + "/./state/";
        Assert.NotEqual(Path.GetFullPath(root), root, StringComparer.Ordinal);
        _sandbox.Variables["UICHECK_STATE_DIR"] = root;

        (_, string[] run, _) = Run(Check("rep-form", GreenPlan, TwoShots));
        (int code, string output, string error) = _sandbox.Run("check", "report", "rep-form", "--site", "lab", "--lint");

        Assert.StartsWith("check rep-form: unverified reason=single-route ", run[0], StringComparison.Ordinal);
        Assert.Equal((0, string.Empty), (code, error));
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("lint clean", lines[^1]);
        Assert.DoesNotContain(lines, line => line.StartsWith("lint ", StringComparison.Ordinal) && line is not "lint clean");
        string verdictPath = VerdictPathOf(run[0]);
        using JsonDocument verdict = await ReadJsonAsync(verdictPath);
        string[] stored =
        [
            verdictPath,
            .. verdict.RootElement.GetProperty("attempts").EnumerateArray().Select(attempt => Text(attempt, "result")!),
            .. verdict.RootElement.GetProperty("evidence").EnumerateArray().Select(shot => Text(shot, "path")!),
        ];
        Assert.Equal(4, stored.Length);
        string state = _sandbox.StateOf("lab") + Path.DirectorySeparatorChar;
        Assert.All(stored, path => Assert.True(
            string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal) && path.StartsWith(state, StringComparison.Ordinal),
            path));
    }

    // A picture changed by one byte: lint sha256-mismatch evidence <path>, findings=1, exit 1.
    [Fact]
    public async Task Lint_APictureChanged_IsItsFindingAsync()
    {
        (_, string[] run, _) = Run(Check("rep-pic", GreenPlan, TwoShots));
        using JsonDocument verdict = await ReadJsonAsync(VerdictPathOf(run[0]));
        string picture = Text(verdict.RootElement.GetProperty("evidence")[0], "path")!;
        byte[] bytes = await File.ReadAllBytesAsync(picture, TestContext.Current.CancellationToken);
        bytes[^1] ^= 0x01;
        await File.WriteAllBytesAsync(picture, bytes, TestContext.Current.CancellationToken);

        (int code, string output, _) = _sandbox.Run("check", "report", "rep-pic", "--site", "lab", "--lint");

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((1, "lint findings=1"), (code, lines[^1]));
        Assert.Contains("lint sha256-mismatch evidence " + picture, lines, StringComparer.Ordinal);
    }

    // A journal line of the host removed: journal-missing s2 attempt=1, no finding, still lint clean and exit 0.
    [Fact]
    public async Task Lint_AJournalLineRemoved_IsJournalMissingAndStillCleanAsync()
    {
        _ = Run(Check("rep-journal", GreenPlan));
        await RemoveLastJournalLineAsync("check-rep-journal-1", "Order.Status");

        (int code, string output, _) = _sandbox.Run("check", "report", "rep-journal", "--site", "lab", "--lint");

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((0, "lint clean"), (code, lines[^1]));
        Assert.Contains("journal-missing s2 attempt=1", lines, StringComparer.Ordinal);
    }

    // Review finding 8: the same check run twice (one session name, one journal file of the host); the second run's
    // journal line of s2 removed while the first run's identical line stays: journal-missing, never satisfied by the
    // earlier line.
    [Fact]
    public async Task Lint_TheSecondRunsLineRemoved_IsNeverSatisfiedByTheFirstRunsLineAsync()
    {
        _ = Run(Check("rep-twice8", GreenPlan));
        _ = Run(Check("rep-twice8", GreenPlan));
        Assert.Equal(2, await JournalCountAsync("check-rep-twice8-1", "Order.Status"));
        await RemoveLastJournalLineAsync("check-rep-twice8-1", "Order.Status");
        Assert.Equal(1, await JournalCountAsync("check-rep-twice8-1", "Order.Status"));

        (int code, string output, _) = _sandbox.Run("check", "report", "rep-twice8", "--site", "lab", "--lint");

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((0, "lint clean"), (code, lines[^1]));
        Assert.Contains("journal-missing s2 attempt=1", lines, StringComparer.Ordinal);
    }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VerdictTail { get; }

    // The signature of a PNG file.
    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private string Results => Path.Combine(_sandbox.StateOf("lab"), "checks", "results");

    private string Journal(string session) => Path.Combine(_sandbox.StateOf("lab"), "journal", session + ".jsonl");

    // A check document of the site lab with the premise p1 around the plan, with more keys (no leading comma).
    private static string Check(string id, string plan, string more = "")
    {
        return "{\"contract\":\"uicheck-check/1\",\"id\":\"" + id + "\",\"claim\":\"the order shows Open\","
            + "\"premises\":[{\"id\":\"p1\",\"text\":\"the fixture seeds Open\",\"basis\":\"data\",\"src\":\"fixture truth\"}],"
            + (more.Length > 0 ? more + "," : string.Empty) + "\"plan\":" + plan + "}";
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    private static (string? Verdict, string? Reason, string? Next) Words(JsonDocument verdict) =>
        (Text(verdict.RootElement, "verdict"), Text(verdict.RootElement, "reason"), Text(verdict.RootElement, "next"));

    private static string Unpathed(string line)
    {
        int at = line.LastIndexOf(" verdict ", StringComparison.Ordinal);
        return at < 0 ? line : line[..at];
    }

    private static async Task<JsonDocument> ReadJsonAsync(string path) =>
        JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));

    // The pictures of a folder by name.
    private static async Task<Dictionary<string, byte[]>> PicturesAsync(string folder)
    {
        Dictionary<string, byte[]> pictures = [with(StringComparer.Ordinal)];
        foreach (string file in Directory.GetFiles(folder, "*.png"))
        {
            pictures[Path.GetFileName(file)] = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        }

        return pictures;
    }

    // Tells whether a journal line is the host's line of a get of an address.
    private static bool IsGetOf(string line, string addr)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement root = document.RootElement;
        return Text(root, "cmd") is "get" && root.GetProperty("args").EnumerateArray().Any(arg => arg.GetString() == addr);
    }

    private async Task<int> JournalCountAsync(string session, string addr)
    {
        string text = await File.ReadAllTextAsync(Journal(session), TestContext.Current.CancellationToken);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line => IsGetOf(line, addr));
    }

    // Removes the last journal line of a get of an address from a session's journal.
    private async Task RemoveLastJournalLineAsync(string session, string addr)
    {
        string text = await File.ReadAllTextAsync(Journal(session), TestContext.Current.CancellationToken);
        List<string> lines = [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
        int index = lines.FindLastIndex(line => IsGetOf(line, addr));
        Assert.True(index >= 0, "no journal line of get " + addr);
        lines.RemoveAt(index);
        await File.WriteAllTextAsync(
            Journal(session), string.Concat(lines.Select(line => line + "\n")), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), TestContext.Current.CancellationToken);
    }

    // The fact index removed (it is evidence only: a run after it sees no earlier verdict, so no flag).
    private void ForgetFacts() => File.Delete(Path.Combine(_sandbox.StateOf("lab"), "checks", "facts.jsonl"));

    // The verdict file line 1 names.
    private string VerdictPathOf(string line)
    {
        Match match = VerdictTail.Match(line);
        Assert.True(match.Success, line);
        string shown = match.Groups["path"].Value;
        return Path.IsPathRooted(shown) ? shown : Path.Combine(Results, shown);
    }

    // One check run of the site lab; nothing goes to stderr. The lines, and the check file.
    private (int Code, string[] Lines, string File) Run(string check)
    {
        string file = Path.Combine(_sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, check);
        (int code, string output, string error) = _sandbox.Run(["check", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries), file);
    }
}
