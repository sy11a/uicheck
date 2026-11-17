namespace Uicheck.Core.Plan;

/// <summary>
/// The status of a step of a run (section 3): pass, fail, error or skipped.
/// </summary>
public enum StepStatus
{
    /// <summary>
    /// The expectation was met.
    /// </summary>
    Pass = 0,

    /// <summary>
    /// The expectation was false, or the address missed.
    /// </summary>
    Fail = 1,

    /// <summary>
    /// The site, the host or the time failed the step (exit 3 or 4).
    /// </summary>
    Error = 2,

    /// <summary>
    /// The step did not run.
    /// </summary>
    Skipped = 3,
}
