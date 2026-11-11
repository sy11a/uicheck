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

    // The bits of the mode that the mode of a file carries.
    private const UnixFileMode PermissionBits =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>
    /// Prepares the state directory: it creates it with owner-only permissions when it is
    /// missing, and it refuses it when it is not the directory of the user alone.
    /// </summary>
    /// <param name="path">The state directory of the site.</param>
    /// <param name="isPrivileged">
    /// Tells whether the process runs as root: a privileged process writes everywhere, so
    /// the owner of the directory cannot be proven. The caller of the core says it: the
    /// core does not ask the process about itself.
    /// </param>
    /// <returns>
    /// The answer of the guard: the directory is ready, or the line the caller prints.
    /// </returns>
    public static StateDirectoryCheck Prepare(string path, bool isPrivileged) =>
        Prepare(path, isPrivileged, owner: null);

    /// <summary>
    /// Prepares the state directory: it creates it with owner-only permissions when it is
    /// missing, and it refuses it when it is not the directory of the user alone.
    /// </summary>
    /// <param name="path">
    /// The state directory of the site. The guard takes the whole path of it: a
    /// separator at the end is taken away, so that a link at the end of the path is
    /// seen as a link.
    /// </param>
    /// <param name="isPrivileged">
    /// Tells whether the process runs as root: a privileged process writes everywhere, so
    /// the owner of the directory cannot be proven. The caller of the core says it: the
    /// core does not ask the process about itself.
    /// </param>
    /// <param name="owner">
    /// The proof that the directory belongs to the user that runs now: the layer that owns
    /// the process gives it. Without the proof the core falls back on the mode of the
    /// directory, which only its owner may change. A proof that fails in any way is no
    /// proof: the directory is refused.
    /// </param>
    /// <returns>
    /// The answer of the guard: the directory is ready, or the line the caller prints.
    /// </returns>
    public static StateDirectoryCheck Prepare(
        string path,
        bool isPrivileged,
        IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The path of the state directory is the whole path, without the separator at
        // the end: the look at a link follows the path when it ends with a separator, so
        // a link would pass for the directory itself. The path is taken as it is here
        // too, so that a caller of the core does not have to normalise it.
        string full = path;

        try
        {
            full = HostPaths.NormaliseStateDirectory(path);

            if (OperatingSystem.IsWindows())
            {
                // Windows keeps the mode of the directory to its own security model: the
                // directory is made when it is missing, and it is ready.
                if (!Directory.Exists(full))
                {
                    Directory.CreateDirectory(full);
                }

                return StateDirectoryCheck.Ready;
            }

            // The rest of the guard is Unix only.
            return PrepareUnix(full, isPrivileged, owner);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory could not be looked at: the host does not run on a directory
            // it cannot look at.
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.Unexpected, full);
        }
    }

    // The guard on a Unix state directory: root, link, parent, making, owner, mode.
    private static StateDirectoryCheck PrepareUnix(
        string path,
        bool isPrivileged,
        IStateDirectoryOwner? owner)
    {
        // A privileged process writes everywhere: the owner of the directory cannot be
        // proven, so the host refuses to run at all.
        if (isPrivileged)
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.Privileged, path);
        }

        // A link is refused before the directory is looked at: the look follows the link,
        // and a link that points nowhere would pass for a directory that is missing.
        if (IsSymbolicLink(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
        }

        // The parent of the directory must not be a place where another user may replace
        // the directory of the host.
        if (!ParentIsSafe(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParent, path);
        }

        // The directory is made when it is missing: the host needs a place of its own.
        if (!Directory.Exists(path))
        {
            CreateOwnerOnly(path);
        }

        // The owner of the directory is the user that runs now. The proof of the owner
        // does not depend on the mode of the directory, so another user cannot win a race
        // with it.
        if (!BelongsToCurrentUser(path, owner))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignOwner, path);
        }

        // The proof of the core follows a link: the path is looked at once more.
        if (IsSymbolicLink(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
        }

        // The mode is looked at every time, also right after the directory was made: the
        // owner-only mode is what keeps the channel of the host private, and another
        // user may have made the directory between the look and the making.
        if (!IsOwnerOnly(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.NotOwnerOnly, path);
        }

        return StateDirectoryCheck.Ready;
    }

    // Tells whether the directory has no bits for the group or for others.
    private static bool IsOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return true;
        }

        return (File.GetUnixFileMode(path) & ForeignBits) is UnixFileMode.None;
    }

    // Tells whether the path of the state directory is a symbolic link: the look at a
    // link does not follow it, so a link that points nowhere is a link too. The parents
    // of the path may be links: they are not the state directory itself.
    private static bool IsSymbolicLink(string path) =>
        new DirectoryInfo(path).LinkTarget is not null;

    // Tells whether the parent of the state directory is a safe place for it: a parent
    // that other users may write to is only safe when it is sticky, the way /tmp is.
    private static bool ParentIsSafe(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return true;
        }

        string? parent = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(parent))
        {
            // The state directory is the root of the path: it has no parent.
            return true;
        }

        UnixFileMode mode;
        try
        {
            mode = File.GetUnixFileMode(parent);
        }
        catch (FileNotFoundException)
        {
            // The parent is made with the directory: it belongs to the user.
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // The parent is made with the directory: it belongs to the user.
            return true;
        }

        bool writable = mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
        bool sticky = mode.HasFlag(UnixFileMode.StickyBit);
        return !writable || sticky;
    }

    // Tells whether the directory belongs to the user that runs now.
    private static bool BelongsToCurrentUser(string path, IStateDirectoryOwner? owner)
    {
        if (owner is not null)
        {
            // The layer that owns the process proves the ownership: only it knows what
            // the process may do. A proof that fails in any way is no proof: the
            // directory is not ours to look at.
            try
            {
                return owner.BelongsToCurrentUser(path);
            }
            catch (Exception exception) when (exception is not null)
            {
                // The filter takes every exception of the proof, so that the failure
                // never leaves the guard: the directory is refused instead.
                return false;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return true;
        }

        // The core does not ask the process about itself: without the proof of the layer
        // the mode of the directory is what proves the ownership, because only the owner
        // of a directory may change it. The mode is set to what it is, so the proof does
        // not change the directory.
        UnixFileMode mode;
        try
        {
            mode = File.GetUnixFileMode(path);
        }
        catch (UnauthorizedAccessException)
        {
            // The mode cannot be read: the directory is not ours to look at.
            return false;
        }

        try
        {
            File.SetUnixFileMode(path, mode & PermissionBits);
        }
        catch (UnauthorizedAccessException)
        {
            // Only the owner of a directory may change it: the directory is not ours.
            return false;
        }

        return true;
    }

    // Makes the directory of the host: the user alone. The mode is set again after the
    // making, because the mode of a new directory comes out of the umask of the shell.
    private static void CreateOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return;
        }

        Directory.CreateDirectory(path, OwnerOnly);
        File.SetUnixFileMode(path, OwnerOnly);
    }
}
