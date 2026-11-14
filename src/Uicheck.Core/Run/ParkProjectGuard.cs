using System.Xml;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Run;

/// <summary>
/// What a run checks in the directory of the park before it copies the test project to a
/// private build folder (<see cref="ParkProjectCopy"/>): a build runs what the MSBuild files
/// say, and the agent may ask for a run. The guard fails closed, before any process starts, on
/// every project that could run or compile something else than the accepted parked tests with
/// the shipped template: the five files of the template are read as XML against allow-lists,
/// the lock file of the restore must be there, and the parked tests, their baselines and the
/// packages of the folder sources are looked at for kind, owner and size. What protects the
/// build is the copy, which takes only these files, so no other file of the directory of the
/// park and nothing of its parents reaches the build; the guard still refuses the files
/// MSBuild, NuGet, the SDK or a test runner read on their own, as the loud sign of a tampered
/// directory. It is a guard rail, not a sandbox (decision 0002 B9: the agent never edits the
/// directory of the park). A refusal is a fixed short phrase: it never echoes the text, the
/// name or the path of a file of the operator.
/// </summary>
public static class ParkProjectGuard
{
    /// <summary>
    /// The largest file of the template, lock file, parked test or tree baseline; a larger
    /// one is refused.
    /// </summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>
    /// The largest image baseline.
    /// </summary>
    public const long MaxImageBytes = 32 * MaxFileBytes;

    /// <summary>
    /// The largest package of a folder source.
    /// </summary>
    public const long MaxPackageBytes = 64 * MaxFileBytes;

    /// <summary>
    /// The largest sum of the packages of the folder sources.
    /// </summary>
    public const long MaxPackagesBytes = 200 * MaxFileBytes;

    /// <summary>
    /// The largest sum of the parked tests and their baselines.
    /// </summary>
    public const long MaxParkedBytes = 200 * MaxFileBytes;

    /// <summary>
    /// The most parked tests.
    /// </summary>
    public const int MaxTests = 500;

    /// <summary>
    /// The most baselines.
    /// </summary>
    public const int MaxBaselines = 1000;

    /// <summary>
    /// The most packages of the folder sources.
    /// </summary>
    public const int MaxPackages = 100;

    // The endings of the files the copy takes from parked/ and from the folder sources.
    private const string TestEnding = ".cs";
    private const string ImageEnding = ".verified.png";
    private const string TreeEnding = ".tree.verified.yml";
    private const string PackageEnding = ".nupkg";

    // What a regular file is not.
    private const FileAttributes NotRegular =
        FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;

    /// <summary>
    /// Checks the test project of the directory of the park, as a dry run of the copy; the
    /// ownership of its files is proven by their mode, the way the guard of the park does
    /// without the proof of the layer.
    /// </summary>
    /// <param name="parkDir">The directory of the park, already checked by <see cref="ParkDirGuard"/>.</param>
    /// <returns>
    /// Null when the project may be copied; else the usage answer
    /// <c>no test project in parkDir</c> or <c>test project refused: &lt;reason&gt;</c>.
    /// </returns>
    public static Answer? Check(string parkDir) => Check(parkDir, owner: null);

    /// <summary>
    /// Checks the test project of the directory of the park, as a dry run of the copy.
    /// </summary>
    /// <param name="parkDir">The directory of the park, already checked by <see cref="ParkDirGuard"/>.</param>
    /// <param name="owner">
    /// The proof that a file belongs to the user that runs now; without it the mode of the
    /// file, which only its owner may change, is the proof.
    /// </param>
    /// <returns>
    /// Null when the project may be copied; else the usage answer
    /// <c>no test project in parkDir</c> or <c>test project refused: &lt;reason&gt;</c>.
    /// </returns>
    [CLSCompliant(false)]
    public static Answer? Check(string parkDir, IStateDirectoryOwner? owner) => Inspect(parkDir, owner, new CheckedProject());

