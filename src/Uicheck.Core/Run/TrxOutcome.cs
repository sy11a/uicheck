namespace Uicheck.Core.Run;

/// <summary>
/// The outcome of one test of a run, as the answer counts it.
/// </summary>
public enum TrxOutcome
{
    /// <summary>
    /// The test passed.
    /// </summary>
    Passed,

    /// <summary>
    /// The test failed.
    /// </summary>
    Failed,

    /// <summary>
    /// Any other outcome of the test results file: the test did not pass, and did not fail.
    /// </summary>
    Skipped,
}
