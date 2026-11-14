using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The answer of the guard on the state directory: the directory is ready, or the line the
/// caller prints when the host does not run on it (decision 0002 B4).
/// </summary>
public sealed record StateDirectoryCheck
{
    /// <summary>
    /// The answer when the state directory is ready for the host.
    /// </summary>
    public static StateDirectoryCheck Ready { get; } = new(StateDirectoryRefusal.None, string.Empty, ExitCode.Ok);

    private StateDirectoryCheck(StateDirectoryRefusal refusal, string message, ExitCode code)
    {
        Refusal = refusal;
        Message = message;
        Code = code;
    }

    /// <summary>
    /// Why the directory was refused, or None when it is ready.
    /// </summary>
    public StateDirectoryRefusal Refusal { get; }

    /// <summary>
    /// The line the caller prints when the directory is refused; empty when it is ready.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// The exit code the caller gives when the directory is refused: the usage code for a
    /// state directory inside a git work tree, and the unavailable code for the other
    /// refusals (decision 0002 B4).
    /// </summary>
    public ExitCode Code { get; }

    /// <summary>
    /// Tells whether the state directory is ready for the host.
    /// </summary>
    public bool IsReady => Refusal is StateDirectoryRefusal.None;

    /// <summary>
    /// The answer when the state directory is refused.
    /// </summary>
    /// <param name="refusal">Why the directory is refused.</param>
    /// <param name="path">The path of the state directory.</param>
    /// <returns>The answer of the guard, with the line the caller prints.</returns>
    public static StateDirectoryCheck Refused(StateDirectoryRefusal refusal, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new StateDirectoryCheck(refusal, Line(refusal, path), CodeOf(refusal));
    }

    // The exit code of each refusal: a state directory inside a git work tree is a wrong
    // place for the state of a site, and the other refusals are a site that is not there.
    private static ExitCode CodeOf(StateDirectoryRefusal refusal) =>
        refusal is StateDirectoryRefusal.InsideGitWorkTree ? ExitCode.Usage : ExitCode.Unavailable;

    // The line of each refusal: one line, the path of the directory at the end.
    private static string Line(StateDirectoryRefusal refusal, string path)
    {
        return refusal switch
        {
            StateDirectoryRefusal.NotOwnerOnly => "state directory is not owner-only: " + path,
            StateDirectoryRefusal.SymbolicLink => "state directory is a symbolic link: " + path,
            StateDirectoryRefusal.ForeignOwner =>
                "state directory does not belong to the current user: " + path,
            StateDirectoryRefusal.Privileged => "refusing to run as root or elevated: " + path,
            StateDirectoryRefusal.ForeignParent =>
                "state directory parent is writable by others: " + path,
            StateDirectoryRefusal.ForeignParentOwner =>
                "state directory parent belongs to another user: " + path,
            StateDirectoryRefusal.InsideGitWorkTree =>
                "state directory is inside a git work tree: " + path,
            StateDirectoryRefusal.OldLayout =>
                "UICHECK_STATE_DIR is now a root: move " + OldStorageState(path) + " into " + path + Path.DirectorySeparatorChar,
            StateDirectoryRefusal.UnsupportedSystem => "state directory checks need Linux or Windows",
            _ => "state directory refused: " + path,
        };
    }

    /// <summary>
    /// The state of a login in the old layout: directly in the parent of the state
    /// directory of the site, where UICHECK_STATE_DIR named the state directory of one site.
    /// </summary>
    /// <param name="path">The state directory of the site.</param>
    /// <returns>The path the state of the login of the old layout is at.</returns>
    public static string OldStorageState(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.Combine(Path.GetDirectoryName(path) ?? path, HostPaths.StorageStateFileName);
    }
}
