namespace Uicheck.Core.Output;

/// <summary>
/// The class of a reason word (docs/cases/0003-feedback-loop, section 2.1): what <c>check run</c>
/// does with a non-pass of that word.
/// </summary>
public enum ReasonClass
{
    /// <summary>
    /// The environment, for a while: the whole check runs again after a backoff.
    /// </summary>
    EnvTransient,

    /// <summary>
    /// The environment, until a human acts: the check stops, blocked.
    /// </summary>
    EnvTerminal,

    /// <summary>
    /// The address did not ground on the page: an ask, never a rerun.
    /// </summary>
    Grounding,

    /// <summary>
    /// The page answered, and not what the step predicted: triage.
    /// </summary>
    Prediction,

    /// <summary>
    /// The words of the caller are wrong: the check is refused.
    /// </summary>
    Caller,
}
