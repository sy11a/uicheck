namespace Uicheck.Core.Plan;

/// <summary>
/// The outcome of a run of a plan: the exit of the run, the records of its steps and its
/// warnings (section 3, section 5).
/// </summary>
public sealed class PlanRunResult
{
    // Starts the outcome of a run; the runner alone makes one.
    internal PlanRunResult(
        CompiledPlan plan, IReadOnlyList<StepRecord> records, IReadOnlyList<string> warnings, string? build, long ms)
    {
        Plan = plan;
        Records = records;
        Warnings = warnings;
        Build = build;
        Ms = ms;
        Exit = ExitOf(records);
    }

    /// <summary>
    /// The plan that ran.
    /// </summary>
    public CompiledPlan Plan { get; }

    /// <summary>
    /// The exit code of the run: the most severe step exit of pre and steps, 3 &gt; 4 &gt; 1 &gt; 0.
    /// </summary>
    public int Exit { get; }

    /// <summary>
    /// The time of the run, in milliseconds.
    /// </summary>
    public long Ms { get; }

    // The records of the steps, in the order they were met.
    internal IReadOnlyList<StepRecord> Records { get; }

    // The warnings of the run: evidence and cleanup failures, a restart of the browser.
    internal IReadOnlyList<string> Warnings { get; }

    // The build the last open answered, as its quote; null when none did.
    internal string? Build { get; }

    // The count of the records of the main phases with the status.
    internal int Count(StepStatus status) => Records.Count(record => record.IsMain && record.Status == status);

    // The exit of the run out of the severities of the main records.
    private static int ExitOf(IReadOnlyList<StepRecord> records)
    {
        int[] order = [3, 4, 1];
        foreach (int code in order)
        {
            if (records.Any(record => record.IsMain && record.Severity == code))
            {
                return code;
            }
        }

        return 0;
    }
}
