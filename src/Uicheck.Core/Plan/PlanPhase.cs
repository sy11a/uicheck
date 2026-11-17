namespace Uicheck.Core.Plan;

/// <summary>
/// The phases of a plan, in the order they run: pre, steps, evidence, cleanup.
/// </summary>
public enum PlanPhase
{
    /// <summary>
    /// The steps before the steps: a failure always stops the run.
    /// </summary>
    Pre = 0,

    /// <summary>
    /// The steps of the plan.
    /// </summary>
    Steps = 1,

    /// <summary>
    /// The evidence: always run, no expectations; a failure is a warning.
    /// </summary>
    Evidence = 2,

    /// <summary>
    /// The undo of the plan: always tried unless the site went away; a failure is a warning.
    /// </summary>
    Cleanup = 3,
}
