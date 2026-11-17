namespace Uicheck.Core.Plan;

/// <summary>
/// The ask queue as a plan run sees it (execution contract, section 5.1): a step whose address
/// missed files an ask, or finds the one filed before under the same key. The run never waits
/// for the answer.
/// </summary>
public interface IAskStore
{
    /// <summary>
    /// Files an ask for a step whose address missed, unless one with the same key is there.
    /// </summary>
    /// <param name="request">The facts of the plan, the run and the step.</param>
    /// <param name="wait">The most time to wait for the lock of the queue, never over 5 s.</param>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>What the queue did: asked, answered, declined, busy, full or failed.</returns>
    Task<AskOutcome> FileAsync(AskRequest request, TimeSpan wait, CancellationToken cancellationToken);
}
