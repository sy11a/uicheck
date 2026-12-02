using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The mark command: it gives the next mark of the session and takes the tables of the
/// requests and the errors of every open tab away. The references stay: they come from
/// the last find or tree, and a mark before an act must not lose the ref
/// the act names.
/// </summary>
internal sealed class MarkCommand : IHostCommand, IJournaledCommand
{
    /// <inheritdoc/>
    public string Name => "mark";

    /// <inheritdoc/>
    public string JournalName => Name;

    /// <inheritdoc/>
    public Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // A current tab that went answers as every page command does: no mark is given.
        if (session.Browser?.CurrentClosed() is { } closed)
        {
            return Task.FromResult(closed);
        }

        // The next mark first: the tables of every open tab start again at it.
        int mark = session.NextMark();
        session.Browser?.Reset();
        string line = string.Create(CultureInfo.InvariantCulture, $"mark {mark}");
        return Task.FromResult(new Answer(line, ExitCode.Ok));
    }
}
