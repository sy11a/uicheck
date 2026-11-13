namespace Uicheck.Core.Park;

/// <summary>
/// The answer of the writer of a parked test: the source of the test and its counts, or the
/// one line that says why no test was written. The line never carries the text of a journal.
/// </summary>
public sealed record ParkResult
{
    private ParkResult(string? source, string? error, int replayed, int asserts, int skipped)
    {
        Source = source;
        Error = error;
        Replayed = replayed;
        Asserts = asserts;
        Skipped = skipped;
    }

    /// <summary>
    /// The source of the test: LF line ends; null when no test was written.
    /// </summary>
    public string? Source { get; }

    /// <summary>
    /// The line the caller prints when no test was written; null when one was.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// The number of the steps that became a call of the test.
    /// </summary>
    public int Replayed { get; }

    /// <summary>
    /// The number of the calls that assert (the <c>Expect</c> calls).
    /// </summary>
    public int Asserts { get; }

    /// <summary>
    /// The number of the steps that have no call in a parked test.
    /// </summary>
    public int Skipped { get; }

    /// <summary>
    /// Tells whether a test was written.
    /// </summary>
    public bool IsWritten => Source is not null;

    /// <summary>
    /// The answer of a written test.
    /// </summary>
    /// <param name="source">The source of the test.</param>
    /// <param name="replayed">The number of the steps that became a call.</param>
    /// <param name="asserts">The number of the calls that assert.</param>
    /// <param name="skipped">The number of the steps without a call.</param>
    /// <returns>The answer of the writer.</returns>
    public static ParkResult Written(string source, int replayed, int asserts, int skipped)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new ParkResult(source, error: null, replayed, asserts, skipped);
    }

    /// <summary>
    /// The answer when no test was written.
    /// </summary>
    /// <param name="error">The line the caller prints.</param>
    /// <returns>The answer of the writer.</returns>
    public static ParkResult Failed(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ParkResult(source: null, error, replayed: 0, asserts: 0, skipped: 0);
    }
}
