using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Output;

namespace Uicheck.Core.Skill;

/// <summary>
/// Installs the skill where an agent finds it (decision 0002 B9). The file goes to a
/// temporary file beside the target first and then takes the place of the target, so that
/// a link at the target is replaced, never followed. A link at a parent folder is followed:
/// its reach is the target and the temporary file in the linked folder.
/// </summary>
public static class SkillInstall
{
    /// <summary>
    /// The line that says the user has no home directory: the current directory is never a home.
    /// </summary>
    public const string NoHomeDirectory = "no home directory: use --dir";

    /// <summary>
    /// The line of a directory that is no usable path: empty, or holding a control character.
    /// The path itself is never echoed.
    /// </summary>
    public const string BadDirectory = "bad directory: use --dir <path>";

    // The name of the folder and of the file of the skill.
    private const string SkillFolder = "uicheck";
    private const string SkillFileName = "SKILL.md";

    // The line of the front matter that says the file is ours.
    private const string OwnName = "name: uicheck";

    // The characters of the head of a file that are read to find its front matter.
    private const int HeadChars = 4096;

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// The target of an agent in the home of the user: the configuration variable of the agent
    /// when it names a rooted path, the home of the user otherwise.
    /// </summary>
    /// <param name="agent">The agent.</param>
    /// <param name="environment">The variables of the environment.</param>
    /// <param name="isWindows">Tells whether the home is <c>USERPROFILE</c> rather than <c>HOME</c>.</param>
    /// <returns>The path of the file, or null when the user has no home directory.</returns>
    public static string? TargetPath(SkillAgent agent, Func<string, string?> environment, bool isWindows)
    {
        ArgumentNullException.ThrowIfNull(environment);

        string variable = agent is SkillAgent.Claude ? "CLAUDE_CONFIG_DIR" : "XDG_CONFIG_HOME";
        string? configured = environment(variable);
        if (Rooted(configured))
        {
            return agent is SkillAgent.Claude
                ? Path.Combine(configured!, "skills", SkillFolder, SkillFileName)
                : Path.Combine(configured!, "opencode", "skills", SkillFolder, SkillFileName);
        }

        string? home = environment(isWindows ? "USERPROFILE" : "HOME");
        if (!Rooted(home))
        {
            return null;
        }

        return agent is SkillAgent.Claude
            ? Path.Combine(home!, ".claude", "skills", SkillFolder, SkillFileName)
            : Path.Combine(home!, ".config", "opencode", "skills", SkillFolder, SkillFileName);
    }

    /// <summary>
    /// The target in a directory the command line names: <c>&lt;dir&gt;/uicheck/SKILL.md</c>.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <returns>The full path of the file.</returns>
    public static string DirectoryTarget(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return Path.GetFullPath(Path.Combine(directory, SkillFolder, SkillFileName));
    }

    /// <summary>
    /// Writes the skill to the target. A file whose front matter says <c>name: uicheck</c> is
    /// ours and is overwritten; any other file, and a link, needs <paramref name="force"/>.
    /// </summary>
    /// <param name="target">The path of the file.</param>
    /// <param name="content">The text of the skill.</param>
    /// <param name="version">The version of the tool, for the answer.</param>
    /// <param name="force">Tells whether a file that is not ours may be replaced.</param>
    /// <returns>The answer: one line, with no text of an exception.</returns>
    public static Answer Write(string target, string content, string version, bool force)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(version);

        // A path with a control character is never echoed: it could forge lines or
        // terminal escapes.
        if (target.Any(c => char.IsControl(c)))
        {
            return new Answer(BadDirectory, ExitCode.Usage);
        }

        string notOurs = "skill not ours: " + target + " (use --force)";
        try
        {
            byte[] bytes = _utf8.GetBytes(content);
            FileInfo existing = new(target);
            bool isLink = existing.LinkTarget is not null;
            if (!isLink && (existing.Exists || Directory.Exists(target)))
            {
                // Only a regular file is ever read or replaced: a directory, FIFO, device or
                // reparse point stays, even with --force.
                if (!IsRegularFile(existing) || (!force && !IsOurs(target)))
                {
                    return new Answer(notOurs, ExitCode.Usage);
                }

                if (existing.Length == bytes.Length && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
                {
                    return new Answer("skill up to date: " + target, ExitCode.Ok);
                }
            }
            else if (isLink && !force)
            {
                // A link is never read: the file it points to may be anything.
                return new Answer(notOurs, ExitCode.Usage);
            }

            Replace(target, bytes);
            return new Answer(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"skill installed: {target} ({content.Length} chars, uicheck {version})"),
                ExitCode.Ok);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Answer("skill install failed: " + target, ExitCode.Unavailable);
        }
    }

    // Writes the bytes to a temporary file beside the target and moves it over the target.
    // The temporary file has a random name and is made fresh (CreateNew), so that a link at
    // its place is never followed and a file of someone else is never touched; it is removed
    // when the write or the move fails.
    private static void Replace(string target, byte[] bytes)
    {
        string folder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(folder);

        string temporary = Path.Combine(
            folder,
            Path.GetFileName(target) + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) + ".tmp");
        bool created = false;
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
            }

            File.Move(temporary, target, overwrite: true);
        }
        catch (Exception exception) when (created && exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw;
        }
    }

    // Tells whether an entry is a regular file that may be read. Through .NET a FIFO, socket
    // or device on Unix looks like a file of length 0, so an empty entry counts as not a
    // regular file: it could never hold the front matter anyway, and it is never opened.
    private static bool IsRegularFile(FileInfo entry)
    {
        const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
        return entry.Exists && (entry.Attributes & NotRegular) is FileAttributes.None && entry.Length > 0;
    }

    // Tells whether the file is ours: its front matter holds the name of the skill.
    private static bool IsOurs(string path)
    {
        char[] buffer = new char[HeadChars];
        int read;
        using (StreamReader reader = new(path, _utf8, detectEncodingFromByteOrderMarks: true))
        {
            read = reader.ReadBlock(buffer, 0, buffer.Length);
        }

        string[] lines = new string(buffer, 0, read).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length is 0 || !string.Equals(lines[0].TrimEnd(), "---", StringComparison.Ordinal))
        {
            return false;
        }

        for (int index = 1; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (string.Equals(line, "---", StringComparison.Ordinal))
            {
                return false;
            }

            if (string.Equals(line, OwnName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // Removes the temporary file of a failed write; a failure here changes nothing.
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The answer is the failure of the write already.
        }
    }

    // Tells whether a variable names a fully qualified path (never `C:rel` or `\rel`, which
    // resolve against the current directory).
    private static bool Rooted(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
}
