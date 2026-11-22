namespace Uicheck.Core.Check;

/// <summary>
/// The waits of a check run (docs/cases/0003-feedback-loop, section 2.3): the backoff before an
/// attempt and the pause between two ends of a busy host. A test gives its own and never sleeps.
/// </summary>
public interface ICheckDelay
{
    /// <summary>
    /// Waits for the span of time, or until the token is cancelled (then it throws).
    /// </summary>
    /// <param name="span">The time to wait.</param>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>The wait.</returns>
    Task DelayAsync(TimeSpan span, CancellationToken cancellationToken);
}
