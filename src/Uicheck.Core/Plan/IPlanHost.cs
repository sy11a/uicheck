using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Plan;

/// <summary>
/// The host a plan runs through: the executable sends each step to the host of the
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

    /// <summary>
    /// Sets the current tab of the session of the plan at the main frame of its page, before a
    /// run or a second route of a check takes its first step, and before the evidence and the
    /// cleanup of a run: no step reads in a frame an earlier command left current. It is no step:
    /// no record, no journal line. It never starts a host, and a host or a session with no page is
    /// left as it is. A host whose pages have no frames does nothing and answers exit 0.
    /// </summary>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>The reply of the host: exit 0 when the session is at the top, or has no page or no
    /// host; any other exit (a busy host) means the steps may not run.</returns>
    Task<HostReply> TopAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new HostReply(PlanContract.TopCommand, (int)ExitCode.Ok));
}
