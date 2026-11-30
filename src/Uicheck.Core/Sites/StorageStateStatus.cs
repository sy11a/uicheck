namespace Uicheck.Core.Sites;

/// <summary>
/// The state of the file with the login of a site.
/// </summary>
public enum StorageStateStatus
{
    /// <summary>
    /// There is no file: the site was never signed in to.
    /// </summary>
    None,

    /// <summary>
    /// The file is there and it belongs to the user alone.
    /// </summary>
    Ready,

    /// <summary>
    /// The file is there, but another user may read it: it is not used at all.
    /// </summary>
    Refused,
}
