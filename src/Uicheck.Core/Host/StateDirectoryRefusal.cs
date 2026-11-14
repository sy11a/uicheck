namespace Uicheck.Core.Host;

/// <summary>
/// Why the guard refuses the state directory of a site (decision 0002 B4).
/// </summary>
public enum StateDirectoryRefusal
{
    /// <summary>
    /// The directory is ready: it belongs to the user alone.
    /// </summary>
    None,

    /// <summary>
    /// The directory has bits for the group or for others.
    /// </summary>
    NotOwnerOnly,

    /// <summary>
    /// The path of the directory is a symbolic link.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// The directory belongs to another user.
    /// </summary>
    ForeignOwner,

    /// <summary>
    /// The process runs as root: the owner of the directory cannot be proven.
    /// </summary>
    Privileged,

    /// <summary>
    /// The parent of the directory may be changed by other users.
    /// </summary>
    ForeignParent,

    /// <summary>
    /// The parent of the directory belongs to another user.
    /// </summary>
    ForeignParentOwner,

    /// <summary>
    /// The directory is inside a git work tree: the state of a site is not a file of a
    /// repository.
    /// </summary>
    InsideGitWorkTree,

    /// <summary>
    /// The directory could not be looked at: the host does not run on it.
    /// </summary>
    Unexpected,

    /// <summary>
    /// The parent of the directory holds the state of a login: UICHECK_STATE_DIR named the
    /// state directory of one site before it became the root of the state of the sites.
    /// </summary>
    OldLayout,

    /// <summary>
    /// The system is neither Linux nor Windows: the owner of a path cannot be read, so the
    /// directory cannot be proven to belong to the user.
    /// </summary>
    UnsupportedSystem,
}
