namespace Uicheck.Core.Run;

/// <summary>
/// How one run of the test runner ended.
/// </summary>
/// <param name="Started">False when the program could not be started at all.</param>
/// <param name="ExitCode">The exit code of the program; null when it did not start or was killed.</param>
/// <param name="Killed">True when the token fired and the tree of the process was killed.</param>
/// <param name="TrxPath">The test results file the run was asked to write; it may be missing.</param>
/// <param name="LogPath">The log of the run.</param>
public sealed record TestRunOutcome(bool Started, int? ExitCode, bool Killed, string TrxPath, string LogPath)
{
    /// <summary>
    /// True when the program started but could not be tied to the life of the run (on
    /// Windows its job object): the runner killed it at once, and the run is refused.
    /// </summary>
    public bool Unbound { get; init; }
}
