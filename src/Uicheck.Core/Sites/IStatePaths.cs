namespace Uicheck.Core.Sites;

/// <summary>
/// The paths of the state of a site: the places the state of the login lives in. The
/// host and the sites share this little contract, so that neither of them needs the
/// other (decision 0002 B4).
/// </summary>
public interface IStatePaths
{
    /// <summary>
    /// The file with the state of the login of the site: the cookies of the user.
    /// </summary>
    string StorageStatePath { get; }
}
