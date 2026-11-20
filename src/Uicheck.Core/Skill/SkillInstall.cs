using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Uicheck.Core.Output;

namespace Uicheck.Core.Skill;

/// <summary>
/// Installs the skill where an agent finds it (decision 0002 B9). The file goes to a
/// temporary file beside the target first and then takes the place of the target, so that
/// a link at the target is replaced, never followed. A link at a parent folder (such as
/// <c>skills/</c> or <c>uicheck/</c>) is followed: its reach is the target and the temporary
/// file in the linked folder. A replaced regular file keeps its permission bits (never the
/// set-user, set-group or sticky bit); a new file gets the default of the umask.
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

    // The bytes of the head that hold those characters in any encoding the reader detects:
    // at most four bytes a character, and a byte order mark of at most four bytes.
    private const int HeadBytes = (HeadChars * 4) + 4;

    // The bits of the mode that a replaced file keeps: read, write and execute of all three.
    internal const UnixFileMode PermissionBits =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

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
    /// Writes the skill to the target, with no probe of the kind of the target: on Windows
    /// the attributes tell the kind; elsewhere an empty entry counts as no regular file (a
    /// pipe or a device shows the length 0 through .NET) and stays, even with
    /// <paramref name="force"/>.
    /// </summary>
    /// <param name="target">The path of the file.</param>
    /// <param name="content">The text of the skill.</param>
    /// <param name="version">The version of the tool, for the answer.</param>
    /// <param name="force">Tells whether a file that is not ours may be replaced.</param>
    /// <returns>The answer: one line, with no text of an exception.</returns>
    public static Answer Write(string target, string content, string version, bool force) =>
        Write(target, content, version, force, OperatingSystem.IsWindows() ? _ => true : entry => new FileInfo(entry).Length > 0);

    /// <summary>
    /// Writes the skill to the target. A file whose front matter says <c>name: uicheck</c> is
    /// ours and is overwritten; any other regular file (an empty one too), and a link, needs
    /// <paramref name="force"/>. A directory, pipe, socket or device stays, even with
    /// <paramref name="force"/>.
    /// </summary>
    /// <param name="target">The path of the file.</param>
    /// <param name="content">The text of the skill.</param>
    /// <param name="version">The version of the tool, for the answer.</param>
    /// <param name="force">Tells whether a file that is not ours may be replaced.</param>
    /// <param name="isRegularFile">
    /// Tells, without following a link and without opening it, whether the entry at a path is
    /// a regular file: the kind, never the length. It is asked only about an entry that is
    /// there and is no link, directory or reparse point; a failure to tell is false.
    /// </param>
    /// <returns>The answer: one line, with no text of an exception.</returns>
    public static Answer Write(string target, string content, string version, bool force, Func<string, bool> isRegularFile)
    {
        ArgumentNullException.ThrowIfNull(isRegularFile);
        return WriteThroughHandle(
            target,
            content,
            version,
            force,
            path => isRegularFile(path) ? File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null);
    }

    /// <summary>
    /// Writes the skill to the target, as <see cref="Write(string, string, string, bool, Func{string, bool})"/>,
    /// with the target opened once: its kind, its length, its mode and its text all come from
    /// that one handle, so that no swap of the entry after the check (a FIFO, a link, a
    /// device) is ever read.
    /// </summary>
    /// <param name="target">The path of the file.</param>
    /// <param name="content">The text of the skill.</param>
    /// <param name="version">The version of the tool, for the answer.</param>
    /// <param name="force">Tells whether a file that is not ours may be replaced.</param>
    /// <param name="openRegularFile">
    /// Opens the entry at a path for reading, without following a link and without blocking,
    /// and returns its handle when what it opened is a regular file; null when it is none (or
    /// is a link); it throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when the entry cannot be opened. It is asked only about an entry that is there and is no
    /// link, directory or reparse point. The handle, and the stream read through it, are
    /// disposed here.
    /// </param>
    /// <returns>The answer: one line, with no text of an exception.</returns>
    public static Answer WriteThroughHandle(
        string target, string content, string version, bool force, Func<string, SafeFileHandle?> openRegularFile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(openRegularFile);

        // A path with a control character is never echoed: it could forge lines or
        // terminal escapes.
        if (target.Any(c => char.IsControl(c)))
        {
            return new Answer(BadDirectory, ExitCode.Usage);
        }

        try
        {
            byte[] bytes = _utf8.GetBytes(content);
            FileInfo existing = new(target);
            bool isLink = existing.LinkTarget is not null;
            UnixFileMode? keptMode = null;
            if (!isLink && (existing.Exists || Directory.Exists(target)))
            {
                (Answer? stop, keptMode) = CheckExisting(target, existing, bytes, force, openRegularFile);
                if (stop is not null)
                {
                    return stop;
                }
            }
            else if (isLink && !force)
            {
                // A link is never read: the file it points to may be anything.
                return new Answer("skill not ours: " + target + " (use --force)", ExitCode.Usage);
            }

            Replace(target, bytes, keptMode);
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
    // when the write or the move fails. When the target is a regular file whose mode is
    // kept (read from its handle), its permission bits are set on the temporary file before
    // the move, so that the target never has another mode. The essentials block (SkillBlock)
    // writes its file the same way.
    internal static void Replace(string target, byte[] bytes, UnixFileMode? keptMode)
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
                if (keptMode is { } mode && !OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(stream.SafeFileHandle, mode);
                }
            }

            File.Move(temporary, target, overwrite: true);
        }
        catch (Exception exception) when (created && exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw;
        }
    }

    // Checks the entry that is at the target (no link): the answer that stops the write, or
    // none and the permission bits the replaced file keeps. Only a regular file is ever read
    // or replaced: a directory, FIFO, socket, device or reparse point stays, even with
    // --force, and --force is not named. The target is opened once: its length, its head and
    // its mode come from that stream alone, never from the path again.
    private static (Answer? Stop, UnixFileMode? KeptMode) CheckExisting(
        string target, FileInfo existing, byte[] bytes, bool force, Func<string, SafeFileHandle?> openRegularFile)
    {
        const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
        Answer noRegularFile = new("skill target is no regular file: " + target, ExitCode.Usage);
        Answer notOurs = new("skill not ours: " + target + " (use --force)", ExitCode.Usage);
        if (!existing.Exists || (existing.Attributes & NotRegular) is not FileAttributes.None)
        {
            return (noRegularFile, null);
        }

        using SafeFileHandle? handle = openRegularFile(existing.FullName);
        if (handle is null)
        {
            return (noRegularFile, null);
        }

        using FileStream stream = new(handle, FileAccess.Read, bufferSize: 0);

        // An empty regular file holds no front matter: it is not ours, and --force replaces it.
        long length = stream.Length;
        byte[] head = ReadHead(stream, length, Math.Max(bytes.Length, HeadBytes));
        if (!force && (length is 0 || !IsOurs(head)))
        {
            return (notOurs, null);
        }

        if (length == bytes.Length && head.AsSpan().SequenceEqual(bytes))
        {
            return (new Answer("skill up to date: " + target, ExitCode.Ok), null);
        }

        return (null, OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(stream.SafeFileHandle) & PermissionBits);
    }

    // Reads the first bytes of the open file, at most the limit: fewer when the file is
    // shorter, or when it ends before its length (it shrank after the length was read).
    private static byte[] ReadHead(FileStream stream, long length, int limit)
    {
        byte[] buffer = new byte[(int)Math.Min(length, limit)];
        int filled = 0;
        while (filled < buffer.Length)
        {
            int read = stream.Read(buffer.AsSpan(filled));
            if (read is 0)
            {
                break;
            }

            filled += read;
        }

        return filled == buffer.Length ? buffer : buffer[..filled];
    }

    // Tells whether the head of the file is ours: its front matter holds the name of the
    // skill.
    private static bool IsOurs(byte[] head)
    {
        char[] buffer = new char[HeadChars];
        int read;
        using (StreamReader reader = new(new MemoryStream(head, writable: false), _utf8, detectEncodingFromByteOrderMarks: true))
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
