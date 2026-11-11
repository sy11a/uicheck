namespace Uicheck.Core.Host;

/// <summary>
/// The proof that a directory belongs to the user that runs now (decision 0002 B4).
/// The core does not ask the process about itself: the layer that owns the process
/// proves the ownership and gives the proof to the guard.
/// </summary>
public interface IStateDirectoryOwner
{
    /// <summary>
    /// Tells whether the directory belongs to the user that runs now.
    /// </summary>
    /// <param name="path">The path of the directory.</param>
    /// <returns>
    /// True when the directory belongs to the current user; false when it belongs to
    /// another user or when the proof itself failed.
    /// </returns>
    bool BelongsToCurrentUser(string path);
}
