namespace Uicheck.Core.Plan;

/// <summary>
/// The outcome of the validation of a plan: the compiled plan, or the line of its refusal
/// (exit 2, nothing ran).
/// </summary>
public sealed class PlanCompileResult
{
    private PlanCompileResult(CompiledPlan? plan, string? reason)
    {
        Plan = plan;
        Reason = reason;
        Refusal = reason is null ? null : "plan refused: " + reason;
    }

    /// <summary>
    /// The compiled plan; null when the plan was refused.
    /// </summary>
    public CompiledPlan? Plan { get; }

    /// <summary>
    /// The line of the refusal, <c>plan refused: &lt;reason&gt;</c>; null when the plan passed.
    /// </summary>
    public string? Refusal { get; }

    // The reason of the refusal alone, without its head; null when the plan passed.
    internal string? Reason { get; }

    // A plan that passed.
    internal static PlanCompileResult Passed(CompiledPlan plan) => new(plan, reason: null);

    // A plan that was refused, with its reason.
    internal static PlanCompileResult Refused(string reason) => new(plan: null, reason);
}
