namespace Uicheck.Core.Plan;

/// <summary>
/// The parser of the command line a plan's steps pass (decision Q-A): the executable checks the
/// words of a step exactly as <c>do</c> checks them, before any step runs.
/// </summary>
public interface IPlanParser
{
    /// <summary>
    /// Checks the words of one step with the parser of the command line.
    /// </summary>
    /// <param name="words">The command, then <c>--</c> and its fields.</param>
    /// <param name="args">The words the command forwards to the host.</param>
    /// <returns>The reason the step is refused, or null.</returns>
    string? Check(IReadOnlyList<string> words, out IReadOnlyList<string> args);
}
