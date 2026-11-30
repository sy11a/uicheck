using System.Security.Cryptography;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// Copies the checked test project of the directory of the park into a fresh private build
/// folder, where the run builds it: nothing of the directory of the park but the listed files,
/// and nothing of its parents, reaches the build, and what is built is what was checked. The
/// copy takes exactly the five files of the template, <c>packages.lock.json</c>, the tests at
/// the top of <c>parked/</c>, the baselines beside them and the packages at the top of each
/// folder source of <c>nuget.config</c> (each folder source is made, empty or not), into the
/// same relative places, so the copied <c>nuget.config</c> works unchanged. No <c>obj</c>, no
/// <c>bin</c>, no <c>pending/</c>, no dot file. Each file is read once: the bytes that were
/// checked are the bytes that are written, each to a new file of the user alone. The copy is
/// made in a new folder of a random name beside the build folder, and moved to the build
/// folder at the end: the move fails when anything is there, so the build folder is new and
/// holds the copy alone.
/// </summary>
public static class ParkProjectCopy
{
    // The files MSBuild, the dotnet host or NuGet look for in every directory above the
    // project: none may stand above the build folder, in any case.
    private static readonly string[] _buildFiles =
    [
        ProjectReason.GlobalJson,
        "Directory.Build.rsp",
        ProjectReason.NuGetConfig,
        ProjectReason.BuildProps,
        ProjectReason.BuildTargets,
        ProjectReason.PackagesProps,
        ProjectReason.DotnetConfig,
    ];

    // The names of nuget.config NuGet looks for, for a directory that cannot be listed.
    private static readonly string[] _nuGetConfigNames = ["NuGet.Config", "NuGet.config"];

    /// <summary>
    /// Checks the test project with <see cref="ParkProjectGuard.Check(string)"/> and copies it
    /// into the build folder; the ownership of the files is proven by their mode.
    /// </summary>
    /// <param name="parkDir">The directory of the park, already checked by <see cref="ParkDirGuard"/>.</param>
    /// <param name="target">
    /// The whole path of the build folder: it must not be there, and its parent must be an
    /// existing directory, on a way without links, the caller vouches for (a private folder of
    /// the state directory). The copy makes it; on a refusal nothing of the copy is left.
    /// </param>
    /// <returns>The counts of the copied files, or the usage answer of the refusal.</returns>
    public static ParkProjectCopyResult Copy(string parkDir, string target) => Copy(parkDir, target, owner: null);

    /// <summary>
    /// Checks the test project with <see cref="ParkProjectGuard.Check(string, IStateDirectoryOwner)"/>
    /// and copies it into the build folder.
    /// </summary>
    /// <param name="parkDir">The directory of the park, already checked by <see cref="ParkDirGuard"/>.</param>
    /// <param name="target">
    /// The whole path of the build folder: it must not be there, and its parent must be an
    /// existing directory, on a way without links, the caller vouches for (a private folder of
    /// the state directory). The copy makes it; on a refusal nothing of the copy is left.
    /// </param>
    /// <param name="owner">
    /// The proof that a file belongs to the user that runs now; without it the mode of the
    /// file, which only its owner may change, is the proof.
    /// </param>
    /// <returns>The counts of the copied files, or the usage answer of the refusal.</returns>
    [CLSCompliant(false)]
    public static ParkProjectCopyResult Copy(string parkDir, string target, IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(parkDir);
        ArgumentNullException.ThrowIfNull(target);

        CheckedProject project = new();
        Answer? refusal = ParkProjectGuard.Inspect(parkDir, owner, project);
        if (refusal is not null)
        {
            return ParkProjectCopyResult.Refused(refusal);
        }

        // The files and folders the copy made, in the order it made them.
        List<(string Path, bool IsFolder)> made = [];
        string? reason;
        try
        {
            reason = TargetRefusal(target, out string full) ?? CopyAndMove(project, full, owner, made);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // A file could not be read or written: nothing is built from half a copy.
            reason = ProjectReason.NotCopied;
        }

        if (reason is null)
        {
            return ParkProjectCopyResult.Copied(project.Tests.Count, project.Baselines.Count, project.Packages.Count);
        }

        Remove(made);
        return Refused(reason);
    }

