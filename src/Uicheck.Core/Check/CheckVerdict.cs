namespace Uicheck.Core.Check;

// The verdict of a check (section 2.3): the verdict word, its reason (null where the verdict
// needs none: verified-pass, verified-mismatch, flaky, premise-unconfirmed), the next word, the
// exit, and the step and its kind that decided it (null when no step did). The notes are what
// the verdict file adds for the verdicts that have one: the write that stopped a rerun, the two
// runs of a flaky step, the two sides of a mismatch; and the triage steps taken.
internal sealed record CheckVerdict(string Verdict, string? Reason, string Next, int Exit, string? Step, string? Kind)
{
    // The triage steps taken, in order (fixed words: environment, route, rerun, stable).
    internal IReadOnlyList<string> Triage { get; init; } = [];

    // The flags of the fact index (section 2.6): crashed, follows=<verdict>@<file>,
    // expect-changed, basis-changed. Never a refusal (D3).
    internal IReadOnlyList<string> Flags { get; init; } = [];

    // The earlier verdict of a fact whose expectation changed; null with none.
    internal string? ExpectChangedAfter { get; init; }

    // The sessions of an earlier run of the id that the sweep before attempt 1 could not end.
    internal IReadOnlyList<string> Leftovers { get; init; } = [];

    // The last write step that ran before a refused rerun, and what the last read after it said.
    internal WriteNote? Write { get; init; }

    // The failing and the passing run of a flaky step.
    internal FlakyNote? Flaky { get; init; }

    // Want, got and the premise's src of a stable miss.
    internal MismatchNote? Mismatch { get; init; }

    // The last write step that ran (attempt, step, command, status) and the last read after it
    // (its step and answer; null when no read followed).
    internal sealed record WriteNote(int Attempt, string Step, string Command, string Status, string? ReadStep, string? ReadAnswer);

    // The step that missed in one attempt and passed in the next: the attempts, and how its
    // within_s wait went in the failing one (polls, waited ms, whether the wait ran out).
    internal sealed record FlakyNote(string Step, int Failing, int Passing, int Polls, long WaitedMs, bool RanOut);

    // The step that missed the same way twice: want, got, its premise and the premise's src.
    internal sealed record MismatchNote(string Step, string? Want, string? Got, string? Premise, string? Basis, string? Src);
}
