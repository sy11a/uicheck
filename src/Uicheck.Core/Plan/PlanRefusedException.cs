namespace Uicheck.Core.Plan;

/// <summary>
/// The refusal of a plan: the whole plan is refused with exit 2 before any step runs. The message
/// names only the plan's own safe words (keys, step ids), never a value of it. The compiler turns
/// it into the line of the refusal; it never leaves the core.
/// </summary>
public sealed class PlanRefusedException : Exception
{
    /// <summary>
    /// Starts a refusal with no reason.
    /// </summary>
    public PlanRefusedException()
    {
    }

    /// <summary>
    /// Starts a refusal with its reason.
    /// </summary>
    /// <param name="message">The reason.</param>
    public PlanRefusedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Starts a refusal with its reason and its cause.
    /// </summary>
    /// <param name="message">The reason.</param>
    /// <param name="innerException">The cause.</param>
    public PlanRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
