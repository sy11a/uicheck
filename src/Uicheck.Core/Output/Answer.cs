namespace Uicheck.Core.Output;

/// <summary>
/// One answer of a command: the line the agent reads and the exit code of the command
/// (decision 0002 B2).
/// </summary>
/// <param name="Line">The answer, on one line.</param>
/// <param name="Code">The exit code of the command.</param>
public sealed record Answer(string Line, ExitCode Code);
