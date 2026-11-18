using System.Runtime.Versioning;
using System.Text;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck skill install --block <CLAUDE.md|AGENTS.md> --site <name>` through the entry point (issue #124): the
// essentials block between the uicheck markers of an existing file, the text outside them never touched, and every
// refusal exit 2 with the file as it was. The block is the fallback by hand of SETUP.md step 7. The console and the
// environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class SkillBlockCommandTests
{
    private const string Begin = "<!-- uicheck:begin -->";
    private const string End = "<!-- uicheck:end -->";

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // The block of SETUP.md step 7, from its begin marker to its end marker (no line feed after it), with
    // <name> filled in: what the command writes.
    private static string SetupBlock(string site)
    {
        string setup = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "SETUP.md"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        int step = setup.IndexOf("## Step 7:", StringComparison.Ordinal);
        Assert.True(step >= 0, "SETUP.md has step 7");
        int begin = setup.IndexOf("```md\n" + Begin + "\n", step, StringComparison.Ordinal);
        Assert.True(begin >= 0, "step 7 has the block in a md fence");
        begin += "```md\n".Length;
        int end = setup.IndexOf(End + "\n```", begin, StringComparison.Ordinal);
        Assert.True(end > begin, "the block of step 7 ends with the end marker");
        return setup[begin..(end + End.Length)].Replace("<name>", site, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Uicheck.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Uicheck.slnx was not found above " + AppContext.BaseDirectory);
    }

    // A project directory in the sandbox with one file of the given name and bytes; the path of the file.
    private static string ProjectFile(CliSandbox sandbox, string name, byte[] bytes)
    {
        string project = Directory.CreateDirectory(Path.Combine(sandbox.Root, "project")).FullName;
        string path = Path.Combine(project, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string[] Entries(string directory) =>
        [.. Directory.GetFileSystemEntries(directory).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];

    private static (int Code, string Output, string Error) Block(CliSandbox sandbox, string path, string site = "lab") =>
        sandbox.Run("--site", site, "skill", "install", "--block", path);

    // A refusal: exit 2, one line, the file byte-identical and nothing new beside it.
    private static void AssertRefusedUntouched(CliSandbox sandbox, string path, byte[] before, string line)
    {
        string directory = Path.GetDirectoryName(path)!;
        string[] entries = Entries(directory);

        (int code, string output, string _) = Block(sandbox, path);

        Assert.Equal((2, line + "\n"), (code, output));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(entries, Entries(directory));
    }

    [Theory]
    [InlineData("CLAUDE.md", "", "")]
    [InlineData("AGENTS.md", "", "")]
    [InlineData("CLAUDE.md", "# Project\n\nOur rules.\n", "\n")]
    [InlineData("AGENTS.md", "# Project\n\nOur rules, no line feed at the end", "\n\n")]
    public void Block_FileWithoutMarkers_GetsTheSetupBlockAppended(string name, string existing, string separator)
    {
        using CliSandbox sandbox = new();
        string path = ProjectFile(sandbox, name, _utf8.GetBytes(existing));

        (int code, string output, string error) = Block(sandbox, path);

        Assert.Equal(0, code);
        Assert.Empty(error);
        Assert.StartsWith($"block written: {path} (", output, StringComparison.Ordinal);
        Assert.EndsWith(", site lab)\n", output, StringComparison.Ordinal);
        Assert.Equal(_utf8.GetBytes(existing + separator + SetupBlock("lab") + "\n"), File.ReadAllBytes(path));
    }

    // The text between the markers is replaced by the block; the text before and after them stays byte for byte.
    [Fact]
    public void Block_FileWithMarkers_ReplacesOnlyBetweenThemAndKeepsTheRestByteIdentical()
    {
        using CliSandbox sandbox = new();
        const string Before = "# Projekt – Regeln\n\n  keep  these spaces \t\nemoji \U0001F600 and é\n\n";
        const string After = "\n\n## After\ntrailing text with no line feed";
        string path = ProjectFile(
            sandbox, "CLAUDE.md", _utf8.GetBytes(Before + Begin + "\nold block\nof two lines\n" + End + After));

        (int code, string _, string _) = Block(sandbox, path);

        Assert.Equal(0, code);
        Assert.Equal(_utf8.GetBytes(Before + SetupBlock("lab") + After), File.ReadAllBytes(path));
    }

    [Fact]
    public void Block_SecondRun_LeavesTheFileByteIdenticalAndIsUpToDate()
    {
        using CliSandbox sandbox = new();
        string path = ProjectFile(sandbox, "AGENTS.md", _utf8.GetBytes("# Project\n"));
        (int firstCode, string _, string _) = Block(sandbox, path);
        byte[] first = File.ReadAllBytes(path);
        DateTime written = File.GetLastWriteTimeUtc(path);

        (int code, string output, string _) = Block(sandbox, path);

        Assert.Equal((0, 0), (firstCode, code));
        Assert.Equal($"block up to date: {path}\n", output);
        Assert.Equal(first, File.ReadAllBytes(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void Block_NameOfTheSite_ComesFromSite()
    {
        using CliSandbox sandbox = new();
        string path = ProjectFile(sandbox, "CLAUDE.md", []);

        (int code, string output, string _) = Block(sandbox, path, site: "acme-erp");

        string text = File.ReadAllText(path);
        Assert.Equal(0, code);
        Assert.EndsWith(", site acme-erp)\n", output, StringComparison.Ordinal);
        Assert.Contains("the UI of acme-erp,", text, StringComparison.Ordinal);
        Assert.Contains("`uicheck --site acme-erp ...`", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<name>", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("claude.md")]
    [InlineData("CLAUDE.md.bak")]
    [InlineData("AGENTS.txt")]
    public void Block_FileOfAnotherName_IsRefusedUntouched(string name)
    {
        using CliSandbox sandbox = new();
        byte[] before = _utf8.GetBytes("# Notes\n");
        string path = ProjectFile(sandbox, name, before);

        AssertRefusedUntouched(sandbox, path, before, "block target must be an existing CLAUDE.md or AGENTS.md");
    }

    [Fact]
    public void Block_MissingFile_IsRefusedAndNotCreated()
    {
        using CliSandbox sandbox = new();
        string project = Directory.CreateDirectory(Path.Combine(sandbox.Root, "project")).FullName;
        string path = Path.Combine(project, "CLAUDE.md");

        (int code, string output, string _) = Block(sandbox, path);

        Assert.Equal((2, "block target must be an existing CLAUDE.md or AGENTS.md\n"), (code, output));
        Assert.Empty(Directory.GetFileSystemEntries(project));
    }

    [Fact]
    public void Block_Symlink_IsRefusedAndNeitherItNorItsTargetChanges()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need rights on Windows");
        using CliSandbox sandbox = new();
        byte[] precious = _utf8.GetBytes("# precious\n");
        string elsewhere = ProjectFile(sandbox, "AGENTS.md", precious);
        string path = Path.Combine(Path.GetDirectoryName(elsewhere)!, "CLAUDE.md");
        _ = File.CreateSymbolicLink(path, elsewhere);
        string[] entries = Entries(Path.GetDirectoryName(path)!);

        (int code, string output, string _) = Block(sandbox, path);

        Assert.Equal((2, $"block target is a link: {path}\n"), (code, output));
        Assert.Equal(elsewhere, new FileInfo(path).LinkTarget);
        Assert.Equal(precious, File.ReadAllBytes(elsewhere));
        Assert.Equal(entries, Entries(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void Block_FileOver256Kilobytes_IsRefusedUntouched()
    {
        using CliSandbox sandbox = new();
        byte[] before = _utf8.GetBytes(new string('x', (256 * 1024) - 1) + "\n\n");
        string path = ProjectFile(sandbox, "CLAUDE.md", before);

        AssertRefusedUntouched(sandbox, path, before, $"block target over 256 KB: {path}");
    }

    [Fact]
    public void Block_FileOfExactly256Kilobytes_IsWritten()
    {
        using CliSandbox sandbox = new();
        string existing = new string('x', (256 * 1024) - 1) + "\n";
        string path = ProjectFile(sandbox, "CLAUDE.md", _utf8.GetBytes(existing));

        (int code, string _, string _) = Block(sandbox, path);

        Assert.Equal(0, code);
        Assert.Equal(_utf8.GetBytes(existing + "\n" + SetupBlock("lab") + "\n"), File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("# P\n" + Begin + "\nblock with no end\n")]
    [InlineData("# P\nno begin\n" + End + "\n")]
    [InlineData("# P\n" + End + "\nend before begin\n" + Begin + "\n")]
    [InlineData("# P\n" + Begin + "\none\n" + Begin + "\ntwo\n" + End + "\n")]
    [InlineData("# P\n" + Begin + "\none\n" + End + "\n" + Begin + "\ntwo\n" + End + "\n")]
    public void Block_MarkersUnbalancedOrRepeated_IsRefusedUntouched(string existing)
    {
        using CliSandbox sandbox = new();
        byte[] before = _utf8.GetBytes(existing);
        string path = ProjectFile(sandbox, "CLAUDE.md", before);

        AssertRefusedUntouched(sandbox, path, before, $"block markers unbalanced or repeated: {path}");
    }

    [Fact]
    public void Block_FileNotUtf8_IsRefusedUntouched()
    {
        using CliSandbox sandbox = new();
        byte[] before = [.. "# Project "u8, 0xC3, 0x28, 0xFF, (byte)'\n'];
        string path = ProjectFile(sandbox, "AGENTS.md", before);

        AssertRefusedUntouched(sandbox, path, before, $"block target is not UTF-8: {path}");
    }

    // The file takes the place of the old one with its read, write and execute bits.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Block_WrittenFile_KeepsItsMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new();
        string path = ProjectFile(sandbox, "CLAUDE.md", _utf8.GetBytes("# Project\n"));
        const UnixFileMode Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead;
        File.SetUnixFileMode(path, Mode);

        (int code, string _, string _) = Block(sandbox, path);

        Assert.Equal(0, code);
        Assert.Contains(Begin, File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(Mode, File.GetUnixFileMode(path));
    }

    // Without --block the install writes the skill only: a CLAUDE.md or AGENTS.md beside it or in the project stays
    // as it was, and there is no line for a block.
    [Fact]
    public void SkillInstall_WithoutBlock_WritesNoClaudeOrAgentsFile()
    {
        using CliSandbox sandbox = new();
        byte[] before = _utf8.GetBytes("# Project\n");
        string claude = ProjectFile(sandbox, "CLAUDE.md", before);
        string agents = Path.Combine(Path.GetDirectoryName(claude)!, "AGENTS.md");
        File.WriteAllBytes(agents, before);
        File.WriteAllBytes(Path.Combine(sandbox.Root, "CLAUDE.md"), before);
        string[] beside = Entries(Path.GetDirectoryName(claude)!);

        (int code, string output, string _) = sandbox.Run("--site", "lab", "skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(0, code);
        string line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith("skill installed: ", line, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(claude));
        Assert.Equal(before, File.ReadAllBytes(agents));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(sandbox.Root, "CLAUDE.md")));
        Assert.Equal(beside, Entries(Path.GetDirectoryName(claude)!));
        Assert.DoesNotContain(
            Directory.GetFiles(sandbox.Root, "*.md", SearchOption.AllDirectories),
            file => File.ReadAllText(file).Contains(Begin, StringComparison.Ordinal));
    }
}
