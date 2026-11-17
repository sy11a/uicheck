namespace Uicheck.Core.Plan;

// The record of one step of a run, as the result file and the stdout show it.
internal sealed class StepRecord
{
    // The step of the record.
    internal PlanStep Step { get; init; } = new();

    internal StepStatus Status { get; init; }

    // The why of a non-pass (section 3).
    internal string? Why { get; init; }

    // The exit code the step answered; null when it did not run.
    internal int? Exit { get; init; }

    // The time the step took, retries included.
    internal long Ms { get; init; }

    // The answer line of the command, page text still quoted; null when it did not run.
    internal string? Answer { get; init; }

    // What the step wanted, for a non-pass.
    internal string? Want { get; init; }

    // The weight of the record in the run's exit: 3 > 4 > 1 > 0 (section 5).
    internal int Severity { get; init; }

    // The ask of a step whose address missed, q<n>; null when none is named (section 5.1).
    internal string? Ask { get; set; }

    // The end of the non-pass line that tells what the ask queue did ("; asked q7"); null when
    // the step asked nothing.
    internal string? AskSuffix { get; set; }

    // Tells whether the record belongs to the main phases (pre and steps).
    internal bool IsMain => Step.Phase is PlanPhase.Pre or PlanPhase.Steps;

    // The field of the step a line shows: its address, its glob or its text.
    internal string Target => Step.Addr ?? Step.Glob ?? Step.Value ?? string.Empty;

    // The record of a step that did not run.
    internal static StepRecord Skipped(PlanStep step, string why) =>
        new() { Step = step, Status = StepStatus.Skipped, Why = why };
}
