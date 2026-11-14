using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Park;

/// <summary>
/// The directory where the tests of a site are parked: an agent drives the tool that writes
/// in it, so the guard fails closed (decision 0002 B8). No git process is ever started, so
/// nothing can be pushed; nothing here deletes or overwrites a file.
/// </summary>
public static partial class ParkDirGuard
{
    // The kinds of drive GetDriveTypeW tells that hold a local volume of the machine.
    private const uint DriveRemovable = 2;
    private const uint DriveFixed = 3;

    // The room for the answer of GetVolumePathNameW and QueryDosDeviceW, in characters.
    private const int NativePathLength = 1024;

    // The reasons of a refusal: fixed short phrases, never the text of a journal or a page.
    private const string NotRooted = "not a rooted path";
    private const string Missing = "does not exist";
    private const string NotDirectory = "not a directory";
    private const string Link = "is a symbolic link";
    private const string StateDirectory = "overlaps the state directory";
    private const string ParkedLink = "parked is a symbolic link";
    private const string ParkedNotDirectory = "parked is not a directory";
    private const string ParkedOutside = "parked lies outside parkDir";
    private const string ParkedWritable = "parked is writable by others";
    private const string ParkedForeign = "parked is not owned by the user";
    private const string Foreign = "is not owned by the user";
    private const string Writable = "is writable by others";
    private const string ForeignAncestor = "has an ancestor others can change";
    private const string GitFile = "repository is a worktree or submodule";
    private const string Remote = "repository has a remote";
    private const string Unexpected = "could not be looked at";

    // The directory of the accepted tests and the directory of the pending ones under it.
    private const string ParkedName = "parked";
    private const string PendingName = "pending";

    // The name of the file of the configuration of a git repository.
    private const string ConfigName = "config";

    // The files of a git directory that make git read its configuration somewhere else.
    private static readonly string[] _elsewhereNames = ["commondir", "config.worktree"];

    // The sections of a configuration that may name a remote or send git to another one.
    private static readonly string[] _remoteSections = ["remote", "include", "branch", "url", "submodule"];

    // The keys of a configuration that may name a remote, in whatever section.
    private static readonly string[] _remoteKeys = ["url", "pushurl", "remote", "pushremote", "pushdefault"];

    // The largest configuration of a git repository the guard reads: a larger one is
    // refused.
    private const int MaxConfigBytes = 1024 * 1024;

    // The byte order mark a configuration may start with, as one UTF-16 unit.
    private const char ByteOrderMark = (char)0xFEFF;

