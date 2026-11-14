namespace Uicheck.Core.Park;

/// <summary>
/// The answer of the guard on the directory of the park: the two directories it prepared
/// and the kind of the repository it lies in, or the reason it was refused. The reason is a
/// fixed short phrase: it never carries the text of a journal or of a page (decision 0002
/// B8).
/// </summary>
public sealed record ParkDirCheck
{
    /// <summary>
    /// The repository of a directory of the park that lies in no git work tree.
    /// </summary>
    public const string NoRepository = "none";

    /// <summary>
    /// The repository of a directory of the park that lies in a git work tree with no
    /// remote.
    /// </summary>
    public const string LocalRepository = "local";

    private ParkDirCheck(string? accepted, string? pending, string? repository, string? refusal, string? refusedPath)
    {
        Accepted = accepted;
        Pending = pending;
        Repository = repository;
        Refusal = refusal;
        RefusedPath = refusedPath;
    }

    /// <summary>
    /// The directory of the accepted tests: <c>&lt;parkDir&gt;/parked</c>; null when refused.
    /// </summary>
    public string? Accepted { get; }

    /// <summary>
    /// The directory of the pending tests: <c>&lt;parkDir&gt;/parked/pending</c>; null when
    /// refused.
    /// </summary>
    public string? Pending { get; }

    /// <summary>
    /// The repository the directory lies in: <see cref="NoRepository"/> or
    /// <see cref="LocalRepository"/>; null when refused.
    /// </summary>
    public string? Repository { get; }

    /// <summary>
    /// The reason the directory was refused; null when it was accepted. The caller prints
    /// <c>parkDir refused: &lt;reason&gt;: &lt;path&gt;</c>.
    /// </summary>
    public string? Refusal { get; }

    /// <summary>
    /// The path the refusal is about when it is not the directory of the park itself (the
    /// ancestor others can change); null otherwise. The caller prints it in place of the
    /// directory of the park.
    /// </summary>
    public string? RefusedPath { get; }

    /// <summary>
    /// Tells whether the directory of the park was accepted.
    /// </summary>
    public bool IsAccepted => Refusal is null;

    /// <summary>
    /// The answer when the directory of the park is ready.
    /// </summary>
    /// <param name="accepted">The directory of the accepted tests.</param>
    /// <param name="pending">The directory of the pending tests.</param>
    /// <param name="repository">The repository the directory lies in.</param>
    /// <returns>The answer of the guard.</returns>
    public static ParkDirCheck Ready(string accepted, string pending, string repository)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentNullException.ThrowIfNull(repository);
        return new ParkDirCheck(accepted, pending, repository, refusal: null, refusedPath: null);
    }

    /// <summary>
    /// The answer when the directory of the park is refused.
    /// </summary>
    /// <param name="reason">The fixed short phrase that says why.</param>
    /// <returns>The answer of the guard.</returns>
    public static ParkDirCheck Refused(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new ParkDirCheck(accepted: null, pending: null, repository: null, refusal: reason, refusedPath: null);
    }

    /// <summary>
    /// The answer when the directory of the park is refused for another path on its way.
    /// </summary>
    /// <param name="reason">The fixed short phrase that says why.</param>
    /// <param name="path">The path the refusal is about (an ancestor of the directory of the park).</param>
    /// <returns>The answer of the guard.</returns>
    public static ParkDirCheck Refused(string reason, string path)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(path);
        return new ParkDirCheck(accepted: null, pending: null, repository: null, refusal: reason, refusedPath: path);
    }
}
