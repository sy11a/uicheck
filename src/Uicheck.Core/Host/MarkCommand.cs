using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The mark command: it gives the next mark of the session and takes the tables of the
/// session away (decision 0002 B6, B8).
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

        session.ResetRefs();
        session.Browser?.Reset();
        int mark = session.NextMark();
        string line = string.Create(CultureInfo.InvariantCulture, $"mark {mark}");
        return Task.FromResult(new Answer(line, ExitCode.Ok));
    }
}
