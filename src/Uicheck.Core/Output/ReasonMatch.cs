namespace Uicheck.Core.Output;

/// <summary>
/// How a row of the reason table meets its producer: the start of the answer line, its end, or a
/// producer of the plan runner and the judge that has no answer text of its own.
/// </summary>
public enum ReasonMatch
{
    /// <summary>
    /// The answer line starts with the producer text.
    /// </summary>
    Prefix,

    /// <summary>
    /// The answer line ends with the producer text.
    /// </summary>
    Suffix,

    /// <summary>
    /// The producer is the judge or the runner itself, or a bare exit code.
    /// </summary>
    Producer,
}
