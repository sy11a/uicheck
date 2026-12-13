namespace Uicheck.Core.Park;

/// <summary>
/// The plan of an export: one step per line of the span the contract of the plan takes.
/// The side that owns the contract of the plan builds it, and the command line hands the
/// builder to the export, so the journal side never reaches the plan.
/// </summary>
public static class JournalPlan
{
    /// <summary>
    /// The builder of the plan of a span of a journal.
    /// </summary>
    /// <param name="site">The name of the site the plan runs on.</param>
    /// <param name="session">The name of the session the span came from.</param>
    /// <param name="steps">The steps of the span, in the order of the journal.</param>
    /// <returns>The plan, and the bytes of its file; null bytes when no step is left.</returns>
    public delegate (JournalPlanResult Result, byte[]? Bytes) Builder(
        string site,
        string session,
        IReadOnlyList<ParkStep> steps);
}