    // The mode of a directory that belongs to the user alone.
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Looks at the directory of the park and prepares <c>parked</c> and
    /// <c>parked/pending</c> in it.
    /// </summary>
    /// <param name="parkDir">The directory of the park from the profile of the site.</param>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="owner">
    /// The proof that a directory belongs to the user that runs now, the one the state
    /// directory takes (decision 0002 B4). Without it the guard falls back on the mode of the
    /// directory, which only its owner may change, the way the state directory does.
    /// </param>
    /// <returns>The prepared directories, or the reason of the refusal.</returns>
    [CLSCompliant(false)]
    public static ParkDirCheck Check(string parkDir, string stateDirectory, IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(parkDir);
        ArgumentNullException.ThrowIfNull(stateDirectory);

        try
        {
            return CheckPath(parkDir, stateDirectory, owner, make: true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory could not be looked at: the tool does not write where it
            // cannot look.
            return ParkDirCheck.Refused(Unexpected);
        }
    }

    /// <summary>
    /// Looks at the directory of the park by every rule of <see cref="Check"/>, but makes
    /// nothing: a missing <c>parked</c> or <c>parked/pending</c> passes and stays missing. A
    /// run reads the park and never writes to it.
    /// </summary>
    /// <param name="parkDir">The directory of the park from the profile of the site.</param>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="owner">The proof that a directory belongs to the user that runs now.</param>
    /// <returns>The directories as they would be, or the reason of the refusal.</returns>
    [CLSCompliant(false)]
    public static ParkDirCheck Look(string parkDir, string stateDirectory, IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(parkDir);
        ArgumentNullException.ThrowIfNull(stateDirectory);

        try
        {
            return CheckPath(parkDir, stateDirectory, owner, make: false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory could not be looked at: the run does not read where it cannot
            // look.
            return ParkDirCheck.Refused(Unexpected);
        }
    }

    /// <summary>
    /// Tells whether the directory of the accepted tests already holds an entry of the
    /// name, in any letter case: a test that differs only in case would replace it on a
    /// system whose names ignore case.
    /// </summary>
    /// <param name="acceptedDir">The directory of the accepted tests.</param>
    /// <param name="fileName">The name of the file of the test.</param>
    /// <returns>
    /// True when an entry of the name is there, or when the directory cannot be listed.
    /// </returns>
    public static bool AcceptedExists(string acceptedDir, string fileName)
    {
        ArgumentNullException.ThrowIfNull(acceptedDir);
        ArgumentNullException.ThrowIfNull(fileName);

        try
        {
            return Directory.EnumerateFileSystemEntries(acceptedDir)
                .Any(entry => string.Equals(Path.GetFileName(entry), fileName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be listed: the name is taken as there, so that nothing
            // is written next to what cannot be seen.
            return true;
        }
    }

    /// <summary>
    /// The first entry of the directory that belongs to the test of the name: its file
    /// <c>&lt;name&gt;.cs</c> or any name that starts with <c>&lt;name&gt;.</c>, in any letter
    /// case. A test is only parked when neither directory of the park holds one, so a
    /// baseline is always new.
    /// </summary>
    /// <param name="directory">A directory of the park: <c>parked</c> or <c>parked/pending</c>.</param>
    /// <param name="name">The name of the test.</param>
    /// <returns>
    /// The name of the entry; the name of the file of the test when the directory cannot be
    /// listed; null when there is none.
    /// </returns>
    public static string? StaleEntry(string directory, string name)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(name);

        string fileName = name + ".cs";
        try
        {
            return Directory.EnumerateFileSystemEntries(directory)
                .Select(entry => Path.GetFileName(entry))
                .FirstOrDefault(entry => entry is not null && (
                    string.Equals(entry, fileName, StringComparison.OrdinalIgnoreCase) ||
                    entry.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be listed: the name is taken as there, so that nothing
            // is written next to what cannot be seen.
            return fileName;
        }
    }

    /// <summary>
    /// Tells whether a file the park has just written lies where it was meant to: no
    /// component of its path, from the root, is a link, and it lies inside the directory of
    /// the park. Another process may have swapped a directory for a link between the look
    /// and the write.
    /// </summary>
    /// <param name="parkDir">The directory of the park.</param>
    /// <param name="file">The file just written.</param>
    /// <returns>True when the file lies inside the directory of the park on a way without links.</returns>
    public static bool IsWrittenInside(string parkDir, string file)
    {
        ArgumentNullException.ThrowIfNull(parkDir);
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            string full = FullPath(file);
            return !HasLinkOnTheWay(full) && IsInside(full, FullPath(parkDir));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The way cannot be looked at: it is no proof.
            return false;
        }
    }

    /// <summary>
    /// Tells whether the whole path, or any directory on the way to it from the root, is a
    /// symbolic link or another reparse point. A textual look at such a path does not see
    /// where it really lies.
    /// </summary>
    /// <param name="fullPath">A whole path.</param>
    /// <returns>True when a component of the path is a link.</returns>
    public static bool HasLinkOnTheWay(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);

        string? current = Path.TrimEndingDirectorySeparator(fullPath);
        while (!string.IsNullOrEmpty(current))
        {
            if (IsLink(current))
            {
                return true;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    // Every look that needs no write comes first: the directory of the park, the state
    // directory, the directories already there and the repository. Only when all of them
    // pass are the missing directories made, and looked at once more; so a refused
    // directory of the park is never written to. Without the making, nothing is written.
    private static ParkDirCheck CheckPath(string parkDir, string stateDirectory, IStateDirectoryOwner? owner, bool make)
    {
        if (!Path.IsPathFullyQualified(parkDir))
        {
            return ParkDirCheck.Refused(NotRooted);
        }

        string full = FullPath(parkDir);
        string accepted = Path.Combine(full, ParkedName);
        string pending = Path.Combine(accepted, PendingName);
        string? refusal = DirectoryRefusal(full)
            ?? StateRefusal(full, FullPath(stateDirectory))
            ?? OwnerRefusal(full, owner);
        if (refusal is not null)
        {
            return ParkDirCheck.Refused(refusal);
        }

        // The line names the ancestor: the user cannot tell which one it is otherwise.
        if (RefusedAncestor(full, owner) is { } ancestor)
        {
            return ParkDirCheck.Refused(ForeignAncestor, ancestor);
        }

        refusal = ExistingRefusal(full, accepted, owner) ?? ExistingRefusal(full, pending, owner);
        if (refusal is not null)
        {
            return ParkDirCheck.Refused(refusal);
        }

        refusal = RepositoryRefusal(full, out string repository);
        if (refusal is not null)
        {
            return ParkDirCheck.Refused(refusal);
        }

        if (!make)
        {
            return ParkDirCheck.Ready(accepted, pending, repository);
        }

        refusal = Prepare(full, accepted, owner) ?? Prepare(full, pending, owner);
        if (refusal is not null)
        {
            return ParkDirCheck.Refused(refusal);
        }

        return ParkDirCheck.Ready(accepted, pending, repository);
    }

    // A directory of the park that is already there must not be a link, must be a
    // directory and must lie inside the directory of the park; a missing one passes, it is
    // made later. It must belong to the user, and no other may write in it. Nothing is
    // written here, but for the proof of the owner without the layer, which sets the mode
    // the directory already has, the way the state directory does.
    private static string? ExistingRefusal(string parkDir, string directory, IStateDirectoryOwner? owner)
    {
        if (IsLink(directory))
        {
            return ParkedLink;
        }

        if (File.Exists(directory))
        {
            return ParkedNotDirectory;
        }

        if (!Directory.Exists(directory))
        {
            return null;
        }

        if (!IsInside(FullPath(directory), parkDir))
        {
            return ParkedOutside;
        }

        return UserRefusal(directory, owner, WindowsDacl.Scope.Parked);
    }

    // The directory of the park must belong to the user that runs now, and no other may
    // write in it: another user could swap what the park writes.
    private static string? OwnerRefusal(string full, IStateDirectoryOwner? owner) =>
        UserRefusal(full, owner, WindowsDacl.Scope.Park);

    // The directory of the park, or one of its directories, belongs to the user that runs
    // now, and neither the group nor the others may write in it, on Unix; on Windows its
    // owner and its DACL tell it (see WindowsDacl.Decide).
    private static string? UserRefusal(string directory, IStateDirectoryOwner? owner, WindowsDacl.Scope scope)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsRefusal(directory, scope);
        }

        bool parked = scope is WindowsDacl.Scope.Parked;
        if (!StateDirectoryGuard.BelongsToCurrentUser(directory, owner))
        {
            return parked ? ParkedForeign : Foreign;
        }

        UnixFileMode mode = File.GetUnixFileMode(directory);
        bool writable = mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
        if (!writable)
        {
            return null;
        }

        return parked ? ParkedWritable : Writable;
    }

    // The rule of a directory on Windows: its owner and its DACL are read into plain values,
    // and the decision is taken on them.
    [SupportedOSPlatform("windows")]
    private static string? WindowsRefusal(string directory, WindowsDacl.Scope scope) =>
        Reason(WindowsDacl.Check(directory, scope), scope);

    /// <summary>
    /// The decision of the rule of a directory of the park on Windows, on plain values (see
    /// <see cref="WindowsDacl.Decide"/>), said in the line of the park.
    /// </summary>
    /// <param name="entries">
    /// The entries of the DACL: the security identifier of the account as text, the access
    /// mask (the generic bits too), whether it is inherited, whether it is inherit-only and
    /// whether it allows.
    /// </param>
    /// <param name="userSid">The security identifier of the user that runs now, or null.</param>
    /// <param name="ownerSid">The security identifier of the owner of the directory, or null.</param>
    /// <param name="scope">Which rule applies.</param>
    /// <returns>The reason of the refusal, or null when the directory passes.</returns>
    internal static string? WindowsDaclRefusal(
        IReadOnlyList<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> entries,
        string? userSid,
        string? ownerSid,
        WindowsDacl.Scope scope) =>
        Reason(WindowsDacl.Decide(entries, userSid, ownerSid, scope), scope);

    // The line of the park for the answer of the rule: the owner or a grant to another
    // account, by the directory it was about; on an ancestor both are one line.
    private static string? Reason(WindowsDacl.Refusal? refusal, WindowsDacl.Scope scope)
    {
        return refusal switch
        {
            null => null,
            WindowsDacl.Refusal.ForeignOwner => ForeignReason(scope),
            _ => WritableReason(scope),
        };
    }

    // The reason of a refusal for the owner of a directory of the rule.
    private static string ForeignReason(WindowsDacl.Scope scope)
    {
        return scope switch
        {
            WindowsDacl.Scope.Park or WindowsDacl.Scope.File => Foreign,
            WindowsDacl.Scope.Parked => ParkedForeign,
            _ => ForeignAncestor,
        };
    }

    // The reason of a refusal for a grant to another account on a directory of the rule.
    private static string WritableReason(WindowsDacl.Scope scope)
    {
        return scope switch
        {
            WindowsDacl.Scope.Park or WindowsDacl.Scope.File => Writable,
            WindowsDacl.Scope.Parked => ParkedWritable,
            _ => ForeignAncestor,
        };
    }

    // Every ancestor of the directory of the park, up to the root, takes the rule of the
    // ancestors of the state directory: another user must not be able to replace the park
    // in it. An ancestor that the group or the others may write to is refused unless it is
    // sticky, the way /tmp is; with the proof of the layer, an ancestor that belongs neither
    // to the user nor to the root is refused too, and so is one whose owner cannot be read.
    // On Windows the DACL tells it: an ancestor is refused when it grants another account a
    // right that replaces the park (see WindowsDacl.Decide: deleting what is in it,
    // deleting it, setting its DACL or taking it; adding to it is no replacing), and when
    // it belongs neither to the user nor to the system. On the root of a local volume the
    // right to delete it does not count: such a root cannot be deleted or renamed (see
    // WindowsDacl.Scope.RootAncestor). No ancestor is a link: the look at the directory
    // refused a link on the way already. Nothing is written here. The answer is the first
    // ancestor refused, or null when every one passes.
    private static string? RefusedAncestor(string full, IStateDirectoryOwner? owner)
    {
        string? current = Path.GetDirectoryName(full);
        while (!string.IsNullOrEmpty(current))
        {
            string? parent = Path.GetDirectoryName(current);
            bool root = string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal);
            if (!IsSafeAncestor(current, root, owner))
            {
                return current;
            }

            if (root)
            {
                break;
            }

            current = parent;
        }

        return null;
    }

    // One ancestor of the directory of the park: no other account may replace the park in
    // it, and it belongs to the user or to the root (to the system on Windows). The root of
    // the path takes the rule of the root of a volume on Windows only when Windows confirms it
    // as the root of a local volume (see IsLocalVolumeRoot).
    private static bool IsSafeAncestor(string ancestor, bool root, IStateDirectoryOwner? owner)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsDacl.Scope scope = root && IsLocalVolumeRoot(ancestor)
                ? WindowsDacl.Scope.RootAncestor
                : WindowsDacl.Scope.Ancestor;
            return WindowsRefusal(ancestor, scope) is null;
        }

        return StateDirectoryGuard.ParentIsSafe(ancestor) &&
            StateDirectoryGuard.BelongsToUserOrRoot(ancestor, owner);
    }

    // Tells whether Windows confirms the root of a whole path as the root of a local volume:
    // the text must have the shape of one (see IsConfirmedVolumeRoot), and the three answers
    // of Windows are asked for it: the volume path of the root, the kind of its drive and,
    // for a drive letter, the device the letter names. A subst drive (Z:\ on C:\folder) is an
    // ordinary folder, a mapped drive lies on another machine: neither is confirmed. Any call
    // that fails is no proof: the root keeps the rule of every ancestor. A subst or remapped
    // letter keeps that strict rule on its root only: the real ancestors of the folder behind
    // it (C:\ and C:\folder for Z:\ on C:\folder) are not walked.
    [SupportedOSPlatform("windows")]
    private static bool IsLocalVolumeRoot(string root)
    {
        string normal = root.Replace('/', '\\');
        if (VolumeRootShape(normal) is VolumeRootKind.None)
        {
            return false;
        }

        try
        {
            string? volumePath = VolumePathName(normal);
            uint driveType = NativeMethods.GetDriveType(normal);
            string? letter = DriveLetter(normal);
            string? dosDevice = letter is null ? null : DosDeviceTarget(letter);
            return IsConfirmedVolumeRoot(normal, volumePath, driveType, dosDevice);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// The decision whether the root of a whole path on Windows is confirmed as the root of a
    /// local volume, on the answers of Windows. The root must have the shape of one: a drive
    /// (C:\), the same through a device path (\\?\C:\, \\.\C:\), or a volume by its name
    /// (\\?\Volume{...}\), with the separator at the end. The volume path of the root must be
    /// the root itself (case-insensitive), its drive fixed or removable, and for a drive letter
    /// the letter must name a device itself (\Device\HarddiskVolume3), never a path (\??\...,
    /// a subst drive) nor a folder on a device (\Device\HarddiskVolume3\some\folder).
    /// A missing answer is no proof.
    /// </summary>
    /// <param name="root">The root of the path.</param>
    /// <param name="volumePath">The answer of GetVolumePathNameW for the root, or null when it failed.</param>
    /// <param name="driveType">The answer of GetDriveTypeW for the root.</param>
    /// <param name="dosDevice">
    /// The first target of QueryDosDeviceW for the drive letter (X:), or null when it failed
    /// or the root names no drive letter.
    /// </param>
    /// <returns>True when the root is confirmed as the root of a local volume.</returns>
    internal static bool IsConfirmedVolumeRoot(string root, string? volumePath, uint driveType, string? dosDevice)
    {
        string normal = root.Replace('/', '\\');
        VolumeRootKind kind = VolumeRootShape(normal);
        if (kind is VolumeRootKind.None ||
            volumePath is null ||
            !string.Equals(volumePath.Replace('/', '\\'), normal, StringComparison.OrdinalIgnoreCase) ||
            driveType is not (DriveFixed or DriveRemovable))
        {
            return false;
        }

        return kind is VolumeRootKind.Volume || IsDeviceTarget(dosDevice);
    }

    // The target of a drive letter names a device itself (\Device\HarddiskVolume3, a trailing
    // separator aside): a raw target (DefineDosDevice with DDD_RAW_TARGET_PATH) may name a
    // folder on a device (\Device\HarddiskVolume3\some\folder), which is no root of a volume.
    private static bool IsDeviceTarget(string? dosDevice)
    {
        const string Prefix = @"\Device\";
        if (dosDevice?.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) is not true)
        {
            return false;
        }

        string name = dosDevice[Prefix.Length..];
        if (name.EndsWith('\\'))
        {
            name = name[..^1];
        }

        return name.Length > 0 && !name.Contains('\\', StringComparison.Ordinal);
    }

    // The shape of the root of a whole path: a drive letter, directly or through a device
    // path, or a volume by its name, always with the separator at the end. The root of a
    // share on the network (\\server\share, \\?\UNC\server\share) is a directory of the
    // server, and any other device path is no proof: neither has the shape.
    private static VolumeRootKind VolumeRootShape(string normal)
    {
        if (!normal.StartsWith(@"\\?\", StringComparison.Ordinal) &&
            !normal.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return IsDriveRoot(normal) ? VolumeRootKind.Drive : VolumeRootKind.None;
        }

        string device = normal[4..];
        if (IsDriveRoot(device))
        {
            return VolumeRootKind.Drive;
        }

        int close = device.IndexOf('}', StringComparison.Ordinal);
        return device.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase) &&
            close > 0 &&
            device[(close + 1)..] is @"\"
            ? VolumeRootKind.Volume
            : VolumeRootKind.None;
    }

    // The drive letter of a root of the shape of a drive, with its colon (C:), or null.
    private static string? DriveLetter(string normal)
    {
        if (IsDriveRoot(normal))
        {
            return normal[..2];
        }

        return normal.Length is 7 && IsDriveRoot(normal[4..]) ? normal[4..6] : null;
    }

    // Tells whether the text is the root of a drive: a letter, a colon and a separator.
    private static bool IsDriveRoot(string root) =>
        root.Length is 3 && char.IsAsciiLetter(root[0]) && root[1] is ':' && root[2] is '\\';

    // The volume path of a path on Windows, or null when the call fails.
    [SupportedOSPlatform("windows")]
    private static string? VolumePathName(string path)
    {
        char[] buffer = new char[NativePathLength];
        if (!NativeMethods.GetVolumePathName(path, buffer, (uint)buffer.Length))
        {
            return null;
        }

        int end = Array.IndexOf(buffer, '\0');
        return end < 0 ? null : new string(buffer, 0, end);
    }

    // The first target of a name of a device on Windows (C: gives \Device\HarddiskVolume3,
    // a subst drive \??\C:\folder), or null when the call fails.
    [SupportedOSPlatform("windows")]
    private static string? DosDeviceTarget(string name)
    {
        char[] buffer = new char[NativePathLength];
        uint length = NativeMethods.QueryDosDevice(name, buffer, (uint)buffer.Length);
        if (length is 0 || length > buffer.Length)
        {
            return null;
        }

        int end = Array.IndexOf(buffer, '\0', 0, (int)length);
        return end <= 0 ? null : new string(buffer, 0, end);
    }

    // The shapes of the root of a whole path that may name a local volume.
    private enum VolumeRootKind
    {
        None,
        Drive,
        Volume,
    }

    // The calls that tell Windows' answer about the root of a volume.
    private static partial class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetVolumePathName(string fileName, [Out] char[] volumePathName, uint bufferLength);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint GetDriveType(string rootPathName);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "QueryDosDeviceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint QueryDosDevice(string deviceName, [Out] char[] targetPath, uint maxLength);
    }

    // Tells whether a directory of the park belongs to the user that runs now: on Windows
    // its owner is the user, read from its security descriptor (the proof of the layer is a
    // number of a Unix system); elsewhere by the rule of the state directory.
    private static bool IsUsersOwn(string directory, IStateDirectoryOwner? owner)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsDacl.BelongsToCurrentUser(directory);
        }

