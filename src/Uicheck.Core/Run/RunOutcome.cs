using Uicheck.Core.Output;

namespace Uicheck.Core.Run;

/// <summary>
/// The end of a run of the parked tests: the results per category, which
/// <see cref="RunAnswer.Result"/> takes, or the answer of the first refusal.
/// </summary>
public sealed class RunOutcome
{
    private RunOutcome(Answer? refusal, IReadOnlyList<RunCategory> categories, string? tracesDirectory, TimeSpan elapsed)
    {
        Refusal = refusal;
        Categories = categories;
        TracesDirectory = tracesDirectory;
        Elapsed = elapsed;
    }

    /// <summary>
    /// The answer that ended the run before it had results: busy, no dotnet, the refusal of the
    /// guard or of the copy, a failed build, no results, the timeout. Null when it has results.
    /// </summary>
    public Answer? Refusal { get; }

    /// <summary>
    /// The results per category, in the order of the run; empty on a refusal.
    /// </summary>
    public IReadOnlyList<RunCategory> Categories { get; }

    /// <summary>
    /// The directory of the traces of the run; null when the run made none.
    /// </summary>
    public string? TracesDirectory { get; }

    /// <summary>
    /// The time the run took.
    /// </summary>
    public TimeSpan Elapsed { get; }

    /// <summary>
    /// The end of a run that has its results.
    /// </summary>
    /// <param name="categories">The results per category.</param>
    /// <param name="tracesDirectory">The directory of the traces of the run.</param>
    /// <param name="elapsed">The time the run took.</param>
    /// <returns>The outcome.</returns>
    public static RunOutcome Completed(IReadOnlyList<RunCategory> categories, string tracesDirectory, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(tracesDirectory);
        return new RunOutcome(refusal: null, categories, tracesDirectory, elapsed);
    }

    /// <summary>
    /// The end of a run that was refused or ended without results.
    /// </summary>
    /// <param name="refusal">The answer.</param>
    /// <param name="elapsed">The time the run took.</param>
    /// <returns>The outcome.</returns>
    public static RunOutcome Refused(Answer refusal, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return new RunOutcome(refusal, [], tracesDirectory: null, elapsed);
    }
}
