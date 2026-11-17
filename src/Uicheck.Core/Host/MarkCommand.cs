using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The mark command: it gives the next mark of the session and takes the tables of the
/// requests and the errors away (decision 0002 B6, B8). The references stay: they come from
/// the last find or tree (decision 0002 B5), and a mark before an act must not lose the ref
/// the act names (issue #141).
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

        session.Browser?.Reset();
        int mark = session.NextMark();
        string line = string.Create(CultureInfo.InvariantCulture, $"mark {mark}");
        return Task.FromResult(new Answer(line, ExitCode.Ok));
    }
}
