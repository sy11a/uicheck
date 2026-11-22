using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Uicheck.Core.Check;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckEvidenceKit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// check report --lint on a verdict file that names other files than its run wrote (review 2, finding 4): the paths of
// the verdict file are data. A result is read only under <state>/plans/results and a picture only under
// <state>/checks/results, every file only as a regular file within its cap (64 KB, 8 MB, 64 KB): a file outside, a link,
// a device (/dev/zero; a FIFO reads as 0 bytes the same way, and a test may start no mkfifo here) or a file over its cap
// is the writer's lint line, exit 1, counted in findings=. The lint always returns: the test bounds it by its own wait,
// and a lint that hangs is a red row, never a stuck run.
public sealed class CheckLintTests : IDisposable
{
    // The longest a row may take before xUnit calls it hung, in ms (a clean lint takes milliseconds).
    private const int Bound = 20_000;

    private readonly TempDirectory _state = new();
    private readonly TempDirectory _outside = new();

    public CheckLintTests()
    {
        _ = Directory.CreateDirectory(_state.Path);
        _ = Directory.CreateDirectory(_outside.Path);
    }

    public void Dispose()
    {
        _state.Dispose();
        _outside.Dispose();
    }

    private string CheckFile => Path.Combine(_outside.Path, "check.json");

    // One planted path: its finding line, findings=1, exit 1, and no other finding.
    [Theory(Timeout = Bound)]
    [InlineData("result-outside", "lint outside result ")]
    [InlineData("result-device", "lint outside result ")]
    [InlineData("result-device-link", "lint not-regular result ")]
    [InlineData("result-link", "lint not-regular result ")]
    [InlineData("result-too-big", "lint too-big result ")]
    [InlineData("picture-outside", "lint outside evidence ")]
    [InlineData("picture-device", "lint outside evidence ")]
    [InlineData("picture-link", "lint not-regular evidence ")]
    [InlineData("picture-too-big", "lint too-big evidence ")]
    [InlineData("check-device", "lint not-regular check ")]
    [InlineData("check-link", "lint not-regular check ")]
    [InlineData("check-too-big", "lint too-big check ")]
    // Review 3, finding 4: a path not in its own full form is outside and never opened. <results>/a links to a folder
    // outside, <results>/f is a decoy regular file of the right hash, and the file the kernel reaches through a/../f is a
    // link to /dev/zero (read, it would be too-big, never outside).
    [InlineData("result-link-dotdot", "lint outside result ")]
    [InlineData("picture-link-dotdot", "lint outside evidence ")]
    [InlineData("result-double-slash", "lint outside result ")]
    [InlineData("result-dot", "lint outside result ")]
    [InlineData("picture-double-slash", "lint outside evidence ")]
    [InlineData("picture-dot", "lint outside evidence ")]
    [InlineData("check-double-slash", "lint outside check ")]
    [InlineData("check-dot", "lint outside check ")]
    // The link walk goes up to the state directory itself: <state>/plans being a link is outside.
    [InlineData("result-plans-link", "lint outside result ")]
    public async Task Lint_APlantedPath_IsItsFindingAndTheLintReturnsAsync(string kind, string head)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a device, a FIFO and a link are Unix files here");
        using Ran ran = await RunCheckAsync();
        string path = await PlantAsync(ran, kind);

