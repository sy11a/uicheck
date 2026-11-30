namespace Uicheck.Core.Browser;

/// <summary>
/// The hand-over of a resource of the browser that a waiter may stop waiting for: either
/// the waiter takes it, or the maker sees that nobody waits any more and lets it go itself.
/// Exactly one of the two owns it.
/// </summary>
internal sealed class HandOver
{
    private readonly Lock _gate = new();
    private bool _abandoned;
    private bool _claimed;

    /// <summary>
    /// The maker has the resource: true when the waiter still waits and takes it, false
    /// when the maker must let it go.
    /// </summary>
    /// <returns>True when the waiter owns the resource.</returns>
    public bool Claim()
    {
        lock (_gate)
        {
            _claimed = !_abandoned;
            return _claimed;
        }
    }

    /// <summary>
    /// The waiter stops waiting: true when the maker had already handed the resource over,
    /// and the waiter must let it go.
    /// </summary>
    /// <returns>True when the waiter owns the resource.</returns>
    public bool Abandon()
    {
        lock (_gate)
        {
            _abandoned = true;
            return _claimed;
        }
    }

    /// <summary>
    /// The task of the browser that nobody waits for any more goes on alone: its failure is
    /// read when it comes, so it never surfaces as a failure that nobody saw.
    /// </summary>
    /// <param name="task">The task that goes on without a waiter.</param>
    public static void Observe(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);

        _ = task.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
