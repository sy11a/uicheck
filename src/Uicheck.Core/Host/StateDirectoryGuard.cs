namespace Uicheck.Core.Host;

/// <summary>
/// The state directory of a site: it belongs to the user alone, and the host refuses to
/// run when it does not (decision 0002 B4).
/// </summary>
public static class StateDirectoryGuard
{
    // The mode of a directory that belongs to the user alone.
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The bits that let another user into the directory.
    private const UnixFileMode ForeignBits =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>
    /// Prepares the state directory: it creates it with owner-only permissions when it is
    /// missing.
    /// </summary>
    /// <param name="path">The state directory of the site.</param>
    /// <returns>
    /// True when the directory is ready and belongs to the user alone; false when it exists
    /// with bits for the group or for others.
    /// </returns>
    public static bool Prepare(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!Directory.Exists(path))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
                return true;
            }

            Directory.CreateDirectory(path, OwnerOnly);
            RestrictToOwner(path);
        }
        else if (OperatingSystem.IsWindows())
        {
            return true;
        }

        // The mode is looked at every time, also right after the directory was made: the
        // owner-only mode is what keeps the channel of the host private, and another
        // user may have made the directory between the look and the making.
        try
        {
            return (File.GetUnixFileMode(path) & ForeignBits) is UnixFileMode.None;
        }
        catch (IOException)
        {
            // The mode cannot be read: the host does not run on a directory it cannot
            // look at.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // The mode cannot be read: the host does not run on a directory it cannot
            // look at.
            return false;
        }
    }

    // The mode of the directory that was just made: the user alone.
    private static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, OwnerOnly);
        }
        catch (IOException)
        {
            // The mode of the directory is what the call above gave it.
        }
        catch (UnauthorizedAccessException)
        {
            // The mode of the directory is what the call above gave it.
        }
    }
}
