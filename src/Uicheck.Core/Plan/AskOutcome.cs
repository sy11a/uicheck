namespace Uicheck.Core.Plan;

/// <summary>
/// What the ask queue did with the ask of a step.
/// </summary>
/// <param name="Kind">What the queue did.</param>
/// <param name="Number">The number n of the ask q&lt;n&gt;; 0 when no ask is named.</param>
/// <param name="Addr">The answered address of an accepted ask; null otherwise.</param>
public sealed record AskOutcome(AskOutcomeKind Kind, int Number = 0, string? Addr = null)
{
    /// <summary>
    /// The id of the ask, <c>q&lt;n&gt;</c>; null when no ask is named.
    /// </summary>
    public string? Id => Number > 0 ? AskStore.IdOf(Number) : null;
}
