namespace Uicheck.Core.Plan;

// The verdict of one try of a step: its status, the why of a non-pass, and what was wanted.
internal sealed record StepVerdict(StepStatus Status, string? Why, string? Want)
{
    internal static readonly StepVerdict Pass = new(StepStatus.Pass, Why: null, Want: null);

    internal static StepVerdict Fail(string why, string? want = null) =>
        new(StepStatus.Fail, Why: why, Want: want);

    internal static StepVerdict Error(string why, string? want = null) => new(StepStatus.Error, Why: why, Want: want);
}
