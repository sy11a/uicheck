using System.Runtime.Versioning;
using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Skill;
using Xunit;

namespace Uicheck.Core.Tests.Skill;

// The install of the skill: where it goes, what it never overwrites, and that it writes nothing else.
public sealed class SkillInstallTests : IDisposable
{
    private const string Skill = "---\nname: uicheck\ndescription: x\n---\n# uicheck\nline\nuicheck 1.0.0\n";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "uicheck-skill-tests-" + Guid.NewGuid().ToString("N"));

    private static Func<string, string?> Env(params (string Name, string Value)[] variables) =>
        name => Array.Find(variables, v => string.Equals(v.Name, name, StringComparison.Ordinal)).Value;

    private string Target => Path.Combine(_root, "uicheck", "SKILL.md");

    public void Dispose() => DeleteTree(_root);

    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        Directory.Delete(path, recursive: true);
    }

    private static bool HasBom(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..];

    [Fact]
    public void TargetPath_Claude_UsesTheConfigVariableWhenRooted()
    {
        string? path = SkillInstall.TargetPath(
            SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", "/cfg/claude"), ("HOME", "/home/u")), isWindows: false);

        Assert.Equal(Path.Combine("/cfg/claude", "skills", "uicheck", "SKILL.md"), path);
    }

    [Fact]
    public void TargetPath_Claude_FallsBackToTheHomeWhenTheVariableIsRelativeOrMissing()
    {
        string expected = Path.Combine("/home/u", ".claude", "skills", "uicheck", "SKILL.md");

        Assert.Equal(expected, SkillInstall.TargetPath(SkillAgent.Claude, Env(("HOME", "/home/u")), isWindows: false));
        Assert.Equal(
            expected,
            SkillInstall.TargetPath(
                SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", "relative/dir"), ("HOME", "/home/u")), isWindows: false));
    }

    [Fact]
    public void TargetPath_OpenCode_UsesXdgWhenRooted_ElseHomeDotConfig()
    {
        Assert.Equal(
            Path.Combine("/xdg", "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.OpenCode, Env(("XDG_CONFIG_HOME", "/xdg"), ("HOME", "/home/u")), isWindows: false));
        Assert.Equal(
            Path.Combine("/home/u", ".config", "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(SkillAgent.OpenCode, Env(("HOME", "/home/u")), isWindows: false));
    }

    [Fact]
    public void TargetPath_Windows_ReadsUserProfileNotHome()
    {
        string? path = SkillInstall.TargetPath(
            SkillAgent.Claude, Env(("HOME", "/home/u"), ("USERPROFILE", "/profile")), isWindows: true);

        Assert.Equal(Path.Combine("/profile", ".claude", "skills", "uicheck", "SKILL.md"), path);
    }

    [Theory]
    [InlineData(SkillAgent.Claude)]
    [InlineData(SkillAgent.OpenCode)]
    public void TargetPath_NoHome_IsNull(SkillAgent agent)
    {
        Assert.Null(SkillInstall.TargetPath(agent, Env(), isWindows: false));
        Assert.Null(SkillInstall.TargetPath(agent, Env(("HOME", "relative")), isWindows: false));
        Assert.Equal("no home directory: use --dir", SkillInstall.NoHomeDirectory);
    }

    [Fact]
    public void DirectoryTarget_IsDirUicheckSkillMd() =>
        Assert.Equal(Path.Combine(_root, "uicheck", "SKILL.md"), SkillInstall.DirectoryTarget(_root));

    [Fact]
    public void Write_FirstThenSecond_InstalledThenUpToDate_AndNothingElseIsWritten()
    {
        Answer first = SkillInstall.Write(Target, Skill, "1.0.0", force: false);
        Answer second = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

        Assert.Equal(ExitCode.Ok, first.Code);
        Assert.Equal($"skill installed: {Target} ({Skill.Length} chars, uicheck 1.0.0)", first.Line);
        Assert.Equal(ExitCode.Ok, second.Code);
        Assert.Equal($"skill up to date: {Target}", second.Line);
        string[] files = [.. Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Where(entry => !Directory.Exists(entry)),];
        Assert.Equal([Target], files);
        string[] top = [.. Directory.GetFileSystemEntries(_root).Select(entry => Path.GetFileName(entry))];
        Assert.Equal(["uicheck"], top);
    }

    [Fact]
    public void Write_File_IsUtf8WithoutBomAndLfOnly()
    {
        _ = SkillInstall.Write(Target, "---\nname: uicheck\n---\né text\n", "1.0.0", force: false);

        byte[] bytes = File.ReadAllBytes(Target);
        Assert.False(HasBom(bytes), "BOM");
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal(
            "---\nname: uicheck\n---\né text\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes));
    }

    [Fact]
    public void Write_OlderFileOfOurs_IsOverwrittenWithoutForce()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, "---\r\nname: uicheck\r\n---\r\nold body\r\n");

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.StartsWith("skill installed: ", answer.Line, StringComparison.Ordinal);
        Assert.Equal(Skill, File.ReadAllText(Target));
    }

    [Theory]
    [InlineData("just a note\n")]
    [InlineData("---\nname: other\n---\nbody\n")]
    [InlineData("---\ndescription: name: uicheck\n---\n")]
    [InlineData("# title\nname: uicheck\n")]
    [InlineData("---\ndescription: x\n---\nname: uicheck\n")]
    public void Write_ForeignFile_IsRefusedUntouched_ThenReplacedWithForce(string foreign)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, foreign);

        Answer refused = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

        Assert.Equal($"skill not ours: {Target} (use --force)", refused.Line);
        Assert.Equal(ExitCode.Usage, refused.Code);
        Assert.Equal(foreign, File.ReadAllText(Target));

        Answer forced = SkillInstall.Write(Target, Skill, "1.0.0", force: true);

        Assert.Equal(ExitCode.Ok, forced.Code);
        Assert.Equal(Skill, File.ReadAllText(Target));
    }

    [Fact]
    public void Write_SymlinkAtTarget_IsRefusedWithoutForce()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need rights on Windows");
        string elsewhere = Path.Combine(_root, "elsewhere.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(elsewhere, Skill);
        _ = File.CreateSymbolicLink(Target, elsewhere);

        Answer answer = SkillInstall.Write(Target, Skill + "more\n", "1.0.0", force: false);

        Assert.Equal($"skill not ours: {Target} (use --force)", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.NotNull(new FileInfo(Target).LinkTarget);
        Assert.Equal(Skill, File.ReadAllText(elsewhere));
    }

    [Fact]
    public void Write_SymlinkAtTarget_WithForce_IsReplacedAndTheLinkedFileIsUntouched()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need rights on Windows");
        string elsewhere = Path.Combine(_root, "elsewhere.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(elsewhere, "precious\n");
        _ = File.CreateSymbolicLink(Target, elsewhere);

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force: true);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Null(new FileInfo(Target).LinkTarget);
        Assert.Equal(Skill, File.ReadAllText(Target));
        Assert.Equal("precious\n", File.ReadAllText(elsewhere));
    }

    [Fact]
    public void TargetPath_RelativeConfigRoots_AreIgnoredForBothAgents()
    {
        Assert.Equal(
            Path.Combine("/home/u", ".claude", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", "relative/dir"), ("HOME", "/home/u")), isWindows: false));
        Assert.Equal(
            Path.Combine("/home/u", ".config", "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.OpenCode, Env(("XDG_CONFIG_HOME", "rel"), ("HOME", "/home/u")), isWindows: false));
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\u001b[31mb")]
    public void Write_TargetWithControlCharacter_IsBadDirectoryAndNothingIsEchoed(string directory)
    {
        Answer answer = SkillInstall.Write(
            Path.Combine(_root, directory, "SKILL.md"), Skill, "1.0.0", force: true);

        Assert.Equal("bad directory: use --dir <path>", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.DoesNotContain(answer.Line, c => char.IsControl(c));
        Assert.False(Directory.Exists(_root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_DirectoryAtTarget_IsNotOursEvenWithForce_AndStays(bool force)
    {
        _ = Directory.CreateDirectory(Target);
        string inside = Path.Combine(Target, "keep.txt");
        File.WriteAllText(inside, "keep");

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force);

        Assert.Equal($"skill not ours: {Target} (use --force)", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("keep", File.ReadAllText(inside));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!, "*.tmp"));
    }

    // Known gap of the writer: a zero-length file counts as "not a regular file" (a FIFO looks like
    // one through .NET), so it is never replaced, even with --force. Keep the test to make the gap visible.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_ZeroLengthFileAtTarget_KnownGap_IsNotOursAndNeverReplaced(bool force)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllBytes(Target, []);

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force);

        Assert.Equal($"skill not ours: {Target} (use --force)", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Empty(File.ReadAllBytes(Target));
    }

    [Fact]
    public void Write_ForeignTmpBesideTarget_Survives_AndNoTmpOfOursIsLeft()
    {
        string folder = Path.GetDirectoryName(Target)!;
        _ = Directory.CreateDirectory(folder);
        string foreignTmp = Path.Combine(folder, "SKILL.md.tmp");
        File.WriteAllText(foreignTmp, "not yours");

        Answer installed = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

        Assert.Equal(ExitCode.Ok, installed.Code);
        Assert.Equal("not yours", File.ReadAllText(foreignTmp));
        Assert.Equal([foreignTmp], Directory.GetFiles(folder, "*.tmp"));

        File.WriteAllText(Target, "---\nname: other\n---\n");
        Answer refused = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

        Assert.Equal(ExitCode.Usage, refused.Code);
        Assert.Equal("not yours", File.ReadAllText(foreignTmp));
        Assert.Equal([foreignTmp], Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Write_ReadOnlyDirectory_IsExit3WithNoExceptionText()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "root ignores directory permissions");
        string folder = Path.GetDirectoryName(Target)!;
        _ = Directory.CreateDirectory(folder);
        File.SetUnixFileMode(
            folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force: false);

            Assert.Equal($"skill install failed: {Target}", answer.Line);
            Assert.Equal(ExitCode.Unavailable, answer.Code);
            Assert.Empty(Directory.GetFileSystemEntries(folder));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
