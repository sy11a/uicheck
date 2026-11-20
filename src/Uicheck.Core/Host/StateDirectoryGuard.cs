using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Uicheck.Core.Sites;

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

    // The number of links the real path of a linked ancestor follows in all, the way Linux
    // follows them in one lookup (MAXSYMLINKS): a chain of links that never ends is no
    // proof at all.
    private const int MaxLinks = 40;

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
    /// Tells whether the process runs as root, or elevated on Windows: a privileged process
    /// writes everywhere, so the owner of the directory cannot be proven, and the host
    /// refuses to run on every system. The caller of the core says it: the core does not ask
    /// the process about itself.
    /// </param>
    /// <param name="owner">
    /// The proof that the directory belongs to the user that runs now: the layer that owns
    /// the process gives it. Without the proof (null) the core falls back on the mode of the
    /// directory, which only its owner may change, and the ancestors are looked at by their
    /// mode alone: the products of uicheck always give the proof. A proof that fails in any
    /// way is no proof: the directory is refused.
    /// </param>
    /// <returns>
    /// The answer of the guard: the directory is ready, or the line the caller prints.
    /// </returns>
    [CLSCompliant(false)]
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

            // A state directory inside a git work tree is refused before anything else,
            // on every system: the state of a site holds the secrets of the login, and a
            // repository would keep them in its history.
            if (InsideGitWorkTree(full))
            {
                return StateDirectoryCheck.Refused(StateDirectoryRefusal.InsideGitWorkTree, full);
            }

            // UICHECK_STATE_DIR is the root of the state of the sites, and the state
            // directory of a site is a directory below it: a state of a login right in the
            // root is the old layout, where the variable named the directory of one site.
            // The command stops on one line rather than run without the login.
            if (File.Exists(StateDirectoryCheck.OldStorageState(full)))
            {
                return StateDirectoryCheck.Refused(StateDirectoryRefusal.OldLayout, full);
            }

            if (OperatingSystem.IsWindows())
            {
                return PrepareWindows(full, isPrivileged);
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

    // The guard on a Windows state directory: Windows keeps the mode of the directory to its
    // own security model. The directory is made when it is missing, with a protected DACL
    // for the user alone. uicheck owns the state directory of a site: one that is there
    // already gets the same DACL, whatever DACL it had, and one that cannot get it is
    // refused. A link (or a junction) is refused before the DACL is set: the DACL would go
    // to the target, a directory uicheck does not own. The owner of the directory is looked
    // at after the DACL is set: the owner may always set the DACL again, so a directory of
    // another user is refused, whatever its DACL says.
    //
    // A race is left: another user who may write in the parent may swap the directory for
    // a link or a junction between the look at the link and the set of the DACL, and the
    // DACL then goes to the target. The look after the set sees a swap that stays, not one
    // that is swapped back. The fix is a handle: open the directory with
    // FILE_FLAG_OPEN_REPARSE_POINT and set the DACL on the handle; it is not done. The
    // default root is not exposed to the race: it is below the local application data of
    // the user, which no other user may write to; only a UICHECK_STATE_DIR in a place others
    // may write to is.
    [SupportedOSPlatform("windows")]
    private static StateDirectoryCheck PrepareWindows(string path, bool isPrivileged)
    {
        // An elevated process writes everywhere, the way root does on Unix: the owner of the
        // directory cannot be proven, so the host refuses to run at all, before anything is
        // made or set.
        if (isPrivileged)
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.Privileged, path);
        }

        DirectoryInfo directory = new(path);
        if (directory.LinkTarget is not null)
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
        }

        if (!directory.Exists)
        {
            // A directory that appears after the look is not one uicheck made: the DACL and
            // the owner are looked at below all the same.
            directory.Create(UserOnlyDirectorySecurity());
        }

        try
        {
            directory.SetAccessControl(UserOnlyDirectorySecurity());
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The DACL of the user alone cannot be set: the directory is not the directory
            // of the user alone.
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.NotOwnerOnly, path);
        }

        // The path is looked at once more: a link or a junction put in its place took the
        // DACL to its target.
        directory.Refresh();
        if (directory.LinkTarget is not null)
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
        }

        if (!WindowsDacl.BelongsToCurrentUser(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignOwner, path);
        }

        return StateDirectoryCheck.Ready;
    }

    // Makes the directory on Windows with the protected DACL of the user alone, the one the
    // state directory gets. The directory of the park makes its directories this way.
    [SupportedOSPlatform("windows")]
    internal static void CreateUserOnlyOnWindows(string path) =>
        new DirectoryInfo(path).Create(UserOnlyDirectorySecurity());

    // The security of the state directory on Windows: a protected DACL, with no
    // inheritance from above, and one rule, full control for the user that runs now, which
    // the files and the directories in it inherit.
    [SupportedOSPlatform("windows")]
    private static DirectorySecurity UserOnlyDirectorySecurity()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User
            ?? throw new UnauthorizedAccessException("the current user has no security identifier");

        DirectorySecurity security = new();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        return security;
    }

    // The guard on a Unix state directory: root, link, ancestors, making, owner, mode.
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

        // Only Linux has the call that reads the owner of a path without following a link:
        // on the other Unix systems (macOS) the owner cannot be read, and every directory
        // would be refused as foreign. The line says why instead.
        if (!OperatingSystem.IsLinux())
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.UnsupportedSystem, path);
        }

        // A link is refused before the directory is looked at: the look follows the link,
        // and a link that points nowhere would pass for a directory that is missing.
        if (IsSymbolicLink(path))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
        }

        // The way to the directory is looked at: every ancestor of it, and every
        // component of it that is missing.
        StateDirectoryCheck? way = CheckTheWay(path, owner);
        if (way is not null)
        {
            return way;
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

    // Tells whether the state directory is inside a git work tree: the walk goes up from
    // the directory to the root of the path, and a directory with the entry of a git work
    // tree in it ends the walk.
    private static bool InsideGitWorkTree(string path) =>
        GitWorkTree.Find(path) is not null;

    // The way to the state directory: every ancestor of it is looked at, the way
    // OpenSSH looks at them under StrictModes, and every component of it that is
    // missing is made alone, from the top down, and looked at right after it was
    // made. The ancestors are looked at once more at the end: the making of the
    // components may have changed the way, and another user may have changed it too.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryCheck? CheckTheWay(string path, IStateDirectoryOwner? owner)
    {
        return CheckAncestors(path, owner)
            ?? MakeMissingComponents(path, owner)
            ?? CheckAncestors(path, owner);
    }

    // Every ancestor of the state directory is looked at, the way OpenSSH looks at them
    // under StrictModes: another user must not be able to replace the directory of the
    // host in it. The walk goes up from the directory to the root of the path.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryCheck? CheckAncestors(string path, IStateDirectoryOwner? owner)
    {
        string? current = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(current))
        {
            StateDirectoryCheck? refused = CheckAncestorWhenThere(current, path, owner);
            if (refused is not null)
            {
                return refused;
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

    // The look at an ancestor of the state directory that is there: an ancestor that is
    // missing is made with the way, and it is looked at then.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryCheck? CheckAncestorWhenThere(
        string ancestor,
        string path,
        IStateDirectoryOwner? owner)
    {
        if (!Directory.Exists(ancestor) && !IsSymbolicLink(ancestor))
        {
            // The ancestor is missing: it is made with the way, and it is looked at
            // right after it was made.
            return null;
        }

        return CheckAncestor(ancestor, path, owner);
    }

    // The ancestor of the state directory must be a place where the directory of the
    // host cannot be replaced by another user: it must not be writable by the group
    // or by the others, unless it is sticky, the way /tmp is, and it must belong to
    // the root or to the user that runs now.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryCheck? CheckAncestor(
        string ancestor,
        string path,
        IStateDirectoryOwner? owner)
    {
        // A link is looked at before the mode: the look at the mode follows the link, and
        // a link that points nowhere would be refused for a reason it does not have.
        if (IsSymbolicLink(ancestor))
        {
            return CheckLinkAncestor(ancestor, path, owner);
        }

        if (!ParentIsSafe(ancestor))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParent, path);
        }

        return BelongsToUserOrRoot(ancestor, owner)
            ? null
            : StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParentOwner, path);
    }

    // The look at an ancestor of the state directory that is a link. It is allowed when
    // the link itself belongs to the root or to the user that runs now, which the proof
    // reads without following it, and when the directory it points at belongs to them as
    // well: that directory is the real parent of the state directory.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryCheck? CheckLinkAncestor(
        string ancestor,
        string path,
        IStateDirectoryOwner? owner)
    {
        if (!BelongsToUserOrRoot(ancestor, owner))
        {
            return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParentOwner, path);
        }

        StateDirectoryRefusal? refusal = LinkRefusal(ancestor, owner);
        if (refusal is null)
        {
            return null;
        }

        return StateDirectoryCheck.Refused(refusal.Value, path);
    }

    // The link among the ancestors: the directory at the end of it is the real parent
    // of the state directory, so it must belong to the root or to the user that runs
    // now, and it must not let other users in. The link is resolved on disk, the way the
    // system resolves it: a ".." in a target leaves the real directory the link is in,
    // not the directory its text names. A link that points nowhere is no proof at all:
    // another user may fill the hole it leaves in the path. Every link on the way is
    // looked at too: another user must not be able to put a link of their own in its
    // place.
    [SupportedOSPlatform("linux")]
    private static StateDirectoryRefusal? LinkRefusal(string link, IStateDirectoryOwner? owner)
    {
        List<string> followed = [];
        string? real;
        try
        {
            real = RealPath(link, followed);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A link on the way cannot be read: it is no proof at all.
            return StateDirectoryRefusal.ForeignParentOwner;
        }

        if (real is null || !Directory.Exists(real))
        {
            // The chain of the links never ends, or the link points nowhere.
            return StateDirectoryRefusal.ForeignParentOwner;
        }

        foreach (string hop in followed)
        {
            if (!BelongsToUserOrRoot(hop, owner))
            {
                return StateDirectoryRefusal.ForeignParentOwner;
            }

            StateDirectoryRefusal? around = RealAncestorsRefusal(hop, owner);
            if (around is not null)
            {
                return around;
            }
        }

        if (!BelongsToUserOrRoot(real, owner))
        {
            return StateDirectoryRefusal.ForeignParentOwner;
        }

        if (!ParentIsSafe(real))
        {
            return StateDirectoryRefusal.ForeignParent;
        }

        // The way to the real directory is looked at too: the ancestors of its real path,
        // with no link left in it, are the real way to the state directory.
        return RealAncestorsRefusal(real, owner);
    }

    // The ancestors of a real path, a path with no link among its ancestors: the target of
    // a link may lie below a directory of another user, or one that others may write to,
    // and the lexical walk never sees it.
    private static StateDirectoryRefusal? RealAncestorsRefusal(string real, IStateDirectoryOwner? owner)
    {
        string? current = Path.GetDirectoryName(real);
        while (!string.IsNullOrEmpty(current))
        {
            if (!BelongsToUserOrRoot(current, owner))
            {
                return StateDirectoryRefusal.ForeignParentOwner;
            }

            if (!ParentIsSafe(current))
            {
                return StateDirectoryRefusal.ForeignParent;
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

    // The real path of a directory, the way realpath(3) gives it: every link in it is
    // followed, from the root down, and a step up leaves the real directory it is in. The
    // target of a link is taken as text and walked part by part on disk, never made whole
    // first. Every link it follows is added to the list, by its real path. A chain of links
    // longer than the guard follows gives no path at all.
    [SupportedOSPlatform("linux")]
    private static string? RealPath(string path, List<string> followed)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetPathRoot(full) ?? "/";
        Stack<string> pending = new();
        PushParts(pending, full);
        string real = root;
        int hops = 0;
        while (pending.Count > 0)
        {
            string part = pending.Pop();
            if (part is ".")
            {
                continue;
            }

            if (part is "..")
            {
                real = Path.GetDirectoryName(real) ?? root;
                continue;
            }

            string next = Path.Combine(real, part);
            string? target = new FileInfo(next).LinkTarget;
            if (target is null)
            {
                real = next;
                continue;
            }

            if (++hops > MaxLinks)
            {
                return null;
            }

            followed.Add(next);

            // The walk runs on Linux alone (PrepareUnix refuses every other system before
            // the way is looked at): there a target that starts at the root is fully
            // qualified, and no other target is read from anywhere but the link's directory.
            if (Path.IsPathFullyQualified(target))
            {
                real = root;
            }

            PushParts(pending, target);
        }

        return real;
    }

    // Pushes the parts of a path from the last to the first, so that the stack gives the
    // first one first.
    private static void PushParts(Stack<string> pending, string path)
    {
        string[] parts = path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (int index = parts.Length - 1; index >= 0; index--)
        {
            pending.Push(parts[index]);
        }
    }

    // The components of the path of the state directory that are missing, from the top
    // down: the walk goes up from the directory until a component that is there, and
    // the ones that are missing are the way down to it.
    private static List<string> MissingComponents(string path)
    {
        List<string> missing = [];
        string? current = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current) || IsSymbolicLink(current))
            {
                // The way up is there: the components below it are the missing ones.
                break;
            }

            missing.Add(current);

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        missing.Reverse();
        return missing;
    }

    // The missing components of the path are made one at a time, from the top down:
    // another user may make one of them in the moment between the look and the
    // making, so every one of them is looked at again right after it was made.
    private static StateDirectoryCheck? MakeMissingComponents(
        string path,
        IStateDirectoryOwner? owner)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model: the
            // platform makes the components.
            return null;
        }

        foreach (string component in MissingComponents(path))
        {
            // The component is made with the mode of the user alone: the mode of a new
            // directory comes out of the umask of the shell.
            bool wasThere = Directory.Exists(component);
            Directory.CreateDirectory(component, OwnerOnly);

            // The component must belong to the user that runs now: another user may
            // have made it in the moment between the look and the making.
            if (!BelongsToCurrentUser(component, owner))
            {
                return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParentOwner, path);
            }

            // The proof of the core follows a link: the component is looked at once
            // more.
            if (IsSymbolicLink(component))
            {
                return StateDirectoryCheck.Refused(StateDirectoryRefusal.SymbolicLink, path);
            }

            if (!wasThere)
            {
                // The mode of a new directory comes out of the umask of the shell: it
                // is set again, and it is the mode of the user alone.
                File.SetUnixFileMode(component, OwnerOnly);
            }

            // Another user must not be able to replace what is under the component.
            if (IsWritableByOthers(component))
            {
                return StateDirectoryCheck.Refused(StateDirectoryRefusal.ForeignParent, path);
            }
        }

        return null;
    }

    // Tells whether the directory lets the group or the others write in it.
    private static bool IsWritableByOthers(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return false;
        }

        UnixFileMode mode;
        try
        {
            mode = File.GetUnixFileMode(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The mode cannot be read: the directory is not ours to look at.
            return true;
        }

        return mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
    }

    // Tells whether the parent of the state directory is a safe place for it: a parent
    // that other users may write to is only safe when it is sticky, the way /tmp is. The
    // ancestors of the directory of the park take the same rule.
    internal static bool ParentIsSafe(string parent)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return true;
        }

        UnixFileMode mode;
        try
        {
            mode = File.GetUnixFileMode(parent);
        }
        catch (FileNotFoundException)
        {
            // A parent that is not there is no proof: the callers look only at parents
            // that are there, and the missing ones are made and looked at on their own.
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            // A parent that is not there is no proof.
            return false;
        }

        bool writable = mode.HasFlag(UnixFileMode.GroupWrite) || mode.HasFlag(UnixFileMode.OtherWrite);
        bool sticky = mode.HasFlag(UnixFileMode.StickyBit);
        return !writable || sticky;
    }

    // Tells whether the path belongs to the user that runs now or to the root: another
    // user may replace the state directory in it. The ancestors of the directory of the
    // park take the same rule.
    internal static bool BelongsToUserOrRoot(string path, IStateDirectoryOwner? owner)
    {
        if (owner is null)
        {
            // Without the proof of the layer the core cannot read the owner of the
            // path: the mode of the path is what the guard has.
            return true;
        }

        uint? ownerOfPath;
        try
        {
            ownerOfPath = owner.OwnerOf(path);
        }
        catch (Exception exception) when (exception is not null)
        {
            // The filter takes every exception of the proof, so that the failure never
            // leaves the guard: the path is refused instead.
            return false;
        }

        if (ownerOfPath is null)
        {
            // The owner of the path could not be read: the path cannot be proven to
            // be a place of the user.
            return false;
        }

        return ownerOfPath is 0 || ownerOfPath == owner.CurrentUser;
    }

    // Tells whether the directory belongs to the user that runs now. The directory of the
    // park takes the same rule.
    internal static bool BelongsToCurrentUser(string path, IStateDirectoryOwner? owner)
    {
        if (owner is not null)
        {
            // The layer that owns the process proves the ownership: only it knows what
            // the process may do. A proof that fails in any way is no proof: the
            // directory is not ours to look at.
            try
            {
                uint? ownerOfPath = owner.OwnerOf(path);
                return ownerOfPath is not null && ownerOfPath == owner.CurrentUser;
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
