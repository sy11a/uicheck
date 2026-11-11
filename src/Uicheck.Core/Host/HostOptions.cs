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
}
