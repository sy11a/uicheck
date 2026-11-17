namespace Uicheck.Core.Plan;

/// <summary>
/// What the ask queue did with the ask of a step (execution contract, section 5.1).
/// </summary>
public enum AskOutcomeKind
{
    /// <summary>
    /// A new ask was filed.
    /// </summary>
    Asked,

    /// <summary>
    /// An open ask with the same key was there: nothing new was filed.
    /// </summary>
    AlreadyAsked,

    /// <summary>
    /// The ask with the same key was accepted: its address is the orchestrator's answer.
    /// </summary>
    Answered,

    /// <summary>
    /// The ask with the same key was declined: nothing new was filed.
    /// </summary>
    Declined,

    /// <summary>
    /// The lock of the queue stayed taken through the wait: nothing was filed.
    /// </summary>
    Busy,

    /// <summary>
    /// The queue is at a cap: nothing was filed.
    /// </summary>
    Full,

    /// <summary>
    /// The queue could not be read or written: nothing was filed.
    /// </summary>
    Failed,
}
