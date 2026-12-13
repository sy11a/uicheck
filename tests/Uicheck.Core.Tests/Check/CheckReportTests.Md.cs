using System.Text;
using Uicheck.Core.Check;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckEvidenceKit;

namespace Uicheck.Core.Tests.Check;

// check report --md: the text form is the same with and without it, the md is the whole model with the pictures beside it
// under shots/, the plan of the check mirrored as a record, and the files with their hashes.
public sealed partial class CheckReportTests
{
    private string MdPath => Path.Combine(_shots.Path, "md", "report.md");

    private string CheckFile => Path.Combine(_shots.Path, "files", "c1.json");

    private async Task<Ran> RunWithCheckFileAsync()
    {
        _ = Directory.CreateDirectory(Path.Combine(_shots.Path, "md"));
        Ran ran = await RunCheckFileAsync(CheckFile);
        return ran;
    }

    private static string[] LinesOf(string md) => md.Split('\n');

    // The lines of an outcome without the last one.
    private static string[] WithoutLast(IReadOnlyList<string> lines) => [.. lines.Take(lines.Count - 1)];

    // ---- the text form and the exit codes ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Md_TheTextFormIsByteIdenticalWithAndWithoutTheOption_AndTheMdLineGoesLastAsync(bool lint)
    {
        using Ran ran = await RunWithCheckFileAsync();
        CheckOutcome plain = CheckReport.Run(_state.Path, "c1", lint);

        CheckOutcome withMd = CheckReport.Run(_state.Path, "c1", lint, MdPath);

        Assert.Equal(plain.Exit, withMd.Exit);
        Assert.Equal(0, withMd.Exit);
        Assert.Equal(plain.Lines, WithoutLast(withMd.Lines));
        Assert.Equal("md " + MdPath + " shots=1", withMd.Lines[^1]);
        Assert.Equal(plain.VerdictPath, withMd.VerdictPath);
        Assert.True(File.Exists(MdPath));
        Assert.True(!lint || withMd.Lines[^2] is "lint clean");
    }

    [Fact]
    public async Task Md_TheLintOverTheCopiedFilesStaysCleanAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        string picture = TextOf(EvidenceOf(ran)[0], "path")!;

        CheckOutcome withMd = CheckReport.Run(_state.Path, "c1", lint: true, MdPath);

        Assert.Equal(0, withMd.Exit);
        Assert.DoesNotContain(withMd.Lines, line => line.StartsWith("lint ", StringComparison.Ordinal) && line is not "lint clean");
        string copy = Path.Combine(_shots.Path, "md", "shots", Path.GetFileName(picture));
        Assert.Equal(await File.ReadAllBytesAsync(picture, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(copy, TestContext.Current.CancellationToken));
        Assert.Equal(Sha256Of(picture), Sha256Of(copy));
    }

    [Fact]
    public async Task Md_WithFindingsOfTheLint_KeepsExitOneAndStillWritesTheMdAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        await ChangeAsync(TextOf(EvidenceOf(ran)[0], "path")!, removed: false);
        CheckOutcome plain = CheckReport.Run(_state.Path, "c1", lint: true);

        CheckOutcome withMd = CheckReport.Run(_state.Path, "c1", lint: true, MdPath);

