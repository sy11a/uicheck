using System.Text;
using Uicheck.Core.Host;

namespace Uicheck.Core.Sites;

/// <summary>
/// The file with the state of the login of a site: the cookies of the user. It is a
/// secret: it belongs to the user alone, and it never reaches an answer, a spill or the
/// log of the host (decision 0002 B4).
/// </summary>
public static class StorageState
{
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
    public static bool Save(HostPaths paths, string json)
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

            if (!OperatingSystem.IsWindows())
            {
                // The file is made for the user alone: another user must not read the
                // cookies of the login, not even between the making and the moving.
                options.UnixCreateMode = OwnerOnly;
            }

            Write(temp, Encoding.UTF8.GetBytes(json), options);

            File.Move(temp, final, overwrite: true);

            if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(final) != OwnerOnly)
            {
                // The file is not the file of the user alone: it is taken away rather than
                // left behind.
                File.Delete(final);
                return false;
            }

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
    public static StorageStateUse TryOpenForUse(HostPaths paths)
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

            if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & ForeignBits) is not UnixFileMode.None)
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

    // Writes the state of the login to the temporary file: the file is closed before it
    // is moved in place.
    private static void Write(string path, byte[] bytes, FileStreamOptions options)
    {
        using FileStream stream = new(path, options);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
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
}
