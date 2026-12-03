using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Browser;

// The top command: the current tab of the session goes to the main frame of its page, as before
// an open, and the references of the last find or tree go when the tab was in a frame. No
// command of the command line sends it: a plan run and each second route of a check send it
// before their first step, so no step reads in a frame an earlier command left current. It is
// not journaled, starts no browser, reads nothing of the page and never changes the current tab:
// a session with no browser or no current tab stays as it is, and its first step meets that.
internal sealed class TopCommand : IHostCommand
{
    /// <summary>
    /// The name of the command, as the client sends it.
    /// </summary>
    internal const string CommandName = PlanContract.TopCommand;

    /// <inheritdoc/>
    public string Name => CommandName;

    /// <inheritdoc/>
    public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        OpenCommand.Top(session);
        return Task.FromResult(new Answer(CommandName, ExitCode.Ok));
    }
}
