namespace Uicheck.Core.Plan;

/// <summary>
/// A plan that passed the validation (section 2): every step is checked, every placeholder is
/// filled in, and the words of every step passed the parser of the command line. Nothing ran yet.
/// </summary>
public sealed class CompiledPlan
{
    // Starts a compiled plan; the compiler alone makes one.
    internal CompiledPlan()
    {
    }

    /// <summary>
    /// The id of the plan.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The site the plan runs on: the command line's, or the plan's own.
    /// </summary>
    public required string Site { get; init; }

    /// <summary>
    /// The session of the plan: <c>plan-&lt;id&gt;</c>.
    /// </summary>
    public string Session => PlanContract.SessionPrefix + Id;

    /// <summary>
    /// The SHA-256 of the bytes of the plan file, in lower-case hex.
    /// </summary>
    public required string Sha256 { get; init; }

    /// <summary>
    /// The id of the run.
    /// </summary>
    public required string RunId { get; init; }

    /// <summary>
    /// The step the run resumes from, or null for a whole run.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// The run id of the previous run a resume continues; null for a whole run.
    /// </summary>
    public string? ResumedFrom { get; init; }

    /// <summary>
    /// The most characters of the stdout of the run.
    /// </summary>
    public int OutChars { get; init; } = PlanContract.DefaultOutChars;

    // The brief key the plan names, or null.
    internal string? BriefKey { get; init; }

    // The run time of the main phases.
    internal TimeSpan RunTime { get; init; } = TimeSpan.FromSeconds(PlanContract.DefaultRunSeconds);

    // Tells whether a non-pass step lets the steps go on (on_fail continue).
    internal bool Continue { get; init; }

    // The steps of each phase, in order.
    internal IReadOnlyList<PlanStep> Pre { get; init; } = [];

    internal IReadOnlyList<PlanStep> Steps { get; init; } = [];

    internal IReadOnlyList<PlanStep> Evidence { get; init; } = [];

    internal IReadOnlyList<PlanStep> Cleanup { get; init; } = [];

    // The steps of all phases, in the order of the phases.
    internal IEnumerable<PlanStep> All => Pre.Concat(Steps).Concat(Evidence).Concat(Cleanup);
}
