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

    // Fully qualified roots on every OS (a path like /home/u is not one on Windows); nothing is made there.
    private static readonly string _home = Path.Combine(Path.GetTempPath(), "home", "u");
    private static readonly string _claudeConfig = Path.Combine(Path.GetTempPath(), "cfg", "claude");
    private static readonly string _xdg = Path.Combine(Path.GetTempPath(), "xdg");
    private static readonly string _profile = Path.Combine(Path.GetTempPath(), "profile");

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

    // A probe of the kind that says "regular file" and records each path it is asked about.
    private static Func<string, bool> Recording(List<string> asked)
    {
        return path =>
        {
            asked.Add(path);
            return true;
        };
    }

    [Fact]
    public void TargetPath_Claude_UsesTheConfigVariableWhenRooted()
    {
        string? path = SkillInstall.TargetPath(
            SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", _claudeConfig), ("HOME", _home)), isWindows: false);

        Assert.Equal(Path.Combine(_claudeConfig, "skills", "uicheck", "SKILL.md"), path);
    }

    [Fact]
    public void TargetPath_Claude_FallsBackToTheHomeWhenTheVariableIsRelativeOrMissing()
    {
        string expected = Path.Combine(_home, ".claude", "skills", "uicheck", "SKILL.md");

        Assert.Equal(expected, SkillInstall.TargetPath(SkillAgent.Claude, Env(("HOME", _home)), isWindows: false));
        Assert.Equal(
            expected,
            SkillInstall.TargetPath(
                SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", "relative/dir"), ("HOME", _home)), isWindows: false));
    }

    [Fact]
    public void TargetPath_OpenCode_UsesXdgWhenRooted_ElseHomeDotConfig()
    {
        Assert.Equal(
            Path.Combine(_xdg, "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.OpenCode, Env(("XDG_CONFIG_HOME", _xdg), ("HOME", _home)), isWindows: false));
        Assert.Equal(
            Path.Combine(_home, ".config", "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(SkillAgent.OpenCode, Env(("HOME", _home)), isWindows: false));
    }

    [Fact]
    public void TargetPath_Windows_ReadsUserProfileNotHome()
    {
        string? path = SkillInstall.TargetPath(
            SkillAgent.Claude, Env(("HOME", _home), ("USERPROFILE", _profile)), isWindows: true);

        Assert.Equal(Path.Combine(_profile, ".claude", "skills", "uicheck", "SKILL.md"), path);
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
            Path.Combine(_home, ".claude", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.Claude, Env(("CLAUDE_CONFIG_DIR", "relative/dir"), ("HOME", _home)), isWindows: false));
        Assert.Equal(
            Path.Combine(_home, ".config", "opencode", "skills", "uicheck", "SKILL.md"),
            SkillInstall.TargetPath(
                SkillAgent.OpenCode, Env(("XDG_CONFIG_HOME", "rel"), ("HOME", _home)), isWindows: false));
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

    // A directory is no regular file: its own line, never "use --force", and the probe of the kind is never asked
    // (the attributes rule it out first).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_DirectoryAtTarget_IsNoRegularFileEvenWithForce_AndStays(bool force)
    {
        _ = Directory.CreateDirectory(Target);
        string inside = Path.Combine(Target, "keep.txt");
        File.WriteAllText(inside, "keep");
        List<string> asked = [];

        Answer plain = SkillInstall.Write(Target, Skill, "1.0.0", force);
        Answer probed = SkillInstall.Write(Target, Skill, "1.0.0", force, Recording(asked));

        foreach (Answer answer in (Answer[])[plain, probed])
        {
            Assert.Equal($"skill target is no regular file: {Target}", answer.Line);
            Assert.Equal(ExitCode.Usage, answer.Code);
        }

        Assert.Empty(asked);
        Assert.Equal("keep", File.ReadAllText(inside));
        Assert.Equal([inside], Directory.GetFileSystemEntries(Target));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!, "*.tmp"));
    }

    // An empty regular file (the probe of the kind says so) holds no front matter: not ours without --force, and
    // replaced with it. The probe is asked about the full path of the target.
    [Fact]
    public void Write_EmptyRegularFileAtTarget_IsNotOurs_ThenReplacedWithForce()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllBytes(Target, []);
        List<string> asked = [];
        Func<string, bool> regular = Recording(asked);

        Answer refused = SkillInstall.Write(Target, Skill, "1.0.0", force: false, regular);

        Assert.Equal($"skill not ours: {Target} (use --force)", refused.Line);
        Assert.Equal(ExitCode.Usage, refused.Code);
        Assert.Empty(File.ReadAllBytes(Target));

        Answer forced = SkillInstall.Write(Target, Skill, "1.0.0", force: true, regular);

        Assert.Equal($"skill installed: {Target} ({Skill.Length} chars, uicheck 1.0.0)", forced.Line);
        Assert.Equal(ExitCode.Ok, forced.Code);
        Assert.Equal(Skill, File.ReadAllText(Target));
        Assert.Equal([Target, Target], asked);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!, "*.tmp"));
    }

    // The probe says the entry is no regular file (what statx tells of a FIFO, socket or device): it stays, even with
    // --force and even when it is ours by its text, and the answer never names --force.
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, Skill)]
    [InlineData(true, Skill)]
    public void Write_EntryTheProbeCallsNoRegularFile_StaysEvenWithForce(bool force, string content)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, content);

        Answer answer = SkillInstall.Write(Target, Skill + "more\n", "1.0.0", force, _ => false);

        Assert.Equal($"skill target is no regular file: {Target}", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.DoesNotContain("--force", answer.Line, StringComparison.Ordinal);
        Assert.Equal(content, File.ReadAllText(Target));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!, "*.tmp"));
    }

    // Without a probe (the default of a system with no statx, not Windows): an empty entry may be a pipe through
    // .NET, so it counts as no regular file and stays, even with --force.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_EmptyFileAtTarget_WithoutAProbe_IsNoRegularFileOffWindows(bool force)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows tells the kind from the attributes");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllBytes(Target, []);

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force);

        Assert.Equal($"skill target is no regular file: {Target}", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Empty(File.ReadAllBytes(Target));
    }

    [Fact]
    public void Write_NullProbe_Throws() =>
        Assert.Throws<ArgumentNullException>(() => SkillInstall.Write(Target, Skill, "1.0.0", force: true, null!));

    // A replaced regular file keeps its read, write and execute bits; the set-user and set-group bits are dropped.
    // A foreign file replaced with --force and an older file of ours replaced without it are both kept.
    [Theory]
    [InlineData("---\nname: other\n---\n", true)]
    [InlineData("---\nname: uicheck\n---\nold\n", false)]
    [UnsupportedOSPlatform("windows")]
    public void Write_ReplacedFile_KeepsItsPermissionBits_WithoutSetUserOrSetGroup(string old, bool force)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, old);
        const UnixFileMode Permissions =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        File.SetUnixFileMode(Target, Permissions | UnixFileMode.SetUser | UnixFileMode.SetGroup);
        UnixFileMode before = File.GetUnixFileMode(Target);
        Assert.True(before.HasFlag(UnixFileMode.SetUser), "the set-user bit could not be set: " + before);

        Answer answer = SkillInstall.Write(Target, Skill, "1.0.0", force, _ => true);

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal(Skill, File.ReadAllText(Target));
        Assert.Equal(Permissions, File.GetUnixFileMode(Target));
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
