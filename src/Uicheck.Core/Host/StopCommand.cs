using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The stop command: the host answers and then leaves.
internal sealed class StopCommand : IHostCommand
{
    /// <inheritdoc/>
    public string Name => "stop";

    /// <inheritdoc/>
    public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        session.Context.RequestStop();
        return Task.FromResult(new Answer("stopped", ExitCode.Ok));
    }
}
