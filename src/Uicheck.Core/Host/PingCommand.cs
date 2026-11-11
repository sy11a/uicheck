using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The ping command: it tells that the host runs, and how long it has been up
// (decision 0002 B1).
internal sealed class PingCommand : IHostCommand
{
    /// <inheritdoc/>
    public string Name => "ping";

    /// <inheritdoc/>
    public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        HostContext context = session.Context;
        long seconds = (long)context.Uptime.TotalSeconds;
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"host pid={context.ProcessId} up={seconds}s sessions={context.SessionCount}");
        return Task.FromResult(new Answer(line, ExitCode.Ok));
    }
}
