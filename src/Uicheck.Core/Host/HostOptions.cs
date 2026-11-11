namespace Uicheck.Core.Host;

/// <summary>
/// The options of a host: how long a command may wait for its turn, and how long the host
/// stays up without a request (decision 0002 B1, B14).
/// </summary>
public sealed record HostOptions
{
    /// <summary>
    /// The time a command may wait for its turn before the host answers that it is busy.
    /// </summary>
    public TimeSpan BusyWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The time the host stays up without a request before it leaves.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Tells whether the process of the host runs as root: a privileged process writes
    /// everywhere, so the owner of the state directory cannot be proven (decision 0002 B4).
    /// The caller of the core says it: the core does not ask the process about itself.
    /// </summary>
    public bool IsPrivileged { get; init; }

    /// <summary>
    /// The proof that the state directory belongs to the user that runs now (decision
    /// 0002 B4). The layer that owns the process gives it: the core does not ask the
    /// process about itself.
    /// </summary>
    [CLSCompliant(false)]
    public IStateDirectoryOwner? StateDirectoryOwner { get; init; }
}
