namespace Uicheck.Core.Park;

/// <summary>
/// One step of a journal: one line of it, as the host wrote it (decision 0002 B8). Every
/// text of a step is page text: it reaches a parked test only through <see cref="CSharpLiteral"/>.
/// </summary>
public sealed class ParkStep
{
    /// <summary>
    /// Starts a step of a journal.
    /// </summary>
    /// <param name="number">The number of the line of the journal, from 1.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="address">The address the command resolved; null when it resolved none.</param>
    /// <param name="locator">The locator the command resolved; null when it resolved none.</param>
    /// <param name="answer">The answer of the command.</param>
    /// <param name="code">The exit code of the command.</param>
    /// <param name="mark">The number of the mark of the session.</param>
    public ParkStep(
        int number,
        string command,
        IEnumerable<string> args,
        string? address,
        string? locator,
        string answer,
        int code,
        int mark)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(answer);

        Number = number;
        Command = command;
        Args = Array.AsReadOnly(args.ToArray());
        Address = address;
        Locator = locator;
        Answer = answer;
        Code = code;
        Mark = mark;
    }

    /// <summary>
    /// The number of the line of the journal, from 1.
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// The name of the command.
    /// </summary>
    public string Command { get; }

    /// <summary>
    /// The arguments of the command.
    /// </summary>
    public IReadOnlyList<string> Args { get; }

    /// <summary>
    /// The address the command resolved; null when it resolved none.
    /// </summary>
    public string? Address { get; }

    /// <summary>
    /// The locator the command resolved; null when it resolved none.
    /// </summary>
    public string? Locator { get; }

    /// <summary>
    /// The answer of the command, as it went to the client.
    /// </summary>
    public string Answer { get; }

    /// <summary>
    /// The exit code of the command.
    /// </summary>
    public int Code { get; }

    /// <summary>
    /// The number of the mark of the session.
    /// </summary>
    public int Mark { get; }
}
