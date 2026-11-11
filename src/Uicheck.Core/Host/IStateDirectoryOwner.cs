namespace Uicheck.Core.Host;

/// <summary>
/// The owner of a directory: the proof that the directory belongs to the user that runs
/// now (decision 0002 B4). The core does not ask the process about itself: the layer
/// that owns the process reads the owner and gives it to the guard.
/// </summary>
[CLSCompliant(false)]
public interface IStateDirectoryOwner
{
    /// <summary>
    /// The owner of the path: the user that owns it. The proof does not follow a link,
    /// so the owner of a link is the owner of the link itself. Null when the owner could
    /// not be read: that is no proof.
    /// </summary>
    /// <param name="path">The path of the directory.</param>
    /// <returns>
    /// The number of the user that owns the path, or null when the owner could not be
    /// read.
    /// </returns>
    [CLSCompliant(false)]
    uint? OwnerOf(string path);

    /// <summary>
    /// The user that runs now: the effective user of the process.
    /// </summary>
    [CLSCompliant(false)]
    uint CurrentUser { get; }
}
