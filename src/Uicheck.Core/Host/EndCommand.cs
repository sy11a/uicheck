using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The end command: the session of the request closes its browser and the host forgets it; the
// host and its other sessions go on (docs/cases/0003-feedback-loop, section 2.3: every attempt
// of a check stops its session, objection 13). No command of the command line sends it: a check
// run sends it before and at the end of each attempt. "ended <name>" means the session is out of
// the table of the host: also when its browser did not close cleanly, and when the host did not
// know the name (nothing to end, none made).
internal sealed class EndCommand : IHostCommand
{
    /// <summary>
    /// The name of the command, as the client sends it.
    /// </summary>
    internal const string CommandName = "end";

    /// <inheritdoc/>
    public string Name => CommandName;

    // The answer of an end: the session of the name is gone.
    internal static Answer Ended(string name) => new("ended " + name, ExitCode.Ok);

    /// <inheritdoc/>
    public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // The session goes out of the table first: a request that comes after it gets a new
        // session of the name. Its browser closes for a short time only (it holds the queue of
        // the host), and goes on alone after it: the host log has a line when the wait ends
        // without the close, and one when the close finishes or fails later.
        session.Context.End(session);
        if (session.Browser is { } browser)
        {
            session.Browser = null;
            try
            {
                await browser.CloseAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                // The session is out of the table already: it is ended, whatever its browser did.
            }
        }

        return Ended(session.Name);
    }
}
