using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// One session of the host: its own answer writer, and later its own page and its marks
/// (decision 0002 B14).
/// </summary>
public sealed class HostSession
{
    internal HostSession(string name, AnswerWriter writer, HostContext context)
    {
        Name = name;
        Writer = writer;
        Context = context;
    }

    /// <summary>
    /// The name of the session, as a directory name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The writer of the answers of this session: it holds the cap of the answer
    /// (decision 0002 B2).
    /// </summary>
    public AnswerWriter Writer { get; }

    /// <summary>
    /// The state of the host this session belongs to.
    /// </summary>
    public HostContext Context { get; }
}
