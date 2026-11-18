using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using Uicheck.Core.Skill;
using Xunit;

namespace Uicheck.Cli.Tests;

// The skill command and the composed skill, through the entry point (decision 0002 B9). The console and the
// environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class SkillCommandTests
{
    // The composed skill budget: 6,000 chars (operator decision 2026-11-18, issue #139 Q2).
    private const int Limit = 6000;

    // The commands the client answers itself (or only probes with): the skill does not forward them to the host.
    private static readonly string[] _clientOnly = ["more", "login", "skill", "install-browsers", "ping", "host"];

    private static string[] SkillFiles(string dir) =>
        Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories);

    private static string Installed(CliSandbox sandbox)
    {
        (int exitCode, string _, string _) = sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);
        Assert.Equal(0, exitCode);
        return File.ReadAllText(Path.Combine(sandbox.Root, "uicheck", "SKILL.md"));
    }

    private static bool HasBom(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..];

    // Runs with HOME and USERPROFILE (the home on Windows) set to the given value (or unset) and the two
    // configuration variables unset, for the run only.
    private static T WithHome<T>(string? home, Func<T> body)
    {
        string[] names = ["HOME", "USERPROFILE", "CLAUDE_CONFIG_DIR", "XDG_CONFIG_HOME"];
        string?[] original = [.. names.Select(name => Environment.GetEnvironmentVariable(name))];
        try
        {
            Environment.SetEnvironmentVariable("HOME", home);
            Environment.SetEnvironmentVariable("USERPROFILE", home);
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", value: null);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", value: null);
            return body();
        }
        finally
        {
            for (int i = 0; i < names.Length; i++)
            {
                Environment.SetEnvironmentVariable(names[i], original[i]);
            }
        }
    }

    [Fact]
    public void SkillInstall_NoAgent_IsUsageOnStderr()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error) = sandbox.Run("skill", "install", "--dir", sandbox.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal("skill install needs --claude or --opencode", error.Trim());
        Assert.Empty(output);
        Assert.Empty(SkillFiles(sandbox.Root));
    }

    [Fact]
    public void SkillInstall_ClaudeWithDir_WritesOnlyTheSkillFileAndPrintsOneLine()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error) = sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        Assert.Equal(0, exitCode);
        Assert.Empty(error);
        string line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries)).TrimEnd();
        Assert.StartsWith($"skill installed: {target} (", line, StringComparison.Ordinal);
        string[] files = [.. SkillFiles(sandbox.Root).Where(entry => !Directory.Exists(entry))];
        Assert.Equal([target], files);
        string[] top = [.. Directory.GetFileSystemEntries(sandbox.Root).Select(entry => Path.GetFileName(entry))];
        Assert.Equal(["uicheck"], top);
        string text = File.ReadAllText(target);
        Assert.Contains("## acuui (Acumatica Modern UI)", text, StringComparison.Ordinal);
        Assert.EndsWith("\nuicheck " + SkillCommand.Version() + "\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SkillInstall_File_IsUtf8WithoutBomWithLfOnly()
    {
        using CliSandbox sandbox = new();
        _ = Installed(sandbox);

        byte[] bytes = File.ReadAllBytes(Path.Combine(sandbox.Root, "uicheck", "SKILL.md"));

        Assert.False(HasBom(bytes), "BOM");
        Assert.DoesNotContain((byte)'\r', bytes);
        _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
    }

    [Fact]
    public void SkillInstall_SecondRun_IsUpToDate()
    {
        using CliSandbox sandbox = new();
        _ = Installed(sandbox);

        (int exitCode, string output, string _) = sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(0, exitCode);
        Assert.StartsWith("skill up to date: ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void SkillInstall_BothAgentsWithDir_IsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string _, string error) =
            sandbox.Run("skill", "install", "--claude", "--opencode", "--dir", sandbox.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal("--dir takes one target", error.Trim());
        Assert.Empty(SkillFiles(sandbox.Root));
    }

    [Fact]
    public void SkillInstall_BothAgentsWithoutDir_WritesBothTargetsInTheirHomes()
    {
        using CliSandbox sandbox = new();
        string home = Path.Combine(sandbox.Root, "home");
        _ = Directory.CreateDirectory(home);

        (int exitCode, string output, string _) = WithHome(
            home, () => sandbox.Run("skill", "install", "--claude", "--opencode"));

        Assert.Equal(0, exitCode);
        Assert.Equal(2, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.True(File.Exists(Path.Combine(home, ".claude", "skills", "uicheck", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(home, ".config", "opencode", "skills", "uicheck", "SKILL.md")));
    }

    [Fact]
    public void SkillInstall_BothAgents_OneForeignTarget_GivesTheWorstCode()
    {
        using CliSandbox sandbox = new();
        string home = Path.Combine(sandbox.Root, "home");
        string foreign = Path.Combine(home, ".claude", "skills", "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(foreign)!);
        File.WriteAllText(foreign, "mine\n");

        (int exitCode, string output, string _) = WithHome(
            home, () => sandbox.Run("skill", "install", "--claude", "--opencode"));

        Assert.Equal(2, exitCode);
        Assert.Contains($"skill not ours: {foreign} (use --force)", output, StringComparison.Ordinal);
        Assert.Contains("skill installed: ", output, StringComparison.Ordinal);
        Assert.Equal("mine\n", File.ReadAllText(foreign));
    }

    [Fact]
    public void SkillInstall_NoHomeAndNoDir_IsUsage()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string _) = WithHome(
            home: null, () => sandbox.Run("skill", "install", "--claude"));

        Assert.Equal(2, exitCode);
        Assert.Equal("no home directory: use --dir", output.Trim());
    }

    [Fact]
    public void SkillInstall_ForeignFile_IsRefusedUntouched_ThenReplacedWithForce()
    {
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "---\nname: other\n---\n");

        (int refusedCode, string refused, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(2, refusedCode);
        Assert.Equal($"skill not ours: {target} (use --force)", refused.Trim());
        Assert.Equal("---\nname: other\n---\n", File.ReadAllText(target));

        (int forcedCode, string _, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force");

        Assert.Equal(0, forcedCode);
        Assert.Contains("## acuui", File.ReadAllText(target), StringComparison.Ordinal);
    }

    [Fact]
    public void SkillInstall_Symlink_IsRefused_AndWithForceReplacedLeavingItsTargetAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symbolic links need rights on Windows");
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        string elsewhere = Path.Combine(sandbox.Root, "elsewhere.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(elsewhere, "precious\n");
        _ = File.CreateSymbolicLink(target, elsewhere);

        (int refusedCode, string refused, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(2, refusedCode);
        Assert.Equal($"skill not ours: {target} (use --force)", refused.Trim());
        Assert.NotNull(new FileInfo(target).LinkTarget);

        (int forcedCode, string _, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force");

        Assert.Equal(0, forcedCode);
        Assert.Null(new FileInfo(target).LinkTarget);
        Assert.Equal("precious\n", File.ReadAllText(elsewhere));
    }

    [Fact]
    public void Help_ListsSkillAndInstallBrowsers()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string _) = sandbox.Run("--help");

        Assert.Equal(0, exitCode);
        Assert.Contains("skill", output, StringComparison.Ordinal);
        Assert.Contains("install-browsers", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ComposedSkill_IsAtMost6000Chars_WithTheLayerSectionAndTheDataRule()
    {
        using CliSandbox sandbox = new();

        string text = Installed(sandbox);

        Assert.True(text.Length <= Limit, $"composed skill is {text.Length} chars (limit {Limit})");
        Assert.Contains("## acuui (Acumatica Modern UI)", text, StringComparison.Ordinal);
        Assert.Contains("p\"...\"", text, StringComparison.Ordinal);
    }

    // The skill the executable installs (the core and the sections of its layers) with the longest realistic version:
    // a release number and the full sha of its commit.
    [Fact]
    public void ComposedSkill_WithAReleaseVersionAndAFullSha_IsAtMost6000Chars()
    {
        string[] sections = [.. Program.Layers.OfType<ISkillSection>().Select(layer => layer.SkillSection)];

        string text = SkillFile.Compose("0.2.0+" + new string('f', 40), sections);

        Assert.NotEmpty(sections);
        Assert.True(text.Length <= Limit, $"composed skill is {text.Length} chars (limit {Limit})");
    }

    // The composed skill names plan run, asks and answer (issue #124) and the rule for refs (issue #128).
    [Theory]
    [InlineData("`plan run <file>")]
    [InlineData("`asks`")]
    [InlineData("`answer <q>")]
    [InlineData("Refs exist only after a `find` (or `tree`) in the same session")]
    public void ComposedSkill_NamesPlanRunAsksAnswerAndTheRefRule(string text)
    {
        using CliSandbox sandbox = new();

        string skill = Installed(sandbox).Replace('\n', ' ');

        Assert.Contains(text, skill, StringComparison.Ordinal);
    }

    // After the instance of the site restarts, its first page is slow: the skill says to warm it up with an `open`
    // before any check (issue #162).
    [Fact]
    public void ComposedSkill_SaysToWarmUpWithAnOpenAfterAnInstanceRestart()
    {
        using CliSandbox sandbox = new();

        string skill = Installed(sandbox).Replace('\n', ' ');

        Assert.Matches("(?i)instance[^.;]*restart|restart[^.;]*instance", skill);
        Assert.Matches(@"(?i)warm[- ]?up[^.;]*`open\b|`open\b[^`]*`[^.;]*warm[- ]?up", skill);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\nSECRETLINE")]
    [InlineData("a\u001b[31mSECRETLINE")]
    public void SkillInstall_BadDir_IsUsageWithNoEchoAndNoControlCharacter(string dir)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error) = sandbox.Run("skill", "install", "--claude", "--dir", dir);

        string all = output + error;
        Assert.Equal(2, exitCode);
        Assert.Contains("bad directory: use --dir <path>", all, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETLINE", all, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", all, StringComparison.Ordinal);
        Assert.DoesNotContain(all.Where(c => c is not ('\n' or '\r')), c => char.IsControl(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkillInstall_DirectoryAtTarget_IsNoRegularFileAndUntouched(bool force)
    {
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(target);

        (int exitCode, string output, string _) = force
            ? sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force")
            : sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal($"skill target is no regular file: {target}\n", output);
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    // On Linux statx tells the kind: an empty regular file is not ours without --force and is replaced with it.
    [Fact]
    public void SkillInstall_EmptyFileAtTarget_IsNotOurs_ThenReplacedWithForce()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "statx tells the kind on Linux only");
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, []);

        (int refusedCode, string refused, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(2, refusedCode);
        Assert.Equal($"skill not ours: {target} (use --force)\n", refused);
        Assert.Empty(File.ReadAllBytes(target));

        (int forcedCode, string forced, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force");

        Assert.Equal(0, forcedCode);
        Assert.StartsWith($"skill installed: {target} (", forced, StringComparison.Ordinal);
        Assert.Contains("## acuui", File.ReadAllText(target), StringComparison.Ordinal);
    }

    // A Unix socket at the target (the kind statx tells; through .NET it looks like an empty file): no regular file,
    // even with --force, and it stays a socket.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkillInstall_SocketAtTarget_IsNoRegularFileAndStays(bool force)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "statx tells the kind on Linux only");
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(target));

        (int exitCode, string output, string _) = force
            ? sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force")
            : sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root);

        Assert.Equal(2, exitCode);
        Assert.Equal($"skill target is no regular file: {target}\n", output);
        Assert.False(File.GetAttributes(target).HasFlag(FileAttributes.Directory));
        Assert.Equal([target], Directory.GetFileSystemEntries(Path.GetDirectoryName(target)!));
    }

    // A replaced file keeps its read, write and execute bits, never the set-user or set-group bit.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void SkillInstall_ForcedOverAForeignFile_KeepsItsModeWithoutSetUserOrSetGroup()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new();
        string target = Path.Combine(sandbox.Root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "mine\n");
        const UnixFileMode Permissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(target, Permissions | UnixFileMode.SetUser | UnixFileMode.SetGroup);
        Assert.True(File.GetUnixFileMode(target).HasFlag(UnixFileMode.SetUser), "the set-user bit could not be set");

        (int exitCode, string _, string _) =
            sandbox.Run("skill", "install", "--claude", "--dir", sandbox.Root, "--force");

        Assert.Equal(0, exitCode);
        Assert.Contains("## acuui", File.ReadAllText(target), StringComparison.Ordinal);
        Assert.Equal(Permissions, File.GetUnixFileMode(target));
    }

    [Fact]
    public void ComposedSkill_StatesTheDataRuleForSpillsTreesAndMore_AndTheExit4Check()
    {
        using CliSandbox sandbox = new();

        string text = Installed(sandbox).Replace('\n', ' ');

        Assert.Contains("Plain `\"...\"` quotes", text, StringComparison.Ordinal);
        Assert.Contains("your own input", text, StringComparison.Ordinal);
        Assert.Contains("spill files, `tree` output and `more` lines", text, StringComparison.Ordinal);
        Assert.Contains("Exit 4", text, StringComparison.Ordinal);
        Assert.Contains("check with `get`", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ComposedSkill_NamesEveryCommandTheExecutableForwardsToTheHost()
    {
        using CliSandbox sandbox = new();
        string text = Installed(sandbox);
        (int _, string help, string _) = sandbox.Run("--help");

        string[] commands = [.. help.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .SkipWhile(l => l.TrimEnd() is not "Commands:")
            .Skip(1)
            .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal))
            .Select(l => l.Trim().Split(' ')[0])
            .Where(n => !_clientOnly.Contains(n)),];

        Assert.Contains("open", commands, StringComparer.Ordinal);
        Assert.Contains("map", commands, StringComparer.Ordinal);
        Assert.Contains("stop", commands, StringComparer.Ordinal);
        foreach (string name in commands)
        {
            Assert.True(
                text.Contains("`" + name + " ", StringComparison.Ordinal)
                    || text.Contains("`" + name + "`", StringComparison.Ordinal),
                $"the skill does not name the command `{name}`");
        }
    }
}
