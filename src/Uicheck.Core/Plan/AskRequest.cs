namespace Uicheck.Core.Plan;

/// <summary>
/// The facts of an ask (execution contract, section 5.1): plan text and run facts only, never
/// page text. The key of an ask is the brief key (or empty), the screen, the command and the
/// address.
/// </summary>
public sealed record AskRequest
{
    /// <summary>
    /// The id of the plan.
    /// </summary>
    public required string Plan { get; init; }

    /// <summary>
    /// The SHA-256 of the plan file, in lower-case hex.
    /// </summary>
    public required string PlanSha256 { get; init; }

    /// <summary>
    /// The id of the run.
    /// </summary>
    public required string Run { get; init; }

    /// <summary>
    /// The id of the step whose address missed.
    /// </summary>
    public required string Step { get; init; }

    /// <summary>
    /// The command of the step.
    /// </summary>
    public required string Command { get; init; }

    /// <summary>
    /// The address of the step, as the plan wrote it.
    /// </summary>
    public required string Addr { get; init; }

    /// <summary>
    /// The address of the plan's last open before the step, up to its '?'; empty when none.
    /// </summary>
    public required string Screen { get; init; }

    /// <summary>
    /// The brief key of the plan, or null.
    /// </summary>
    public string? BriefKey { get; init; }

    /// <summary>
    /// The why of the step: miss or hidden.
    /// </summary>
    public required string Why { get; init; }
}
