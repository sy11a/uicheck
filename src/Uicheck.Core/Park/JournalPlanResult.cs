namespace Uicheck.Core.Park;

/// <summary>
/// The plan an export builds for a span of a journal: the steps the contract of the plan
/// takes, how many of them write, and the lines of the span it dropped, named by kind.
/// </summary>
/// <param name="Steps">The steps of the plan, in the order of the journal.</param>
/// <param name="Writes">The steps that write: a set, an act, a press, or a tab that opens or closes one.</param>
/// <param name="EnvDropped">The lines that answer 3 or 4: the environment was not there.</param>
/// <param name="RefusedDropped">The lines the contract of the plan refuses.</param>
/// <param name="CapDropped">The lines the caps of a plan file leave out.</param>
public sealed record JournalPlanResult(
    IReadOnlyList<JournalPlanStep> Steps,
    int Writes,
    int EnvDropped,
    int RefusedDropped,
    int CapDropped);