        return StateDirectoryGuard.BelongsToCurrentUser(directory, owner);
    }

    /// <summary>
    /// Tells whether the directory, or the file, belongs to the user that runs now: on
    /// Windows its owner is the user that runs now, read from its security descriptor, the
    /// rule of the directory of the park; elsewhere by the rule of the state directory.
    /// </summary>
    /// <param name="directory">The directory, or the file.</param>
    /// <param name="owner">
    /// The proof that a directory belongs to the user that runs now; without it the mode of
    /// the directory, which only its owner may change, is the proof. Windows does not take
    /// it: the proof is a number of a Unix system.
    /// </param>
    /// <returns>True when the directory belongs to the user that runs now.</returns>
    [CLSCompliant(false)]
    public static bool BelongsToUser(string directory, IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return IsUsersOwn(directory, owner);
    }

    // The whole path, without the separator at the end: the look at a link follows the
    // path when it ends with a separator.
    private static string FullPath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // The directory of the park must be there, be a directory and not be a link, nor lie
    // under one: the look at the state directory and the walk of the repositories are
    // textual, so they must see the real path. A link is looked at first: the look at a
    // directory follows it.
    private static string? DirectoryRefusal(string full)
    {
        if (HasLinkOnTheWay(full))
        {
            return Link;
        }

        if (Directory.Exists(full))
        {
            return null;
        }

        return File.Exists(full) ? NotDirectory : Missing;
    }

    // The directory of the park must neither be the state directory, nor lie inside it,
    // nor hold it: the state of a site holds the secrets of the login.
    private static string? StateRefusal(string full, string state) =>
        IsInside(full, state) || IsInside(state, full) ? StateDirectory : null;

    // Tells whether the path is the directory or lies inside it. Both are whole paths; on
    // Windows the names compare without regard to case. The trace directory of a run is
    // compared with the state directory the same way.
    internal static bool IsInside(string path, string directory)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(path, directory, comparison))
        {
            return true;
        }

        string prefix = Path.EndsInDirectorySeparator(directory)
            ? directory
            : directory + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, comparison);
    }

    // Makes one directory of the park when it is missing, after every look that needs no
    // write has passed: the user alone on Unix. It must not be a link, before the making and
    // after it, and it must still lie inside the directory of the park. A refusal here can
    // only come from another process that changed the path after the first look (or from a
    // failed making of the second directory), and may leave the empty directory made here.
    private static string? Prepare(string parkDir, string directory, IStateDirectoryOwner? owner)
    {
        if (IsLink(directory))
        {
            return ParkedLink;
        }

        if (File.Exists(directory))
        {
            return ParkedNotDirectory;
        }

        bool wasThere = Directory.Exists(directory);
        if (!wasThere)
        {
            CreateOwnerOnly(directory);
        }

        // Another process may have put a link in its place between the look and the
        // making: the path is looked at once more.
        if (IsLink(directory))
        {
            return ParkedLink;
        }

        if (!IsInside(FullPath(directory), parkDir))
        {
            return ParkedOutside;
        }

        // Another user may have made the directory between the look and the making.
        return IsUsersOwn(directory, owner) ? null : ParkedForeign;
    }

    // Makes the directory with the mode of the user alone. The mode is set again after the
    // making, because the mode of a new directory comes out of the umask of the shell. On
    // Windows the directory is made with the protected DACL of the user alone, the one of
    // the state directory.
    private static void CreateOwnerOnly(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            StateDirectoryGuard.CreateUserOnlyOnWindows(directory);
            return;
        }

        Directory.CreateDirectory(directory, OwnerOnly);
        if (IsLink(directory))
        {
            // The mode of a link would be set on what it points at: the caller refuses
            // the link instead.
            return;
        }

        File.SetUnixFileMode(directory, OwnerOnly);
    }

    // The repositories the directory of the park lies in: none is allowed, repositories of
    // their own without a remote are allowed, and every other one is refused. Every
    // ancestor is looked at, not only the nearest: git goes on to the parent when the
    // nearest is no repository to it. Nothing is written here; the kind of the repository
    // comes out when it is allowed.
    private static string? RepositoryRefusal(string full, out string repository)
    {
        repository = ParkDirCheck.NoRepository;
        IReadOnlyList<string> workTrees = GitWorkTree.FindAll(full);
        if (workTrees.Count is 0)
        {
            return null;
        }

        repository = ParkDirCheck.LocalRepository;
        foreach (string workTree in workTrees)
        {
            string? refusal = GitDirectoryRefusal(Path.Combine(workTree, GitWorkTree.EntryName));
            if (refusal is not null)
            {
                return refusal;
            }
        }

        return null;
    }

    // The entry of the work tree must be a directory of its own: a file is a worktree or a
    // submodule, whose repository lies somewhere else, and a link is no proof either. A
    // directory that sends git to a configuration elsewhere may hold a remote there.
    private static string? GitDirectoryRefusal(string gitEntry)
    {
        if (IsLink(gitEntry) || !Directory.Exists(gitEntry))
        {
            return GitFile;
        }

        foreach (string name in _elsewhereNames)
        {
            string path = Path.Combine(gitEntry, name);
            if (IsLink(path) || File.Exists(path) || Directory.Exists(path))
            {
                return Remote;
            }
        }

        string? config = ReadConfig(Path.Combine(gitEntry, ConfigName));
        return config is null || HasRemote(config) ? Remote : null;
    }

    // The text of the configuration of the repository, or null when it is missing, a link,
    // too large or cannot be read: such a configuration may hold a remote.
    private static string? ReadConfig(string path)
    {
        try
        {
            return ReadConfigText(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The configuration cannot be read: it may hold a remote.
            return null;
        }
    }

    // The text of the configuration, read up to one byte over the limit, so that a larger
    // one is seen without being read whole.
    private static string? ReadConfigText(string path)
    {
        if (IsLink(path) || !File.Exists(path))
        {
            return null;
        }

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] buffer = new byte[MaxConfigBytes + 1];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        if (total > MaxConfigBytes)
        {
            return null;
        }

        // Git reads a configuration that starts with the byte order mark of UTF-8 too.
        string text = Encoding.UTF8.GetString(buffer, 0, total);
        return text.Length > 0 && text[0] == ByteOrderMark ? text[1..] : text;
    }

    // Tells whether the configuration may name a remote: a remote section, an include of
    // another file, or a URL key anywhere.
    private static bool HasRemote(string config)
    {
        foreach (string line in config.Split('\n'))
        {
            if (IsRemoteLine(line))
            {
                return true;
            }
        }

        return false;
    }

    // Tells whether one line of the configuration may name a remote: a line that goes on in
    // the next one, a section of a remote, an include, a branch, a URL rewrite or a
    // submodule anywhere in it (git takes several sections on one line), or a key of a URL
    // or of a remote at its start or after the end of a section. The names of the sections
    // and of the keys compare without regard to case, the way git reads them.
    private static bool IsRemoteLine(string line)
    {
        // A line that goes on in the next one: the line scan cannot see what it holds.
        if (line.TrimEnd().EndsWith('\\'))
        {
            return true;
        }

        int open = line.IndexOf('[', StringComparison.Ordinal);
        while (open >= 0)
        {
            ReadOnlySpan<char> section = line.AsSpan(open + 1).TrimStart();
            foreach (string name in _remoteSections)
            {
                if (section.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            open = line.IndexOf('[', open + 1);
        }

        int start = 0;
        while (true)
        {
            string key = KeyOf(line[start..].Trim());
            if (_remoteKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }

            int close = line.IndexOf(']', start);
            if (close < 0)
            {
                return false;
            }

            start = close + 1;
        }
    }

    // The name of the key of a line: what stands before the sign of the value or the
    // first space.
    private static string KeyOf(string line)
    {
        int end = line.IndexOfAny(['=', ' ', '\t']);
        return end < 0 ? line : line[..end];
    }

    // Tells whether the path is a symbolic link or another reparse point: the look does
    // not follow it, so a link that points nowhere is a link too.
    private static bool IsLink(string path)
    {
        FileInfo info = new(path);
        if (info.LinkTarget is not null)
        {
            return true;
        }

        if (!info.Exists && !Directory.Exists(path))
        {
            // Nothing is there: a missing path is no link.
            return false;
        }

        return info.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }
}
