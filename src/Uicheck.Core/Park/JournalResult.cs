namespace Uicheck.Core.Park;

/// <summary>
/// The answer of the reader of a journal: the steps of it, or the one line that says why
/// it did not load. The line never carries the text of the journal.
/// </summary>
public sealed record JournalResult
{
    private JournalResult(IReadOnlyList<ParkStep>? steps, string? error)
    {
        Steps = steps;
        Error = error;
    }

    /// <summary>
    /// The steps of the journal, in the order of its lines; null when it did not load.
    /// </summary>
    public IReadOnlyList<ParkStep>? Steps { get; }

    /// <summary>
    /// The line the caller prints when the journal did not load; null when it loaded.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Tells whether the journal loaded.
    /// </summary>
    public bool IsLoaded => Steps is not null;

    /// <summary>
    /// The answer of a journal that loaded.
    /// </summary>
    /// <param name="steps">The steps of the journal.</param>
    /// <returns>The answer of the reader.</returns>
    public static JournalResult Loaded(IEnumerable<ParkStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return new JournalResult(steps: Array.AsReadOnly(steps.ToArray()), error: null);
    }

    /// <summary>
    /// The answer of a journal that did not load.
    /// </summary>
    /// <param name="error">The line the caller prints.</param>
    /// <returns>The answer of the reader.</returns>
    public static JournalResult Failed(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new JournalResult(steps: null, error: error);
    }
}
