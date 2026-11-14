using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Uicheck.Core.Sites;

/// <summary>
/// The file with the state of the login of a site: the cookies of the user. It is a
/// secret: it belongs to the user alone, and it never reaches an answer, a spill or the
/// log of the host (decision 0002 B4).
/// </summary>
public static partial class StorageState
{
    // The flags of the open of the state directory for its sync on Linux: read only, and
    // closed on exec (O_RDONLY | O_CLOEXEC, the same on x64 and arm64).
    // O_DIRECTORY is not among the flags: its value depends on the architecture (0x10000
    // on x64, 0x4000 on arm64, where 0x10000 is O_DIRECT), and the core has no rule that
    // lets it ask the process for its architecture.
    private const int ReadOnlyCloseOnExec = 0x80000;

    // The bits that let another user into the file.
    private const UnixFileMode ForeignBits =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    // The mode of a file that belongs to the user alone.
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Saves the state of the login of a site. The file is made for the user alone, and it
    /// is moved in place at the end, so that a reader never sees half of it.
    /// </summary>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="json">The state of the login, as JSON.</param>
    /// <returns>True when the state was saved; false when it could not be saved.</returns>
    public static bool Save(IStatePaths paths, string json)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(json);

        string final = paths.StorageStatePath;
        string temp = final + ".new-" + Path.GetRandomFileName();
        try
        {
            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            if (OperatingSystem.IsWindows())
            {
                // The file is made with the DACL of the user alone already on it, before
                // any byte is written: the cookies never sit under the DACL the file would
                // inherit, not even between the making and the moving.
                WriteUserOnly(temp, bytes);
            }
            else
            {
                // The file is made for the user alone: another user must not read the
                // cookies of the login, not even between the making and the moving.
                options.UnixCreateMode = OwnerOnly;
                Write(temp, bytes, options);
            }

            File.Move(temp, final, overwrite: true);

            // The mode is looked at before the sync: a file that is not the file of the user
            // alone is taken away rather than left behind, whatever the sync says.
            if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(final) != OwnerOnly)
            {
                File.Delete(final);
                return false;
            }

            // The rename is in the directory: the directory is synced too, so the new state
            // survives a crash of the machine.
            SyncDirectory(Path.GetDirectoryName(final) ?? final);

            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            TryDelete(temp);
            return false;
        }
    }

    /// <summary>
    /// Opens the state of the login of a site for use. The file must belong to the user
    /// alone: a file that another user may read is not used at all.
    /// </summary>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <returns>
    /// The answer of the reader: the state of the login, or the line the caller prints.
    /// </returns>
    public static StorageStateUse TryOpenForUse(IStatePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        string path = paths.StorageStatePath;
        try
        {
            FileInfo info = new(path);
            if (info.LinkTarget is not null)
            {
                // The file is a link: it may point at a file of another user.
                return StorageStateUse.Refused(path);
            }

            if (!info.Exists)
            {
                return StorageStateUse.None;
            }

            if (OperatingSystem.IsWindows())
            {
                return ReadUserOnlyOnWindows(path);
            }

            if ((File.GetUnixFileMode(path) & ForeignBits) is not UnixFileMode.None)
            {
                // The file has bits for the group or for others.
                return StorageStateUse.Refused(path);
            }

            return StorageStateUse.Ready(File.ReadAllText(path));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The file cannot be read: there is no login to use.
            return StorageStateUse.None;
        }
    }

    // Reads the state of the login on Windows: the file is opened, and its owner and its
    // DACL are read on the handle before a byte of it is: the owner must be the user that
    // runs now, and no other account may change it, by the rule of a file of the park (see
    // WindowsDacl.Decide). What the path showed may have been swapped since the look at the
    // link: the handle is the file that is read. A DACL that cannot be read, or holds an
    // entry the rule cannot weigh, is refused.
    [SupportedOSPlatform("windows")]
    private static StorageStateUse ReadUserOnlyOnWindows(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        bool refused;
        try
        {
            refused = WindowsDacl.Check(stream) is not null;
        }
        catch (Exception exception) when (exception is not null)
        {
            // A rule that fails in any way is no proof: the file is refused.
            refused = true;
        }

        if (refused)
        {
            return StorageStateUse.Refused(path);
        }

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return StorageStateUse.Ready(reader.ReadToEnd());
    }

    // The security of the file of the login on Windows: a protected DACL, with no
    // inheritance, and one rule, full control for the user that runs now.
    [SupportedOSPlatform("windows")]
    private static FileSecurity UserOnlyFileSecurity()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User
            ?? throw new UnauthorizedAccessException("the current user has no security identifier");

        FileSecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }

    // Writes the state of the login to the temporary file: the file is closed before it
    // is moved in place.
    private static void Write(string path, byte[] bytes, FileStreamOptions options)
    {
        using FileStream stream = new(path, options);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // Writes the state of the login to the temporary file on Windows: the file is made with
    // the protected DACL of the user alone in one call, so no byte is ever written under
    // another DACL. The file is closed before it is moved in place.
    [SupportedOSPlatform("windows")]
    private static void WriteUserOnly(string path, byte[] bytes)
    {
        using FileStream stream = new FileInfo(path).Create(
            FileMode.CreateNew,
            FileSystemRights.FullControl,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.None,
            UserOnlyFileSecurity());
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // Syncs the directory after the rename on Linux: the directory is opened read only and
    // synced. A sync that fails is a state that may not survive: it is not saved. The other
    // systems keep the rename to their own file system. A libc that does not load by
    // that name, or lacks the calls (musl), is a sync that fails, not a crash of the command.
    private static void SyncDirectory(string directory)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            SyncDirectoryOnLinux(directory);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new IOException("the state directory could not be synced", exception);
        }
    }

    // Opens the state directory as a directory, syncs it and closes it.
    private static void SyncDirectoryOnLinux(string directory)
    {
        int descriptor = NativeMethods.Open(directory, ReadOnlyCloseOnExec);
        if (descriptor < 0)
        {
            throw new IOException("the state directory could not be opened");
        }

        try
        {
            if (NativeMethods.Fsync(descriptor) is not 0)
            {
                throw new IOException("the state directory could not be synced");
            }
        }
        finally
        {
            _ = NativeMethods.Close(descriptor);
        }
    }

    // Takes the temporary file away: the file of the state of the login is only ever left
    // when it is whole and when it belongs to the user alone.
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The temporary file stays: it is in a directory of the user alone, and it
            // holds the state of a login that was never saved.
        }
    }

    // The calls of the sync of the state directory on Linux.
    private static partial class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int Open(string path, int flags);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
        internal static partial int Fsync(int descriptor);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
        internal static partial int Close(int descriptor);
    }
}