    /// <summary>
    /// Checks the test project of the directory of the park and keeps what the copy takes:
    /// the checked bytes of the files of the root and the list of the other files.
    /// </summary>
    /// <param name="parkDir">The directory of the park.</param>
    /// <param name="owner">The proof that a file belongs to the user that runs now, or null.</param>
    /// <param name="project">Takes what was checked; a dry check drops it.</param>
    /// <returns>Null when the project passes; else the usage answer.</returns>
    internal static Answer? Inspect(string parkDir, IStateDirectoryOwner? owner, CheckedProject project)
    {
        ArgumentNullException.ThrowIfNull(parkDir);

        try
        {
            if (!Path.IsPathFullyQualified(parkDir))
            {
                return Refused(RunAnswer.NotLookedAt);
            }

            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parkDir));
            string[] names = SortedNames(full);
            if (!names.Contains(ProjectReason.ProjectFile, StringComparer.Ordinal))
            {
                return new Answer(RunAnswer.NoTestProject, ExitCode.Usage);
            }

            project.Root = full;
            string? reason = ProjectNames.RootRefusal(names)
                ?? FilesRefusal(full, owner, project.Folders, project)
                ?? ProjectNames.ParkedRefusal(full)
                ?? ParkedFilesRefusal(full, owner, project)
                ?? PackagesRefusal(full, project.Folders, owner, project);
            return reason is null ? null : Refused(reason);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be looked at: nothing is built in what cannot be seen.
            return Refused(RunAnswer.NotLookedAt);
        }
    }

    /// <summary>
    /// The limit of a file of <c>parked/</c> the copy takes: a test (<c>*.cs</c>), a tree
    /// baseline or an image baseline; 0 for every other name, a dot file included.
    /// </summary>
    /// <param name="name">The name of the file.</param>
    /// <returns>The largest size of the file, or 0 when the copy does not take it.</returns>
    internal static long ParkedLimit(string name)
    {
        if (name.StartsWith('.'))
        {
            return 0;
        }

        if (name.EndsWith(ImageEnding, StringComparison.Ordinal))
        {
            return MaxImageBytes;
        }

        return name.EndsWith(TestEnding, StringComparison.Ordinal) || name.EndsWith(TreeEnding, StringComparison.Ordinal)
            ? MaxFileBytes
            : 0;
    }

    /// <summary>
    /// Reads one file once: a regular file and no link, of the user, that no other may write,
    /// not empty (a pipe shows no length, and its open would wait) and at most the limit,
    /// read up to one byte over the limit. The open of .NET cannot refuse a link at the end
    /// of the path, so the path is looked at first (a link, a pipe or a device is never
    /// opened) and the file that was opened is looked at again on its handle: kind, owner,
    /// mode and size come from the handle, and the path must still be no link.
    /// </summary>
    /// <param name="label">The name of a file of the root, or the label of another file.</param>
    /// <param name="path">The path of the file.</param>
    /// <param name="owner">The proof that a file belongs to the user that runs now, or null.</param>
    /// <param name="maxBytes">The largest size.</param>
    /// <param name="content">The bytes read; empty when refused.</param>
    /// <returns>The reason, or null when the file was read.</returns>
    internal static string? ReadRefusal(
        string label, string path, IStateDirectoryOwner? owner, long maxBytes, out ArraySegment<byte> content)
    {
        content = ArraySegment<byte>.Empty;
        string? refusal = FileRefusal(label, path, owner, maxBytes);
        if (refusal is not null)
        {
            return refusal;
        }

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        refusal = HandleRefusal(label, path, stream, owner, maxBytes);
        if (refusal is not null)
        {
            return refusal;
        }

        byte[] buffer = new byte[Math.Min(stream.Length, maxBytes) + 1];
        int total = 0;
        while (true)
        {
            // The file may have grown between the look and the read.
            if (total == buffer.Length)
            {
                if (total > maxBytes)
                {
                    break;
                }

                Array.Resize(ref buffer, (int)Math.Min(2L * buffer.Length, maxBytes + 1));
            }

            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read is 0)
            {
                break;
            }

            total += read;
        }

        if (total > maxBytes)
        {
            return ProjectReason.TooLarge(label, maxBytes);
        }

        if (total is 0)
        {
            return ProjectReason.Empty(label);
        }

        // The bytes read stay in the buffer: no second array of the size of the file.
        content = new ArraySegment<byte>(buffer, 0, total);
        return null;
    }

    // The files of the root, each one a small regular file of the user, read once: the five
    // of the template as plain XML against its allow-list, the lock file as it is. The folder
    // sources of nuget.config go to the list.
    private static string? FilesRefusal(
        string parkDir, IStateDirectoryOwner? owner, List<string> folders, CheckedProject project)
    {
        foreach (string file in ProjectNames.Root)
        {
            string? refusal = ReadRefusal(file, Path.Combine(parkDir, file), owner, MaxFileBytes, out ArraySegment<byte> read);
            if (refusal is not null)
            {
                return refusal;
            }

            byte[] content = [.. read];
            refusal = string.Equals(file, ProjectReason.LockFile, StringComparison.Ordinal)
                ? null
                : TemplateRefusal(file, content, parkDir, folders);
            if (refusal is not null)
            {
                return refusal;
            }

            project.RootFiles.Add(new KeyValuePair<string, byte[]>(file, content));
        }

        return null;
    }

    // One file of the template, read as plain XML against its allow-list.
    private static string? TemplateRefusal(string file, byte[] content, string parkDir, List<string> folders)
    {
        XmlDocument? document = ProjectXml.Load(content);
        if (document is null)
        {
            return ProjectReason.NotPlainXml(file);
        }

        return string.Equals(file, ProjectReason.NuGetConfig, StringComparison.Ordinal)
            ? NuGetConfigAllowList.Refusal(document, parkDir, folders)
            : MsBuildAllowList.Refusal(file, document);
    }

    // The tests and baselines at the top of parked/, each one a file of the rules of the copy,
    // within the counts and the sum. A missing directory passes; a link was refused by its
    // name rules.
    private static string? ParkedFilesRefusal(string parkDir, IStateDirectoryOwner? owner, CheckedProject project)
    {
        string parked = Path.Combine(parkDir, ProjectNames.ParkedName);
        if (!Directory.Exists(parked))
        {
            return null;
        }

        int tests = 0;
        int baselines = 0;
        long total = 0;
        foreach (string name in SortedNames(parked))
        {
            long limit = ParkedLimit(name);
            if (limit is 0)
            {
                continue;
            }

            bool isTest = name.EndsWith(TestEnding, StringComparison.Ordinal);
            if (isTest ? ++tests > MaxTests : ++baselines > MaxBaselines)
            {
                return isTest ? ProjectReason.TooManyTests : ProjectReason.TooManyBaselines;
            }

            string path = Path.Combine(parked, name);
            string? refusal = FileRefusal(isTest ? ProjectReason.ParkedFile : ProjectReason.Baseline, path, owner, limit);
            if (refusal is not null)
            {
                return refusal;
            }

            total += new FileInfo(path).Length;
            if (total > MaxParkedBytes)
            {
                return ProjectReason.ParkedTooLarge;
            }

            (isTest ? project.Tests : project.Baselines).Add(Path.Combine(ProjectNames.ParkedName, name));
        }

        return null;
    }

    // The packages at the top of each folder source, each one a file of the rules of the
    // copy, within the count and the sum.
    private static string? PackagesRefusal(
        string parkDir, List<string> folders, IStateDirectoryOwner? owner, CheckedProject project)
    {
        int count = 0;
        long total = 0;
        foreach (string folder in folders)
        {
            string directory = Path.Combine(parkDir, folder);
            foreach (string name in SortedNames(directory))
            {
                if (name.StartsWith('.') || !name.EndsWith(PackageEnding, StringComparison.Ordinal))
                {
                    continue;
                }

                if (++count > MaxPackages)
                {
                    return ProjectReason.TooManyPackages;
                }

                string path = Path.Combine(directory, name);
                string? refusal = FileRefusal(ProjectReason.Package, path, owner, MaxPackageBytes);
                if (refusal is not null)
                {
                    return refusal;
                }

                total += new FileInfo(path).Length;
                if (total > MaxPackagesBytes)
                {
                    return ProjectReason.PackagesTooLarge;
                }

                project.Packages.Add(Path.Combine(folder, name));
            }
        }

        return null;
    }

    // The look at one file before it is read: a regular file and no link, of the user, that
    // no other may write, not empty and at most the limit.
    private static string? FileRefusal(string label, string path, IStateDirectoryOwner? owner, long maxBytes)
    {
        FileInfo info = new(path);
        if (ParkFile.IsLink(path) || !info.Exists || (info.Attributes & NotRegular) is not FileAttributes.None)
        {
            return ProjectReason.NotRegular(label);
        }

        if (!ParkDirGuard.BelongsToUser(path, owner))
        {
            return ProjectReason.NotOwned(label);
        }

        if (IsWritableByOthers(path))
        {
            return ProjectReason.Writable(label);
        }

        if (info.Length is 0)
        {
            return ProjectReason.Empty(label);
        }

        return info.Length > maxBytes ? ProjectReason.TooLarge(label, maxBytes) : null;
    }

    // The look at the file that was opened, on its handle: what the path showed may have been
    // swapped since. A regular file (a pipe or a terminal cannot seek), the path still no
    // link, of the user, that no other may write, not empty and at most the limit.
    private static string? HandleRefusal(
        string label, string path, FileStream stream, IStateDirectoryOwner? owner, long maxBytes)
    {
        if (!stream.CanSeek || ParkFile.IsLink(path)
            || (File.GetAttributes(stream.SafeFileHandle) & NotRegular) is not FileAttributes.None)
        {
            return ProjectReason.NotRegular(label);
        }

        if (!HandleBelongsToUser(stream, path, owner))
        {
            return ProjectReason.NotOwned(label);
        }

        if (IsWritableByOthers(stream))
        {
            return ProjectReason.Writable(label);
        }

        // The length of the stream is the one of the handle.
        long length = stream.Length;
        if (length is 0)
        {
            return ProjectReason.Empty(label);
        }

        return length > maxBytes ? ProjectReason.TooLarge(label, maxBytes) : null;
    }

    // Tells whether the file of the handle belongs to the user that runs now. With the proof
    // of the layer the owner of the open file is read on its handle, a read alone: nothing of
    // the directory of the park changes, its metadata included (a run writes nothing there).
    // Without it (the dry check of park and of a test, which pass no proof) only the owner
    // of a file may change its mode, so the mode it has is set again on the handle. On
    // Windows the owner of the open file is read on its handle and must be the user that
    // runs now; an owner that cannot be read is refused.
    private static bool HandleBelongsToUser(FileStream stream, string path, IStateDirectoryOwner? owner)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return WindowsDacl.BelongsToCurrentUser(stream);
            }
            catch (Exception exception) when (exception is not null)
            {
                // A proof that fails in any way is no proof: the file is refused.
                return false;
            }
        }

        if (owner is not null)
        {
            try
            {
                uint? ownerOfFile = owner.OwnerOf(stream, path);
                return ownerOfFile is not null && ownerOfFile == owner.CurrentUser;
            }
            catch (Exception exception) when (exception is not null)
            {
                // A proof that fails in any way is no proof: the file is refused.
                return false;
            }
        }

        try
        {
            File.SetUnixFileMode(stream.SafeFileHandle, File.GetUnixFileMode(stream.SafeFileHandle));
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Only the owner of a file may change it: the file is not the user's.
            return false;
        }
    }

    // Tells whether the group or the others may write the file of the stream, on Unix; on
    // Windows whether its DACL, read on the handle, lets another account change it, or its
    // owner is not the user (an owner may always set the DACL), by the rule of a file of the
    // park (see WindowsDacl.Decide). A DACL that cannot be read is refused.
    private static bool IsWritableByOthers(FileStream stream)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return WindowsDacl.Check(stream) is not null;
            }
            catch (Exception exception) when (exception is not null)
            {
                return true;
            }
        }

        UnixFileMode mode = File.GetUnixFileMode(stream.SafeFileHandle);
        return mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
    }

    // The names of the entries of the directory, in a fixed order.
    private static string[] SortedNames(string directory)
    {
        string[] names = [.. Directory.EnumerateFileSystemEntries(directory).Select(entry => Path.GetFileName(entry))];
        Array.Sort(names, StringComparer.Ordinal);
        return names;
    }

    // Tells whether the group or the others may write the file, on Unix; on Windows whether
    // its DACL lets another account change it, or its owner is not the user, by the rule of
    // a file of the park (see WindowsDacl.Decide). A DACL that cannot be read is refused.
    private static bool IsWritableByOthers(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return WindowsDacl.Check(path, WindowsDacl.Scope.File) is not null;
            }
            catch (Exception exception) when (exception is not null)
            {
                return true;
            }
        }

        UnixFileMode mode = File.GetUnixFileMode(path);
        return mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
    }

    // A refused project: the usage answer with the fixed reason.
    private static Answer Refused(string reason) =>
        new(RunAnswer.TestProjectRefused(reason), ExitCode.Usage);
}
