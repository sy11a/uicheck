namespace Uicheck.Core.Plan;

// The expectation of a step (section 2): every key is optional; with none the step must answer exit 0.
internal sealed record PlanExpect
{
    // The expectation of a step that gives none.
    internal static readonly PlanExpect None = new();

    // The exit code of the step.
    internal int? Exit { get; init; }

    // The text of a get (unquoted, exact), or the value of the JSON path of a net.
    internal string? Value { get; init; }

    // The text a get must not answer.
    internal string? Not { get; init; }

    // The number of a get, and the tolerance of it.
    internal decimal? Num { get; init; }

    internal decimal Tol { get; init; }

    // The rows of a grid: exact, or at least.
    internal int? Rows { get; init; }

    internal int? MinRows { get; init; }

    // The status of every listed match of a net.
    internal int? Status { get; init; }

    // The count of the matches of a net or a find, and the least count of a find.
    internal int? Count { get; init; }

    internal int? Min { get; init; }

    // The most console and page errors of an errors.
    internal int? Console { get; init; }

    internal int? Page { get; init; }

    // The stale verdict of a cache: yes or no.
    internal string? Stale { get; init; }

    // The time a read may retry until it matches, in seconds.
    internal double? WithinSeconds { get; init; }

    // Tells whether the expectation compares the answer, not only the exit code.
    internal bool ComparesAnswer
    {
        get
        {
            return Value is not null || Not is not null || Num is not null || Rows is not null || MinRows is not null
                || Status is not null || Count is not null || Min is not null || Console is not null || Page is not null
                || Stale is not null;
        }
    }
}
