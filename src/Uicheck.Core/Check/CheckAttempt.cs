using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// One attempt of a check (section 2.3): its number and session, the run of the plan (null when
// the run failed in a way nobody foresaw, or did not start), the result file of the run with its
// SHA-256, the backoff before it, and whether its session was ended before and after it.
internal sealed class CheckAttempt
{
    internal int Number { get; init; }

    internal string Session { get; init; } = string.Empty;

    // The run of the plan; null when it threw or did not start.
    internal PlanRunResult? Result { get; init; }

    // The kind of the failure of a run that threw; null otherwise. Never its text.
    internal string? Failure { get; init; }

    // Tells whether the attempt did not start: a leftover session of its name could not be
    // ended (the host stayed busy), so nothing of the plan was sent.
    internal bool NotStarted { get; init; }

    // The result file of the run and the SHA-256 of its bytes; null when it was not written.
    internal string? ResultPath { get; set; }

    internal string? ResultSha256 { get; set; }

    // The line of a result file that was not written; null otherwise.
    internal string? ResultUnwritten { get; set; }

    // Tells whether the session of the attempt is gone at its end: the host said "ended", or
    // the host itself is gone.
    internal bool Ended { get; set; }

    // The backoff waited before the attempt, in milliseconds (0 for the first one and a triage
    // rerun).
    internal long WaitMs { get; set; }

    // The second routes that ran in the attempt, in the order of the check (section 2.2).
    internal IReadOnlyList<CheckRouteRun> Routes { get; init; } = [];

    // The evidence shots taken in the attempt, in the order they were taken (section 2.9).
    internal IReadOnlyList<CheckShot> Shots { get; init; } = [];

    // The journal of the session of the attempt (and of its reopen session) as byte offsets: its
    // length once the session was ended before the attempt, and once it was ended after it. The
    // lines of the attempt are between them, so the lint of the report never takes a line of an
    // earlier run of the same session name (review finding 8). Null when the length was not had.
    internal long? JournalFrom { get; init; }

    internal long? JournalTo { get; set; }

    internal long? RouteJournalFrom { get; init; }

    internal long? RouteJournalTo { get; set; }

    // The records of pre and steps.
    internal IEnumerable<StepRecord> Main => Result?.Records.Where(record => record.IsMain) ?? [];

    // The first record of pre and steps that did not pass: a fail or an error first, else a step
    // the run time skipped; null when every step passed (or the run threw).
    internal StepRecord? FirstNonPass
    {
        get
        {
            if (Result is null)
            {
                return null;
            }

            List<StepRecord> main = [.. Main];
            return main.Find(record => record.Status is StepStatus.Fail or StepStatus.Error)
                ?? main.Find(record => record.Status is StepStatus.Skipped && record.Severity > 0);
        }
    }

    // The record of a step of pre and steps by its id; null when it is not there.
    internal StepRecord? RecordOf(string id) =>
        Main.FirstOrDefault(record => string.Equals(record.Step.Id, id, StringComparison.Ordinal));

    // The last write step of the attempt that ran (any phase), or null (section 2.4).
    internal StepRecord? LastWrite => Result?.Records.LastOrDefault(record => record.WriteRan);

    // Tells whether every cleanup step of the attempt passed; false for a plan with no cleanup
    // ("rerun": "safe" rests on a cleanup that undid the writes).
    internal bool CleanupPassed
    {
        get
        {
            List<StepRecord> cleanup = [.. Result?.Records.Where(record => record.Step.Phase is PlanPhase.Cleanup) ?? []];
            return cleanup.Count > 0 && cleanup.TrueForAll(record => record.Status is StepStatus.Pass);
        }
    }

    // The record of the step the run was stopped in from outside; null when it was not.
    internal StepRecord? InterruptedRecord => Result?.Records.FirstOrDefault(record => record.Interrupted);
}
