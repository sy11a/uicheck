using System.Runtime.Versioning;
using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Cli.Tests;

// The park command through the entry point, in a sandbox: no host, no browser. The console and the environment are
// process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class ParkCommandTests
{
    private static string Sites(string? parkDir)
    {
        string park = parkDir is null ? string.Empty : "\"parkDir\": " + JsonSerializer.Serialize(parkDir) + ",\n";
        return "{ \"sites\": { \"lab\": {\n \"baseUrl\": \"http://127.0.0.1:5000/\",\n \"layer\": \"acuui\",\n" + park
            + " \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }";
    }

    private static string JournalLine(string command, string[] args, string? address, string answer)
    {
        return JsonSerializer.Serialize(new
        {
            t = "2026-01-01T00:00:00.000Z",
            cmd = command,
            args,
            addr = address,
            locator = (string?)null,
            answer,
            code = 0,
            mark = 0,
        });
    }

    // The journal of the session "s": three steps and a shot whose picture is in the out directory of the state.
    private static string WriteJournal(CliSandbox sandbox)
    {
        sandbox.MakeStateDirectory("lab");
        string picture = Path.Combine(sandbox.StateOf("lab"), "out", "s", "shot-4.png");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(picture)!);
        File.WriteAllBytes(picture, [0x89, 0x50, 0x4E, 0x47]);
        string[] lines =
        [
            JournalLine("open", ["SO301000"], "SO301000", "SO301000 loaded"),
            JournalLine("set", ["Order.Description", "lab check"], "Order.Description", "ok"),
            JournalLine("act", ["save"], "save", "ok"),
            JournalLine("shot", ["Order.OrderNbr"], "Order.OrderNbr", picture + " 100x50 tokens=12"),
        ];
        string path = Path.Combine(sandbox.StateOf("lab"), "journal", "s.jsonl");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        return path;
    }

    private static string ParkDirOf(CliSandbox sandbox)
    {
        string park = Path.Combine(sandbox.Root, "park");
        _ = Directory.CreateDirectory(park);
        return park;
    }

    [Fact]
    public void Park_ASessionJournal_WritesTheTestAndAnswersTheOkLine()
    {
        using CliSandbox sandbox = new();
        Assert.SkipWhen(GitWorkTree.Find(sandbox.Root) is not null, "the temp directory lies inside a git work tree");
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        _ = WriteJournal(sandbox);

        (int exitCode, string output, string error) = sandbox.Run("--site", "lab", "park", "s", "--name", "SalesOrderSave", "--assert-shot", "4");

        string file = Path.Combine(park, "parked", "pending", "SalesOrderSave.cs");
        Assert.Equal(0, exitCode);
        Assert.Empty(error);
        Assert.Equal($"parked {file} steps=4 asserts=1 skipped=0 baselines=1 category=SO301000 repo=none", output.TrimEnd('\n'));
        string source = File.ReadAllText(file);
        Assert.StartsWith("// Parked by uicheck ", source, StringComparison.Ordinal);
        Assert.Contains("[Category(\"SO301000\")]\n", source, StringComparison.Ordinal);
        Assert.Contains("        await OpenAsync(\"SO301000\"); // step 1 open\n", source, StringComparison.Ordinal);
        Assert.Contains("        await ExpectShotAsync(\"Order.OrderNbr\", \"step4\"); // step 4 shot\n", source, StringComparison.Ordinal);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(Path.Combine(park, "parked", "pending", "SalesOrderSave.step4.verified.png")));
    }

    [Fact]
    public void Park_AJournalGivenAsAPathThatEndsInJsonl_IsRead()
    {
        using CliSandbox sandbox = new();
        Assert.SkipWhen(GitWorkTree.Find(sandbox.Root) is not null, "the temp directory lies inside a git work tree");
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string journal = WriteJournal(sandbox);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", journal, "--name", "ByPath", "--steps", "1-3");

        Assert.Equal(0, exitCode);
        Assert.Contains(" steps=3 asserts=0 skipped=0 baselines=0 category=SO301000 repo=none", output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(park, "parked", "pending", "ByPath.cs")));
    }

    // A name on Windows ignores case: ...\JOURNAL\SEVEN.JSONL is a journal of the site and is read. On Linux an upper-case
    // .JSONL is no journal path but a session name, even when that file lies in the journal directory: no change.
    // Old code (before 9457639): on Windows the path was taken for a session name, "no journal".
    [Fact]
    public void Park_AJournalPathWithAnUpperCaseExtension_IsReadOnWindowsAndASessionNameElsewhere()
    {
        using CliSandbox sandbox = new();
        Assert.SkipWhen(GitWorkTree.Find(sandbox.Root) is not null, "the temp directory lies inside a git work tree");
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        File.Copy(inside, Path.Combine(Path.GetDirectoryName(inside)!, "SEVEN.JSONL"));
        string journal = OperatingSystem.IsWindows()
            ? Path.Combine(sandbox.StateOf("lab"), "JOURNAL", "SEVEN.JSONL")
            : Path.Combine(sandbox.StateOf("lab"), "journal", "SEVEN.JSONL");

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", journal, "--name", "Upper", "--steps", "1-3");

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(0, exitCode);
            Assert.StartsWith("parked " + Path.Combine(park, "parked", "pending", "Upper.cs") + " steps=3 ", output, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(park, "parked", "pending", "Upper.cs")));
        }
        else
        {
            Assert.Equal(2, exitCode);
            Assert.Equal("no journal: " + PageText.LocalPath(journal, 4096), output.TrimEnd('\n'));
            Assert.False(Directory.Exists(Path.Combine(park, "parked")));
        }
    }

    // Old code (571393e): any path ending in .jsonl was read, wherever it lay. Fails there (exit 0, a test written).
    [Fact]
    public void Park_AJsonlPathOutsideTheJournalDirectoryOfTheState_IsNoJournalAndNothingIsWritten()
    {
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        string outside = Path.Combine(sandbox.Root, "forged.jsonl");
        File.Copy(inside, outside);
        string nested = Path.Combine(sandbox.StateOf("lab"), "journal", "sub", "s.jsonl");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        File.Copy(inside, nested);
        string dotted = Path.Combine(sandbox.StateOf("lab"), "journal", "..", "journal", "..", "s.jsonl");
        File.Copy(inside, Path.Combine(sandbox.StateOf("lab"), "s.jsonl"));

        foreach (string path in new[] { outside, nested, dotted })
        {
            (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", path, "--name", "Forged");

            Assert.Equal(2, exitCode);
            Assert.Equal("no journal: " + PageText.LocalPath(path, 4096), output.TrimEnd('\n'));
        }

        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Park_AJournalDirectoryReachedThroughALink_IsNoJournal()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        string viaLink = Path.Combine(sandbox.Root, "journal-link");
        _ = Directory.CreateSymbolicLink(viaLink, Path.GetDirectoryName(inside)!);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", Path.Combine(viaLink, "s.jsonl"), "--name", "Linked");

        Assert.Equal(2, exitCode);
        Assert.StartsWith("no journal: ", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Park_ASymbolicLinkInTheJournalDirectory_IsNoJournal()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        string link = Path.Combine(Path.GetDirectoryName(inside)!, "linked.jsonl");
        _ = File.CreateSymbolicLink(link, inside);

        (int byName, string nameOutput, string _) = sandbox.Run("--site", "lab", "park", "linked", "--name", "Linked");
        (int byPath, string pathOutput, string _) = sandbox.Run("--site", "lab", "park", link, "--name", "Linked");

        Assert.Equal(2, byName);
        Assert.Equal("no journal: linked", nameOutput.TrimEnd('\n'));
        Assert.Equal(2, byPath);
        Assert.Equal("no journal: " + PageText.LocalPath(link, 4096), pathOutput.TrimEnd('\n'));
        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }

    [Fact]
    public void Park_ADirectoryNamedLikeAJournal_IsNoJournal()
    {
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        string directory = Path.Combine(Path.GetDirectoryName(inside)!, "x.jsonl");
        _ = Directory.CreateDirectory(directory);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", directory, "--name", "Dir");

        Assert.Equal(2, exitCode);
        Assert.Equal("no journal: " + PageText.LocalPath(directory, 4096), output.TrimEnd('\n'));
    }

    [Fact]
    public void Park_ASizeZeroJournal_IsNothingToPark()
    {
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        string inside = WriteJournal(sandbox);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(inside)!, "empty.jsonl"), []);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", "empty", "--name", "Empty");

        Assert.Equal(2, exitCode);
        Assert.Equal("nothing to park", output.TrimEnd('\n'));
        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }

    [Fact]
    public void Park_NoParkDirInTheProfile_IsUsageAndNothingIsWritten()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(parkDir: null));
        _ = WriteJournal(sandbox);

        (int exitCode, string output, string error) = sandbox.Run("--site", "lab", "park", "s", "--name", "SalesOrderSave");

        Assert.Equal(2, exitCode);
        Assert.Equal("no parkDir for site lab", output.TrimEnd('\n'));
        Assert.Empty(error);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("Con")]
    [InlineData("A.B")]
    public void Park_ABadName_IsUsageWithTheNameLine(string name)
    {
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        _ = WriteJournal(sandbox);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", "s", "--name", name);

        Assert.Equal(2, exitCode);
        Assert.Equal("bad name: use PascalCase letters and digits", output.TrimEnd('\n'));
        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }

    [Fact]
    public void Park_NoNameAtAll_IsTheBadNameLine()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(ParkDirOf(sandbox)));
        _ = WriteJournal(sandbox);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", "s");

        Assert.Equal(2, exitCode);
        Assert.Equal("bad name: use PascalCase letters and digits", output.TrimEnd('\n'));
    }

    [Fact]
    public void Park_AJournalThatIsNotThere_IsUsageWithTheNoJournalLine()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(ParkDirOf(sandbox)));
        sandbox.MakeStateDirectory("lab");

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", "nosuch", "--name", "A");

        Assert.Equal(2, exitCode);
        Assert.Equal("no journal: nosuch", output.TrimEnd('\n'));
    }

    [Fact]
    public void Park_AMarkOnAStepThatIsNotAShot_IsUsageWithTheStepLine()
    {
        using CliSandbox sandbox = new();
        string park = ParkDirOf(sandbox);
        sandbox.WriteSites(Sites(park));
        _ = WriteJournal(sandbox);

        (int exitCode, string output, string _) = sandbox.Run("--site", "lab", "park", "s", "--name", "A", "--assert-shot", "1");

        Assert.Equal(2, exitCode);
        Assert.Equal("step 1 is not a shot", output.TrimEnd('\n'));
        Assert.False(Directory.Exists(Path.Combine(park, "parked")));
    }
}