    // The build folder: a whole path that is not there, in an existing parent on a way
    // without links (the dotnet host and MSBuild follow the real parents, the walk of the
    // ancestors looks at the path as written), under no file of the build.
    private static string? TargetRefusal(string target, out string full)
    {
        full = string.Empty;
        if (!Path.IsPathFullyQualified(target))
        {
            return ProjectReason.NotCopied;
        }

        full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        string? parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent))
        {
            return ProjectReason.NotCopied;
        }

        if (ParkDirGuard.HasLinkOnTheWay(parent))
        {
            return ProjectReason.BuildFolderLink;
        }

        if (!Directory.Exists(parent))
        {
            return ProjectReason.NotCopied;
        }

        return IsThere(full) ? ProjectReason.BuildFolderExists : AncestorRefusal(full);
    }

    // Copies into a new folder of a random name beside the build folder, then moves it to
    // the build folder: the move fails when anything is there (a folder that is not empty,
    // a file or a link), so nothing planted in the build folder joins the copy.
    private static string? CopyAndMove(
        CheckedProject project, string target, IStateDirectoryOwner? owner, List<(string Path, bool IsFolder)> made)
    {
        string staging = target + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        if (IsThere(staging))
        {
            return ProjectReason.NotCopied;
        }

        MakeDirectory(staging, made);
        string? refusal = Write(project, staging, owner, made);
        if (refusal is not null)
        {
            return refusal;
        }

        try
        {
            Directory.Move(staging, target);
            return null;
        }
        catch (IOException) when (IsThere(target))
        {
            // The build folder came between the look and the move: it is not the copy's.
            return ProjectReason.BuildFolderExists;
        }
    }

    // Writes the checked files of the root, then reads each other file once and writes its
    // bytes; the tests and baselines, and the packages, stay within their sums. The links on
    // the way to parked/ and to each folder source are looked at again before the first read.
    private static string? Write(
        CheckedProject project, string target, IStateDirectoryOwner? owner, List<(string Path, bool IsFolder)> made)
    {
        foreach (KeyValuePair<string, byte[]> file in project.RootFiles)
        {
            WriteNew(Path.Combine(target, file.Key), file.Value, made);
        }

        return WriteParked(project, target, owner, made) ?? WritePackages(project, target, owner, made);
    }

    // Copies the tests and the baselines of parked/, within their sum.
    private static string? WriteParked(
        CheckedProject project, string target, IStateDirectoryOwner? owner, List<(string Path, bool IsFolder)> made)
    {
        if (ParkDirGuard.HasLinkOnTheWay(Path.Combine(project.Root, ProjectNames.ParkedName)))
        {
            return ProjectReason.ParkedLink;
        }

        long total = 0;
        foreach (string test in project.Tests)
        {
            string? refusal = CopyFile(project.Root, target, test, ProjectReason.ParkedFile, ParkProjectGuard.MaxFileBytes, owner, made, ref total)
                ?? (total > ParkProjectGuard.MaxParkedBytes ? ProjectReason.ParkedTooLarge : null);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        foreach (string baseline in project.Baselines)
        {
            long limit = ParkProjectGuard.ParkedLimit(Path.GetFileName(baseline));
            string? refusal = CopyFile(project.Root, target, baseline, ProjectReason.Baseline, limit, owner, made, ref total)
                ?? (total > ParkProjectGuard.MaxParkedBytes ? ProjectReason.ParkedTooLarge : null);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        return null;
    }

    // Makes every folder source, so the copied nuget.config finds each one, and copies the
    // packages of the folder sources, within their sum.
    private static string? WritePackages(
        CheckedProject project, string target, IStateDirectoryOwner? owner, List<(string Path, bool IsFolder)> made)
    {
        foreach (string folder in project.Folders)
        {
            if (ParkDirGuard.HasLinkOnTheWay(Path.Combine(project.Root, folder)))
            {
                return ProjectReason.SourceLink;
            }

            MakeDirectory(Path.Combine(target, folder), made);
        }

        long total = 0;
        foreach (string package in project.Packages)
        {
            string? refusal = CopyFile(project.Root, target, package, ProjectReason.Package, ParkProjectGuard.MaxPackageBytes, owner, made, ref total)
                ?? (total > ParkProjectGuard.MaxPackagesBytes ? ProjectReason.PackagesTooLarge : null);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        return null;
    }

    // Reads one file once, by the rules of the guard, and writes the bytes read to the same
    // relative place in the build folder; the bytes count to the total.
    private static string? CopyFile(
        string parkDir,
        string target,
        string relative,
        string label,
        long maxBytes,
        IStateDirectoryOwner? owner,
        List<(string Path, bool IsFolder)> made,
        ref long total)
    {
        string? refusal = ParkProjectGuard.ReadRefusal(
            label, Path.Combine(parkDir, relative), owner, maxBytes, out ArraySegment<byte> content);
        if (refusal is not null)
        {
            return refusal;
        }

        total += content.Count;
        string path = Path.Combine(target, relative);
        MakeDirectory(Path.GetDirectoryName(path)!, made);
        WriteNew(path, content, made);
        return null;
    }

    // No directory above the build folder holds a file of the build: the copied files of the
    // template stop only some of the searches, NuGet merges every nuget.config above, and
    // global.json and Directory.Build.rsp are taken from above too.
    private static string? AncestorRefusal(string target)
    {
        string? current = Path.GetDirectoryName(target);
        while (!string.IsNullOrEmpty(current))
        {
            string? found = BuildFileIn(current);
            if (found is not null)
            {
                return ProjectReason.BuildFolderUnder(found);
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return null;
    }

    // The file of the build in the directory, in any case, by its fixed name; a directory
    // that cannot be listed is looked at for the names the tools look for.
    private static string? BuildFileIn(string directory)
    {
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                string name = Path.GetFileName(entry);
                string? found = Array.Find(
                    _buildFiles, file => string.Equals(name, file, StringComparison.OrdinalIgnoreCase));
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Find(_buildFiles, file => IsThere(Path.Combine(directory, file)))
                ?? (Array.Exists(_nuGetConfigNames, name => IsThere(Path.Combine(directory, name)))
                    ? ProjectReason.NuGetConfig
                    : null);
        }
    }

    // Makes the directory and the missing ones above it inside the copy, each for the user
    // alone on Unix, and keeps each one it made.
    private static void MakeDirectory(string path, List<(string Path, bool IsFolder)> made)
    {
        if (Directory.Exists(path))
        {
            return;
        }

        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
        {
            MakeDirectory(parent, made);
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        made.Add((path, true));
    }

    // Writes the bytes to a new file of the user alone; never an overwrite, never through a
    // link. The file is kept as made as soon as it is there.
    private static void WriteNew(string path, ReadOnlySpan<byte> content, List<(string Path, bool IsFolder)> made)
    {
        using FileStream stream = new(path, ParkFile.CreateNewOptions());
        made.Add((path, false));
        stream.Write(content);
    }

    // Removes what the copy made, the last first, so each folder is empty when its turn
    // comes: a folder is never removed with what it holds, and nothing the copy did not make
    // is removed.
    private static void Remove(List<(string Path, bool IsFolder)> made)
    {
        for (int index = made.Count - 1; index >= 0; index--)
        {
            _ = TryRemove(made[index].Path, made[index].IsFolder);
        }
    }

    // Removes one file, or one empty folder; false when it cannot be removed, and then it
    // stays, with the folders above it.
    private static bool TryRemove(string path, bool isFolder)
    {
        try
        {
            if (isFolder)
            {
                Directory.Delete(path, recursive: false);
            }
            else
            {
                File.Delete(path);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Tells whether anything of the path is there, a link that points nowhere included.
    private static bool IsThere(string path) =>
        File.Exists(path) || Directory.Exists(path) || ParkFile.IsLink(path);

    // A refused copy: the usage answer with the fixed reason.
    private static ParkProjectCopyResult Refused(string reason) =>
        ParkProjectCopyResult.Refused(new Answer(RunAnswer.TestProjectRefused(reason), ExitCode.Usage));
}
