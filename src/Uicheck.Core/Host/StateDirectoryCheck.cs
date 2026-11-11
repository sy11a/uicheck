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
    public static StateDirectoryCheck Ready { get; } = new(StateDirectoryRefusal.None, string.Empty);

    private StateDirectoryCheck(StateDirectoryRefusal refusal, string message)
    {
        Refusal = refusal;
        Message = message;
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
        return new StateDirectoryCheck(refusal, Line(refusal, path));
    }

    // The line of each refusal: one line, the path of the directory at the end.
    private static string Line(StateDirectoryRefusal refusal, string path)
    {
        return refusal switch
        {
            StateDirectoryRefusal.NotOwnerOnly => "state directory is not owner-only: " + path,
            StateDirectoryRefusal.SymbolicLink => "state directory is a symbolic link: " + path,
            StateDirectoryRefusal.ForeignOwner =>
                "state directory does not belong to the current user: " + path,
            StateDirectoryRefusal.Privileged => "refusing to run as root: " + path,
            StateDirectoryRefusal.ForeignParent =>
                "state directory parent is writable by others: " + path,
            _ => "state directory refused: " + path,
        };
    }
}
