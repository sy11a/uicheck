using Uicheck.Core.Host;

namespace Uicheck.Core.Plan;

/// <summary>
/// The host a plan runs through (decision Q-A): the executable sends each step to the host of the
/// site, with the answer captured instead of printed. The core never starts a process.
/// </summary>
public interface IPlanHost
{
    /// <summary>
    /// Sends one command to the host of the site and the session of the plan.
    /// </summary>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The words the command forwards.</param>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>The reply of the host: its line and its exit code.</returns>
    Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken);
}
