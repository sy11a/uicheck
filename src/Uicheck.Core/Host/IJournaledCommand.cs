namespace Uicheck.Core.Host;

/// <summary>
/// A command that goes into the journal of its session (decision 0002 B8). The
/// dispatcher writes the line of the command after its answer is written.
/// </summary>
public interface IJournaledCommand
{
    /// <summary>
    /// The name of the command in the journal: it is the name of the command itself.
    /// </summary>
    string JournalName { get; }
}
