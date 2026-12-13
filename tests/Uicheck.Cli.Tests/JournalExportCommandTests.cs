using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck journal export` through the entry point with no host behind it: the export reads a journal file and writes files,
// so no host is needed; the refusals of its words come before any file is read or written.
[Collection("console")]
public sealed class JournalExportCommandTests
{
    private const string Open =
        "{\"t\":\"2026-01-01T00:00:00.000Z\",\"cmd\":\"open\",\"args\":[\"SO301000\"],\"addr\":null,\"locator\":null,\"answer\":\"opened\",\"code\":0,\"mark\":0}";

    private const string Get =
        "{\"t\":\"2026-01-01T00:00:00.000Z\",\"cmd\":\"get\",\"args\":[\"Order.Status\"],\"addr\":null,\"locator\":null,\"answer\":\"p\\\"Open\\\"\",\"code\":0,\"mark\":0}";

    private static string WriteJournal(CliSandbox sandbox, string session = "default")
    {
        sandbox.MakeStateDirectory("lab");
        string journal = Path.Combine(sandbox.StateOf("lab"), "journal");
        _ = Directory.CreateDirectory(journal);
        File.WriteAllText(Path.Combine(journal, session + ".jsonl"), Open + "\n" + Get + "\n");
        return journal;
    }

    [Fact]
    public void JournalExport_WithNoHost_WritesTheRecordAndThePlanAndAnswersWhatItWrote()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);
        string md = Path.Combine(sandbox.Root, "repro.md");
        string plan = Path.Combine(sandbox.Root, "repro.plan.json");

        (int code, string output, string error) = sandbox.Run("--site", "lab", "journal", "export", "--md", md, "--plan", plan);

        Assert.Equal((0, "exported " + md + " steps=2 shots=0 dropped=0 plan=" + plan + "\n", string.Empty), (code, output, error));
        string text = File.ReadAllText(md);
        Assert.StartsWith("# Reproduce steps of session default\n\nSite: lab\n\n1. open SO301000\n", text, StringComparison.Ordinal);
        Assert.Contains("2. get Order.Status\n   Reads the value of an element of the page.\n   Answer: p\"Open\"\n", text, StringComparison.Ordinal);
        Assert.Contains("Plan file: " + plan + "\n", text, StringComparison.Ordinal);
        Assert.Contains("\"src\":\"journal default:2\"", File.ReadAllText(plan), StringComparison.Ordinal);
    }

    [Fact]
    public void JournalExport_TheSessionOption_NamesTheJournalRead()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox, "mine");
        string md = Path.Combine(sandbox.Root, "mine.md");

        (int code, string output, _) = sandbox.Run("--site", "lab", "--session", "mine", "journal", "export", "--md", md);
        (int otherCode, string other, _) = sandbox.Run("--site", "lab", "journal", "export", "--md", Path.Combine(sandbox.Root, "other.md"));

        Assert.Equal((0, "exported " + md + " steps=2 shots=0\n"), (code, output));
        Assert.Equal((2, "no journal: default.jsonl\n"), (otherCode, other));
        Assert.StartsWith("# Reproduce steps of session mine\n", File.ReadAllText(md), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("bad name")]
    [InlineData("")]
    public void JournalExport_ABadSessionName_IsItsLineExitTwoAndWritesNothing(string session)
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);
        string md = Path.Combine(sandbox.Root, "repro.md");

        (int code, string output, string error) = sandbox.Run("--site", "lab", "--session", session, "journal", "export", "--md", md);

        Assert.Equal((2, "bad session name\n", string.Empty), (code, output, error));
        Assert.False(File.Exists(md));
    }

    [Fact]
    public void JournalExport_ABadMdPath_IsItsLineExitTwo()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);

        (int code, string output, string error) = sandbox.Run("--site", "lab", "journal", "export", "--md", string.Empty);

        Assert.Equal((2, "bad md path\n", string.Empty), (code, output, error));
    }

    [Fact]
    public void JournalExport_ABadPlanPath_IsItsLineExitTwoAndWritesNoRecord()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);
        string md = Path.Combine(sandbox.Root, "repro.md");

        (int code, string output, string error) = sandbox.Run("--site", "lab", "journal", "export", "--md", md, "--plan", string.Empty);

        Assert.Equal((2, "bad plan path\n", string.Empty), (code, output, error));
        Assert.False(File.Exists(md));
    }

    [Fact]
    public void JournalExport_WithoutMd_IsAUsageErrorOfTheCommandLine()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);

        (int code, string output, string error) = sandbox.Run("--site", "lab", "journal", "export");

        Assert.Equal(2, code);
        Assert.Contains("--md", output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--from-mark", "0", "bad mark: 0\n")]
    [InlineData("--to-mark", "-1", "bad mark: -1\n")]
    public void JournalExport_AMarkBelowOne_IsItsLineExitTwo(string option, string value, string line)
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);

        (int code, string output, _) = sandbox.Run("--site", "lab", "journal", "export", "--md", Path.Combine(sandbox.Root, "r.md"), option, value);

        Assert.Equal((2, line), (code, output));
    }

    [Fact]
    public void JournalExport_MarksInTheWrongOrder_IsItsLineExitTwo()
    {
        using CliSandbox sandbox = new();
        _ = WriteJournal(sandbox);

        (int code, string output, _) = sandbox.Run(
            "--site", "lab", "journal", "export", "--md", Path.Combine(sandbox.Root, "r.md"), "--from-mark", "3", "--to-mark", "2");

        Assert.Equal((2, "bad marks: 3 is after 2\n"), (code, output));
    }

    [Fact]
    public void JournalExport_AJournalThatIsNotThere_IsNamedExitTwo()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory("lab");

        (int code, string output, _) = sandbox.Run("--site", "lab", "journal", "export", "--md", Path.Combine(sandbox.Root, "r.md"));

        Assert.Equal((2, "no journal: default.jsonl\n"), (code, output));
    }
}
