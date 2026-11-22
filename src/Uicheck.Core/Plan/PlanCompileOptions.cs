namespace Uicheck.Core.Plan;

/// <summary>
/// What the command line adds to a plan: the site that replaces the plan's own, the step to
/// resume from, the time of the run and its nonce.
/// </summary>
public sealed class PlanCompileOptions
{
    /// <summary>
    /// The site the command line names, or null to run on the plan's own site.
    /// </summary>
    public string? Site { get; init; }

    /// <summary>
    /// The id of the step of <c>steps</c> the run resumes from, or null for a whole run.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// The time the run starts, in UTC.
    /// </summary>
    public DateTimeOffset Now { get; init; }

    /// <summary>
    /// The nonce of the run (6 characters [a-z0-9]); null for a new random one.
    /// </summary>
    public string? Nonce { get; init; }

    /// <summary>
    /// The run id of the previous run a resume continues, whose nonce it reuses; null for none.
    /// </summary>
    public string? ResumedFrom { get; init; }

    // The session the plan runs in when a check runs it (check-<id>-<n>); null for plan-<id>.
    internal string? Session { get; init; }

    // Tells whether the plan is the plan of a check: its steps may hold premise and effect.
    internal bool CheckSteps { get; init; }
}
