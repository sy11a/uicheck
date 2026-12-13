using Xunit;

namespace Uicheck.Cli.Tests;

// The evidence items and `uicheck check report` through the entry point, with no site behind it: a refused evidence
// item is exit 2 with its one line and runs nothing; check report's fixed lines and exit codes, and --site naming the
// state directory it reads.
[Collection("console")]
public sealed class CheckReportCommandTests
{
    private const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string Read = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";

    // A verdict file of the check c1 of the site lab, written by hand (the report reads it as data).
    private const string Verdict = "{\"contract\":\"uicheck-verdict/1\",\"check\":\"c1\",\"verdict\":\"unverified\",\"reason\":\"single-route\","
        + "\"next\":\"human\",\"flags\":[],\"premises\":[],\"steps\":[],\"routes\":[],\"attempts\":[],\"evidence\":[]}";

    private const string VerdictName = "c1-20260101-120000000-abc123.json";

    [Theory]
    [InlineData("\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\",\"note\":1}]", "check refused: evidence 1: unknown key note")]
    [InlineData("\"evidence\":[{\"id\":\"e1\",\"after\":\"s9\",\"addr\":\"Order.Status\"}]", "check refused: evidence e1: after s9 names no main step")]
    [InlineData("\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\"},{\"id\":\"e1\",\"after\":\"end\",\"addr\":\"Order.Status\"}]", "check refused: evidence e1 is there twice")]
    [InlineData("\"evidence\":{}", "check refused: evidence is not an array")]
    public void CheckRun_ARefusedEvidenceItem_IsExitTwoWithItsLineAndRunsNothing(string evidence, string line)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("check", "run", Write(sandbox, Doc(evidence)));

        Assert.Equal((2, line + "\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // At most 8 items: nine are refused.
    [Fact]
    public void CheckRun_NineEvidenceItems_AreRefused()
    {
        using CliSandbox sandbox = new();
        string items = string.Join(',', Enumerable.Range(1, 9).Select(n => "{\"id\":\"e" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\",\"after\":\"end\",\"addr\":\"Order.Status\"}"));

        (int code, string output, _) = sandbox.Run("check", "run", Write(sandbox, Doc("\"evidence\":[" + items + "]")));

        Assert.Equal((2, "check refused: evidence takes at most 8 items\n"), (code, output));
    }

    [Fact]
    public void CheckReport_WithoutAnId_IsAUsageError()
    {
        using CliSandbox sandbox = new();

        (int code, _, _) = sandbox.Run("check", "report");

        Assert.Equal(2, code);
    }

    [Theory]
    [InlineData("Bad_Id")]
    [InlineData("../c1")]
    [InlineData("c-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void CheckReport_ABadId_IsItsLineExitTwo(string id)
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");

        (int code, string output, string error) = sandbox.Run("check", "report", id, "--site", "lab", "--lint");

        Assert.Equal((2, "check report takes a check id of 1-48 of [a-z0-9-]\n", string.Empty), (code, output, error));
    }

    [Fact]
    public void CheckReport_NoVerdict_IsTheFixedLineExitTwo()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");

        (int code, string output, string error) = sandbox.Run("check", "report", "c1", "--site", "lab");

        Assert.Equal((2, "no verdict for check c1\n", string.Empty), (code, output, error));
    }

    // --site names the state directory read: the verdict of lab is found with --site lab, not without it.
    [Fact]
    public void CheckReport_Site_NamesTheStateDirectoryRead()
    {
        using CliSandbox sandbox = new();
        WriteVerdict(sandbox, Verdict);
        sandbox.MakeStateDirectory();

        (int code, string output, _) = sandbox.Run("check", "report", "c1", "--site", "lab");
        (int otherCode, string other, _) = sandbox.Run("check", "report", "c1");

        Assert.Equal(0, code);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("check c1: unverified reason=single-route attempts=0 next=human", lines[0]);
        Assert.Contains("  verdict " + Path.Combine(sandbox.StateOf("lab"), "checks", "results", VerdictName), lines, StringComparer.Ordinal);
        Assert.InRange(output.Length, 1, 2000);
        Assert.Equal((2, "no verdict for check c1\n"), (otherCode, other));
    }

    // --md adds one last line to the text report and changes nothing before it; the md holds the verdict line as its title.
    [Fact]
    public void CheckReport_Md_AddsTheMdLineAndKeepsTheTextFormAndTheExitCode()
    {
        using CliSandbox sandbox = new();
        WriteVerdict(sandbox, Verdict);
        sandbox.MakeStateDirectory();
        string md = Path.Combine(sandbox.Root, "report.md");

        (int plainCode, string plain, _) = sandbox.Run("check", "report", "c1", "--site", "lab");
        (int code, string output, string error) = sandbox.Run("check", "report", "c1", "--site", "lab", "--md", md);

        Assert.Equal((0, 0, string.Empty), (plainCode, code, error));
        Assert.Equal(plain + "md " + md + " shots=0\n", output);
        string text = File.ReadAllText(md);
        Assert.StartsWith("# check c1: unverified reason=single-route attempts=0 next=human\n\n", text, StringComparison.Ordinal);
        Assert.Contains("reproduce: the check has no plan file\n", text, StringComparison.Ordinal);
        Assert.Contains("## files:\n\n- verdict ", text, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.Combine(sandbox.Root, "shots")));
    }

    [Theory]
    [InlineData("c1")]
    [InlineData("Bad_Id")]
    public void CheckReport_MdWithABadPathOrNothingToReport_KeepsItsRefusalAndWritesNoFile(string id)
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");
        string md = Path.Combine(sandbox.Root, "report.md");

        (int code, string output, _) = sandbox.Run("check", "report", id, "--site", "lab", "--md", md);
        (int badCode, string bad, _) = sandbox.Run("check", "report", id, "--site", "lab", "--md", string.Empty);

        Assert.Equal(2, code);
        Assert.Equal(id is "c1" ? "no verdict for check c1\n" : "check report takes a check id of 1-48 of [a-z0-9-]\n", output);
        Assert.Equal((2, "bad md path\n"), (badCode, bad));
        Assert.False(File.Exists(md));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"contract\":\"uicheck-verdict/2\"}")]
    public void CheckReport_AnUnreadableVerdict_IsItsLineExitOne(string content)
    {
        using CliSandbox sandbox = new();
        WriteVerdict(sandbox, content);

        (int code, string output, string error) = sandbox.Run("check", "report", "c1", "--site", "lab", "--lint");

        Assert.Equal((1, "verdict not readable: " + VerdictName + "\n", string.Empty), (code, output, error));
    }

    private static void WriteVerdict(CliSandbox sandbox, string content)
    {
        sandbox.MakeStateDirectory("lab");
        string results = Path.Combine(sandbox.StateOf("lab"), "checks", "results");
        _ = Directory.CreateDirectory(results);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.Combine(sandbox.StateOf("lab"), "checks"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(results, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.WriteAllText(Path.Combine(results, VerdictName), content);
    }

    private static string Doc(string more)
    {
        return "{\"contract\":\"uicheck-check/1\",\"id\":\"c1\",\"claim\":\"a claim\"," + more
            + ",\"plan\":{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"steps\":[" + Open + "," + Read + "]}}";
    }

    private static string Write(CliSandbox sandbox, string json)
    {
        string file = Path.Combine(sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, json);
        return file;
    }
}
