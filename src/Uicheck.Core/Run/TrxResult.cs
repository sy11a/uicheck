namespace Uicheck.Core.Run;

/// <summary>
/// One test of a test results file, as it may reach an answer.
/// </summary>
/// <param name="Name">
/// The name shown: the class of the parked test when the definition of the result is the class
/// <c>Parked.&lt;Class&gt;</c> and its method <c>&lt;Class&gt;Async</c>, else <c>test&lt;n&gt;</c>
/// (n counts the results of the file from 1).
/// </param>
/// <param name="Outcome">The outcome of the test.</param>
/// <param name="Duration">The duration of the test; zero when the file does not say it.</param>
/// <param name="Message">
/// The first line of the message of the error, unquoted and cut; null when there is none. It is
/// page text: it reaches an answer only through <c>PageText.Quote</c>.
/// </param>
public sealed record TrxResult(string Name, TrxOutcome Outcome, TimeSpan Duration, string? Message)
{
    /// <summary>
    /// Tells whether the name is the class of a parked test, not the stand-in <c>test&lt;n&gt;</c>:
    /// only such a test may have a trace.
    /// </summary>
    public bool HasClassName { get; init; }
}
