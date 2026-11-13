namespace Uicheck.Core.Run;

/// <summary>
/// What one test results file holds: its results, or no results at all when the file is
/// missing, too large, not of the known shape or holds too many results.
/// </summary>
public sealed class TrxReport
{
    private TrxReport(bool hasResults, IReadOnlyList<TrxResult> results)
    {
        HasResults = hasResults;
        Results = results;
    }

    /// <summary>
    /// The report of a file that could not be used: the run has no results.
    /// </summary>
    public static TrxReport NoResults { get; } = new(hasResults: false, []);

    /// <summary>
    /// Tells whether the file was read; a file that was read may still hold no test.
    /// </summary>
    public bool HasResults { get; }

    /// <summary>
    /// The results of the file, in its order; empty when there are none.
    /// </summary>
    public IReadOnlyList<TrxResult> Results { get; }

    /// <summary>
    /// The report of a file that was read.
    /// </summary>
    /// <param name="results">The results of the file, in its order.</param>
    /// <returns>The report.</returns>
    public static TrxReport Of(IReadOnlyList<TrxResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return new TrxReport(hasResults: true, results);
    }
}
