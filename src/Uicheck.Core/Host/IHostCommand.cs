using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// A command the host runs (decision 0002 B6). The table of the host grows with the
/// commands of the site layers.
/// </summary>
public interface IHostCommand
{
    /// <summary>
    /// The name of the command: the client names it.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Runs the command in a session.
    /// </summary>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the command in a session with its arguments as a span.
    /// </summary>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    Task<Answer> RunAsync(HostSession session, ReadOnlySpan<string> args, CancellationToken cancellationToken) =>
        RunAsync(session, args.ToArray(), cancellationToken);
}