        Assert.Equal((1, 1), (plain.Exit, withMd.Exit));
        Assert.Equal(plain.Lines, WithoutLast(withMd.Lines));
        Assert.True(File.Exists(MdPath));
    }

    // ---- the skeleton ----

    [Fact]
    public async Task Md_Skeleton_IsTheHeadTheSectionsTheEmbedTheReproduceAndTheFilesAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);
        string[] lines = LinesOf(await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));
        string picture = TextOf(EvidenceOf(ran)[0], "path")!;
        string name = Path.GetFileName(picture);

        Assert.Equal("# " + report.Lines[0], lines[0]);
        string[] headings = [.. lines.Where(line => line.StartsWith("## ", StringComparison.Ordinal))];
        Assert.Equal(
            ["claim:", "premises:", "predicted vs seen:", "how verified:", "attempts:", "evidence:", "unknown:", "paths:", "reproduce:", "files:"],
            headings.Select(heading => heading[3..].StartsWith("claim: ", StringComparison.Ordinal) ? "claim:" : heading[3..]),
            StringComparer.Ordinal);
        Assert.StartsWith("## claim: ", headings[0], StringComparison.Ordinal);

        // The embed stands right under its item of the evidence, with the relative link to the copy.
        int embed = Array.IndexOf(lines, "  ![" + Path.GetFileNameWithoutExtension(name) + "](shots/" + name + ")");
        Assert.True(embed > 0, string.Join('\n', lines));
        Assert.StartsWith("- ", lines[embed - 1], StringComparison.Ordinal);
        Assert.Contains(picture, lines[embed - 1], StringComparison.Ordinal);
        Assert.Contains("- s1 open SO301000", lines, StringComparer.Ordinal);
        Assert.Contains("- s2 get Order.Status expect=value=\"Open\"", lines, StringComparer.Ordinal);
        Assert.DoesNotContain(lines, line => line.StartsWith("  - ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("reproduce: the check has no plan file", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Md_TheFilesSection_NamesTheVerdictTheCheckAndEveryResultWithTheirHashesAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        _ = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);
        string[] lines = LinesOf(await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));
        string[] files = [.. lines.SkipWhile(line => line is not "## files:").Skip(2).TakeWhile(line => line.Length > 0)];

        Assert.Contains("- verdict " + ran.VerdictPath + " sha256=" + Sha256Of(ran.VerdictPath), files, StringComparer.Ordinal);
        Assert.Contains("- check " + CheckFile + " sha256=" + TextOf(ran.Verdict.RootElement, "checkSha256"), files, StringComparer.Ordinal);
        JsonElementAttempt[] attempts = [.. AttemptsOf(ran).Select(attempt => new JsonElementAttempt(TextOf(attempt, "result"), TextOf(attempt, "resultSha256")))];
        Assert.NotEmpty(attempts);
        foreach (JsonElementAttempt attempt in attempts)
        {
            Assert.Contains(files, line => line.StartsWith("- result a", StringComparison.Ordinal)
                && line.Contains(attempt.Path!, StringComparison.Ordinal)
                && line.EndsWith(" sha256=" + attempt.Sha, StringComparison.Ordinal));
        }

        Assert.Equal(2 + attempts.Length, files.Length);
    }

    private readonly record struct JsonElementAttempt(string? Path, string? Sha);

    // ---- the model whole ----

    [Fact]
    public async Task Md_OverTheCapOfTheText_HoldsEveryItemWholeAndNoCutMarkerAsync()
    {
        (string json, CheckHosts hosts) = Big(steps: 20, premises: 16, routes: 8, evidence: 8);
        using Ran ran = await RunAsync(json, _state.Path, hosts);
        _ = Directory.CreateDirectory(Path.Combine(_shots.Path, "md"));

        CheckOutcome text = CheckReport.Run(_state.Path, "c1", lint: false);
        CheckOutcome withMd = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        Assert.Contains(text.Lines, line => line.Contains("(+", StringComparison.Ordinal));
        Assert.Equal(text.Lines, WithoutLast(withMd.Lines));
        string md = await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("cut)", md, StringComparison.Ordinal);
        string[] lines = LinesOf(md);
        Assert.Equal(8, lines.Count(line => line.StartsWith("  ![", StringComparison.Ordinal)));
        Assert.Equal(16, lines.Count(line => line.StartsWith("- p", StringComparison.Ordinal) && line.Contains(new string('t', 200), StringComparison.Ordinal)));
        Assert.Equal(8, Directory.GetFiles(Path.Combine(_shots.Path, "md", "shots")).Length);
        Assert.Equal("md " + MdPath + " shots=8", withMd.Lines[^1]);
    }

    // ---- reproduce ----

    [Fact]
    public async Task Md_AVerdictWithoutAPlanFileLink_SaysTheCheckHasNoPlanFileAndWritesTheMdAsync()
    {
        using Ran ran = await RunAsync(LintCheck(), _state.Path, LintHosts());
        _ = Directory.CreateDirectory(Path.Combine(_shots.Path, "md"));
        Assert.Null(TextOf(ran.Verdict.RootElement, "checkFile"));

        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        Assert.Equal(0, report.Exit);
        string[] lines = LinesOf(await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));
        Assert.Contains("reproduce: the check has no plan file", lines, StringComparer.Ordinal);
        Assert.DoesNotContain("## reproduce:", lines, StringComparer.Ordinal);
        Assert.True(Array.IndexOf(lines, "reproduce: the check has no plan file") < Array.IndexOf(lines, "## files:"));
        Assert.Contains("- check -", lines, StringComparer.Ordinal);
    }

    public static TheoryData<string> BrokenCheckFiles { get; } =
    [
        "missing",
        "not json at all {",
        "{\"contract\":\"uicheck-check/1\"}",
        "{\"plan\":{\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"},{\"cmd\":\"get\",\"addr\":\"Order.Status\"}]}}",
        "{\"plan\":{\"steps\":[{\"id\":\"s1\",\"cmd\":7}]}}",
        "{\"plan\":{\"steps\":[]}}",
        "directory",
    ];

    // A check file that is gone, unreadable, or holds a step the record cannot mirror: the one line, never an exception, the
    // md still written and the exit unchanged.
    [Theory]
    [MemberData(nameof(BrokenCheckFiles))]
    public async Task Md_ACheckFileThatCannotBeMirrored_SaysTheCheckHasNoPlanFileAsync(string content)
    {
        using Ran ran = await RunWithCheckFileAsync();
        CheckOutcome plain = CheckReport.Run(_state.Path, "c1", lint: false);
        File.Delete(CheckFile);
        if (content is "directory")
        {
            _ = Directory.CreateDirectory(CheckFile);
        }
        else if (content is not "missing")
        {
            await File.WriteAllTextAsync(CheckFile, content, TestContext.Current.CancellationToken);
        }

        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        Assert.Equal(plain.Exit, report.Exit);
        Assert.Equal(plain.Lines, WithoutLast(report.Lines));
        string[] lines = LinesOf(await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));
        Assert.Contains("reproduce: the check has no plan file", lines, StringComparer.Ordinal);
        Assert.DoesNotContain("## reproduce:", lines, StringComparer.Ordinal);
        Assert.Contains("## files:", lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Md_TheReproduceMirrorsEveryPhaseInRunOrderWithExpectPairsAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        const string plan = "{\"plan\":{"
            + "\"pre\":[{\"id\":\"p1\",\"cmd\":\"mark\"}],"
            + "\"steps\":[{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"/hello\"},"
            + "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Total\",\"expect\":{\"num\":12480,\"tol\":0,\"value\":\"Open\",\"flag\":true}}],"
            + "\"evidence\":[{\"id\":\"e1\",\"cmd\":\"shot\",\"addr\":\"Order.Status\"}],"
            + "\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"Reset\"}]}}";
        await File.WriteAllTextAsync(CheckFile, plan, TestContext.Current.CancellationToken);

        _ = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        string[] lines = LinesOf(await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));
        string[] reproduce = [.. lines.SkipWhile(line => line is not "## reproduce:").Skip(2).TakeWhile(line => line.Length > 0)];
        Assert.Equal(5, reproduce.Length);
        Assert.Equal("- [pre] p1 mark", reproduce[0]);
        Assert.Equal("- s1 open /hello", reproduce[1]);
        Assert.StartsWith("- s2 get Order.Total expect=", reproduce[2], StringComparison.Ordinal);
        Assert.Contains("num=12480", reproduce[2], StringComparison.Ordinal);
        Assert.Contains("value=\"Open\"", reproduce[2], StringComparison.Ordinal);
        Assert.DoesNotContain("flag", reproduce[2], StringComparison.Ordinal);
        Assert.Equal("- [evidence] e1 shot Order.Status", reproduce[3]);
        Assert.Equal("- [cleanup] c1 act Reset", reproduce[4]);
    }

    // ---- the copied pictures ----

    [Fact]
    public async Task Md_APictureThatIsGone_IsNotCopiedButStillEmbeddedAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        string picture = TextOf(EvidenceOf(ran)[0], "path")!;
        File.Delete(picture);

        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        Assert.Equal(0, report.Exit);
        Assert.Equal("md " + MdPath + " shots=0", report.Lines[^1]);
        string md = await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken);
        Assert.Contains("](shots/" + Path.GetFileName(picture) + ")", md, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_shots.Path, "md", "shots", Path.GetFileName(picture))));
    }

    [Fact]
    public async Task Md_TheShotsDirectoryIsOwnerOnlyAndASecondReportIsTheSameAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        _ = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);
        string first = await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken);

        CheckOutcome again = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        Assert.Equal(first, await File.ReadAllTextAsync(MdPath, TestContext.Current.CancellationToken));

        // A copy that is already there is kept and not counted again.
        Assert.Equal("md " + MdPath + " shots=0", again.Lines[^1]);
    }

    [Fact]
    public async Task Md_TheShotsDirectory_IsOwnerOnlyAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();

        _ = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);

        // The mode of a directory is the Unix one: nothing to pin on Windows.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.Combine(_shots.Path, "md", "shots")));
    }

    // ---- the refusals ----

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public async Task Md_ABadPath_IsRefusedUpFrontWithExitTwoAsync(string path)
    {
        using Ran ran = await RunWithCheckFileAsync();

        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: true, path);

        Assert.Equal(2, report.Exit);
        Assert.Equal(["bad md path"], report.Lines);
        Assert.Null(report.VerdictPath);
    }

    [Fact]
    public void Md_NoVerdictOrABadId_KeepsItsLineAndWritesNoMd()
    {
        _ = Directory.CreateDirectory(Path.Combine(_shots.Path, "md"));

        CheckOutcome none = CheckReport.Run(_state.Path, "c1", lint: false, MdPath);
        CheckOutcome bad = CheckReport.Run(_state.Path, "Bad_Id", lint: false, MdPath);

        Assert.Equal((2, 2), (none.Exit, bad.Exit));
        Assert.Equal(["no verdict for check c1"], none.Lines);
        Assert.Equal(["check report takes a check id of 1-48 of [a-z0-9-]"], bad.Lines);
        Assert.False(File.Exists(MdPath));
    }

    [Fact]
    public async Task Md_AFileThatCannotBeWritten_IsMdNotWrittenWithExitTwoOverTheFindingsAsync()
    {
        using Ran ran = await RunWithCheckFileAsync();
        await ChangeAsync(TextOf(EvidenceOf(ran)[0], "path")!, removed: false);

        // A directory stands where the file would go: the rename cannot replace it.
        string target = Path.Combine(_shots.Path, "md", "taken");
        _ = Directory.CreateDirectory(target);

        CheckOutcome report = CheckReport.Run(_state.Path, "c1", lint: true, target);

        Assert.Equal(2, report.Exit);
        Assert.StartsWith("md not written: ", report.Lines[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(report.Lines, line => line.StartsWith("md /", StringComparison.Ordinal));
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFiles(Path.Combine(_shots.Path, "md"), ".*.tmp"));
    }

    // ---- Render: the pure part ----

    [Fact]
    public void Render_PairsEveryPictureWithItsEvidenceItemByIndex_AndShowsNoHashWhereTheVerdictNamesNone()
    {
        CheckReportModel model = new(
            "check c1: unverified reason=single-route attempts=1 next=human",
            [
                new CheckReportModel.Section("claim: \"it\"", []),
                new CheckReportModel.Section("evidence:", ["  e1 a1 after s2 /state/a.png tokens=1", "  e2 a1 after s3 failed miss", "  e3 a1 after end /state/c.png tokens=2"]),
                new CheckReportModel.Section("unknown:", ["  one thing"]),
            ],
            ["/state/results/a.png", null, "/state/results/c.png"]);
        CheckReportMarkdown.Files files = new(
            "/state/v.json", "aa", CheckFile: null, CheckSha256: null, [new CheckReportMarkdown.Files.Result(Attempt: 1, Path: "/state/r.json", Sha256: "bb"), new CheckReportMarkdown.Files.Result(Attempt: 2, Path: null, Sha256: null)]);

        string md = CheckReportMarkdown.Render(model, reproduce: null, files);

        Assert.Equal(
            "# check c1: unverified reason=single-route attempts=1 next=human\n\n"
            + "## claim: \"it\"\n\n\n"
            + "## evidence:\n\n"
            + "- e1 a1 after s2 /state/a.png tokens=1\n  ![a](shots/a.png)\n"
            + "- e2 a1 after s3 failed miss\n"
            + "- e3 a1 after end /state/c.png tokens=2\n  ![c](shots/c.png)\n\n"
            + "## unknown:\n\n- one thing\n\n"
            + "reproduce: the check has no plan file\n\n"
            + "## files:\n\n- verdict /state/v.json sha256=aa\n- check -\n- result a1 /state/r.json sha256=bb\n- result a2 -\n",
            md);
    }

    [Fact]
    public void Render_WithReproduceLines_PutsThemUnderTheHeadingAndOmitsTheOneLiner()
    {
        CheckReportModel model = new(Head: "head", Sections: [], Pictures: []);
        CheckReportMarkdown.Files files = new(Verdict: "/v.json", VerdictSha256: "aa", CheckFile: "/c.json", CheckSha256: "cc", Results: []);

        string md = CheckReportMarkdown.Render(model, ["s1 open /x", "[cleanup] c1 act Y"], files);

        Assert.Equal(
            "# head\n\n## reproduce:\n\n- s1 open /x\n- [cleanup] c1 act Y\n\n## files:\n\n- verdict /v.json sha256=aa\n- check /c.json sha256=cc\n",
            md);
    }

    [Fact]
    public void CopyShots_CopiesThePicturesOfTheResultsAndSkipsAnythingElse()
    {
        string results = Path.Combine(_state.Path, "checks", "results", "run");
        string inside = Picture(results, "in.png", 3);
        string outside = Picture(Path.Combine(_shots.Path, "elsewhere"), "out.png", 4);
        CheckReportModel model = new("h", [], [inside, null, outside, Path.Combine(results, "missing.png")]);
        string target = Path.Combine(_shots.Path, "md", "shots");

        int copied = CheckReportMarkdown.CopyShots(model, _state.Path, target);

        Assert.Equal(1, copied);
        Assert.Equal(["in.png"], Directory.GetFiles(target).Select(file => Path.GetFileName(file)), StringComparer.Ordinal);
    }

    [Fact]
    public void Write_ReplacesWhatStandsThereAndLeavesNoTemporaryFile()
    {
        _ = Directory.CreateDirectory(Path.Combine(_shots.Path, "md"));
        File.WriteAllText(MdPath, "old");

        string? failure = CheckReportMarkdown.Write(MdPath, "new é\n");

        Assert.Null(failure);
        Assert.Equal(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes("new é\n"), File.ReadAllBytes(MdPath));
        Assert.Equal([MdPath], Directory.GetFileSystemEntries(Path.Combine(_shots.Path, "md")));
    }
}