        CheckOutcome report = await LintAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, report.Exit);
        Assert.Equal("lint findings=1", report.Lines[^1]);
        Assert.Equal([head + PageText.LocalPath(path, 200)], Findings(report), StringComparer.Ordinal);
    }

    // Three planted at once: each its line, findings=3.
    [Fact(Timeout = Bound)]
    public async Task Lint_ThreePlantedPaths_AreCountedAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a device is a Unix file here");
        using Ran ran = await RunCheckAsync();
        string result = await PlantAsync(ran, "result-outside");
        string picture = await PlantAsync(ran, "picture-too-big");
        string check = await PlantAsync(ran, "check-device");

        CheckOutcome report = await LintAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, "lint findings=3"), (report.Exit, report.Lines[^1]));
        Assert.Equal(
            ["lint outside result " + PageText.LocalPath(result, 200), "lint too-big evidence " + PageText.LocalPath(picture, 200), "lint not-regular check " + PageText.LocalPath(check, 200)],
            Findings(report),
            StringComparer.Ordinal);
    }

    // The run as written: lint clean, so every finding above comes from the planted path alone.
    [Fact]
    public async Task Lint_TheRunAsWritten_IsCleanAsync()
    {
        using Ran ran = await RunCheckAsync();

        CheckOutcome report = await LintAsync(TestContext.Current.CancellationToken);

        Assert.Equal((0, "lint clean"), (report.Exit, report.Lines[^1]));
    }

    // Review 3, new defect 6: a state directory given not in its full form ("//", "/./", "/../", a trailing slash). The run
    // stores the paths of its files in full form under the full state directory, and the lint of that run, given the same
    // state directory, is clean.
    [Theory(Timeout = Bound)]
    [InlineData("double-slash")]
    [InlineData("dot")]
    [InlineData("dot-dot")]
    [InlineData("trailing-slash")]
    public async Task Lint_AStateDirectoryNotInFullForm_IsCleanAndThePathsAreFullAsync(string form)
    {
        string parent = Path.GetDirectoryName(_state.Path)!;
        string name = Path.GetFileName(_state.Path);
        string state = form switch
        {
            "double-slash" => parent + "//" + name,
            "dot" => parent + "/./" + name,
            "dot-dot" => _state.Path + "/../" + name,
            _ => _state.Path + "/",
        };
        Assert.NotEqual(_state.Path, state, StringComparer.Ordinal);

        using Ran ran = await RunCheckAsync(state);
        CheckOutcome report = await LintAsync(state, TestContext.Current.CancellationToken);

        Assert.Equal((0, "lint clean"), (report.Exit, report.Lines[^1]));
        JsonElement root = ran.Verdict.RootElement;
        string[] stored =
        [
            ran.VerdictPath,
            .. root.GetProperty("attempts").EnumerateArray().Select(attempt => TextOf(attempt, "result")!),
            .. root.GetProperty("evidence").EnumerateArray().Select(shot => TextOf(shot, "path")!),
        ];
        Assert.Equal(3, stored.Length);
        Assert.All(stored, path => Assert.True(
            string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal) && path.StartsWith(_state.Path + "/", StringComparison.Ordinal),
            path));
    }

    // The finding lines of the lint, without its last line.
    private static string[] Findings(CheckOutcome report) =>
        [.. report.Lines.Where(line => line.StartsWith("lint ", StringComparison.Ordinal)).SkipLast(1)];

    // The check of these rows, run from its check file in a state directory (the test's own when none is given): two
    // judged reads and a shot whose picture is in the session's out folder.
    private async Task<Ran> RunCheckAsync(string? state = null)
    {
        string json = Doc(Evidence(Ev("e1")) + "," + Limits(1, 1), PlanOf(GreenSteps + "," + Get("s3", "Order.Total", "1")));
        await File.WriteAllTextAsync(CheckFile, json, TestContext.Current.CancellationToken);
        CheckHosts hosts = Green().On(Total, "p\"1\"").On("shot Order.Status", ShotLine(Picture(OutOf(_state.Path), "a.png", 1)));
        Ran ran = await RunAsync(CompiledAt(json, PlanKit.Now, file: CheckFile), state ?? _state.Path, hosts);
        Assert.Equal(CheckFile, TextOf(ran.Verdict.RootElement, "checkFile"));
        return ran;
    }

    // Writes the planted file of a kind and names it in the verdict file (with its own SHA-256 where it can be hashed, so
    // only its place, its type or its size can make the finding); the path named.
    private async Task<string> PlantAsync(Ran ran, string kind)
    {
        JsonObject root = JsonNode.Parse(await File.ReadAllBytesAsync(ran.VerdictPath, TestContext.Current.CancellationToken))!.AsObject();
        JsonObject attempt = root["attempts"]![0]!.AsObject();
        JsonObject shot = root["evidence"]![0]!.AsObject();
        string result = (string)attempt["result"]!;
        string picture = (string)shot["path"]!;
        string results = Path.GetDirectoryName(result)!;
        string pictures = Path.GetDirectoryName(picture)!;
        (string path, string key, JsonObject owner, string hashKey) = kind switch
        {
            "result-outside" => (Copy(result, Path.Combine(_outside.Path, "result.json")), "result", attempt, "resultSha256"),
            "result-device" => ("/dev/zero", "result", attempt, "resultSha256"),
            "result-device-link" => (Link(Path.Combine(results, "zero.json"), "/dev/zero"), "result", attempt, "resultSha256"),
            "result-link" => (Link(Path.Combine(results, "link.json"), result), "result", attempt, "resultSha256"),
            "result-too-big" => (Big(Path.Combine(results, "big.json"), PlanContract.MaxResultBytes + 1), "result", attempt, "resultSha256"),
            "picture-outside" => (Copy(picture, Path.Combine(_outside.Path, "a.png")), "path", shot, "sha256"),
            "picture-device" => ("/dev/zero", "path", shot, "sha256"),
            "picture-link" => (Link(Path.Combine(pictures, "link.png"), picture), "path", shot, "sha256"),
            "picture-too-big" => (Big(Path.Combine(pictures, "big.png"), CheckContract.MaxEvidenceBytes + 1), "path", shot, "sha256"),
            "check-device" => ("/dev/zero", "checkFile", root, "checkSha256"),
            "check-link" => (Link(Path.Combine(_outside.Path, "link.json"), CheckFile), "checkFile", root, "checkSha256"),
            "result-link-dotdot" => (LinkDotDot(result, "decoy.json"), "result", attempt, "resultSha256"),
            "picture-link-dotdot" => (LinkDotDot(picture, "decoy.png"), "path", shot, "sha256"),
            "result-double-slash" => (results + "//" + Path.GetFileName(result), "result", attempt, "resultSha256"),
            "result-dot" => (results + "/./" + Path.GetFileName(result), "result", attempt, "resultSha256"),
            "picture-double-slash" => (pictures + "//" + Path.GetFileName(picture), "path", shot, "sha256"),
            "picture-dot" => (pictures + "/./" + Path.GetFileName(picture), "path", shot, "sha256"),
            "check-double-slash" => (_outside.Path + "//" + Path.GetFileName(CheckFile), "checkFile", root, "checkSha256"),
            "check-dot" => (_outside.Path + "/./" + Path.GetFileName(CheckFile), "checkFile", root, "checkSha256"),
            "result-plans-link" => (PlansLinked(result), "result", attempt, "resultSha256"),
            _ => (Big(Path.Combine(_outside.Path, "big.json"), CheckContract.MaxCheckBytes + 1), "checkFile", root, "checkSha256"),
        };
        owner[key] = path;

        // The hash is that of the file the text names (for a/../f the decoy f, never what the kernel reaches).
        string named = Path.GetFullPath(path);
        if (File.Exists(named) && !kind.Contains("device", StringComparison.Ordinal))
        {
            owner[hashKey] = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(named, TestContext.Current.CancellationToken)));
        }

        await File.WriteAllBytesAsync(ran.VerdictPath, Encoding.UTF8.GetBytes(root.ToJsonString()), TestContext.Current.CancellationToken);
        return path;
    }

    // check report --lint of c1, bounded by the row's own Timeout.
    // A lint that never returns fails the row by its Timeout: the lint runs off the test's thread, so the wait of the row
    // is never held by it.
    private async Task<CheckOutcome> LintAsync(CancellationToken cancellationToken)
    {
        CheckOutcome report = await LintAsync(_state.Path, cancellationToken);
        return report;
    }

    private static async Task<CheckOutcome> LintAsync(string state, CancellationToken cancellationToken)
    {
        CheckOutcome report = await Task.Run(() => CheckReport.Run(state, "c1", lint: true), cancellationToken).WaitAsync(cancellationToken);
        return report;
    }

    private static string Copy(string from, string to)
    {
        File.Copy(from, to);
        return to;
    }

    private static string Link(string path, string target)
    {
        _ = File.CreateSymbolicLink(path, target);
        return path;
    }

    // <folder of file>/a/../<name>: a is a link to a folder outside, <folder>/<name> a decoy regular file (a copy of the
    // file), and <outside>/<name>, which the kernel reaches through the link, a link to /dev/zero.
    private string LinkDotDot(string file, string name)
    {
        string folder = Path.GetDirectoryName(file)!;
        File.Copy(file, Path.Combine(folder, name));
        string away = Directory.CreateDirectory(Path.Combine(_outside.Path, "away")).FullName;
        _ = Directory.CreateSymbolicLink(Path.Combine(folder, "a"), away);
        _ = File.CreateSymbolicLink(Path.Combine(_outside.Path, name), "/dev/zero");
        return folder + "/a/../" + name;
    }

    // <state>/plans moved outside and made a link to where it went; the result's path is unchanged.
    private string PlansLinked(string result)
    {
        string plans = Path.Combine(_state.Path, "plans");
        string moved = Path.Combine(_outside.Path, "plans");
        Directory.Move(plans, moved);
        _ = Directory.CreateSymbolicLink(plans, moved);
        Assert.True(File.Exists(result), result);
        return result;
    }

    // A file of a length, its bytes zero (sparse: nothing is written).
    private static string Big(string path, long length)
    {
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write);
        stream.SetLength(length);
        return path;
    }
}
