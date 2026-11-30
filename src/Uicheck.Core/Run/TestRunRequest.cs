namespace Uicheck.Core.Run;

/// <summary>
/// One run of the test runner, as the core made it: the program, its arguments one by one
/// (never one string, never a shell), its directory, its whole environment (nothing of the
/// parent is added to it) and the files it leaves.
/// </summary>
/// <param name="Executable">The whole path of <c>dotnet</c>.</param>
/// <param name="Arguments">The arguments, each one as it is.</param>
/// <param name="WorkingDirectory">The directory it runs in: the private copy.</param>
/// <param name="Environment">Every variable of its environment.</param>
/// <param name="LogPath">The log that takes its output, for the user alone and capped.</param>
/// <param name="TrxPath">The test results file it writes.</param>
public sealed record TestRunRequest(
    string Executable,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    string LogPath,
    string TrxPath)
{
    /// <summary>
    /// Told the process once it runs, before the wait: the run names it in its lock. Null
    /// tells no one.
    /// </summary>
    public Action<TestRunChild>? Started { get; init; }
}
