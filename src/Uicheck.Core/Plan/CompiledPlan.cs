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
    /// The session of the plan: <c>plan-&lt;id&gt;</c>, or the session of the attempt of the check
    /// that runs it (<c>check-&lt;id&gt;-&lt;n&gt;</c>).
    /// </summary>
    public string Session => SessionName ?? (PlanContract.SessionPrefix + Id);

    // The session of the attempt of a check; null for a plan run.
    internal string? SessionName { get; init; }

    // Tells whether the plan runs inside a check: the rows of the reason table that hold there
    // alone apply (docs/cases/0003-feedback-loop, section 2.1).
    internal bool InCheck => SessionName is not null;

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

    // The values of the placeholders the steps were filled in with (the data, the nonce, the
    // run id of the first attempt): plan text, never a secret-like key.
    internal IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    // The steps of all phases, in the order of the phases.
    internal IEnumerable<PlanStep> All => Pre.Concat(Steps).Concat(Evidence).Concat(Cleanup);

    // The same plan for another attempt of its check: its session and its run id; the steps,
    // their values and the nonce stay (an attempt runs the same plan again).
    internal CompiledPlan ForAttempt(string session, string runId)
    {
        return new CompiledPlan
        {
            Id = Id,
            Site = Site,
            SessionName = session,
            Sha256 = Sha256,
            RunId = runId,
            From = From,
            ResumedFrom = ResumedFrom,
            OutChars = OutChars,
            BriefKey = BriefKey,
            RunTime = RunTime,
            Continue = Continue,
            Pre = Pre,
            Steps = Steps,
            Evidence = Evidence,
            Cleanup = Cleanup,
            Values = Values,
        };
    }
}
