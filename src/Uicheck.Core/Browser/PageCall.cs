namespace Uicheck.Core.Browser;

/// <summary>
/// A call of the browser into the page, with a bound of its own: a page whose main thread is
/// stuck, or that never answers, makes such a call wait without end, and the host runs one
/// command at a time. Past the bound, or on the stop of the command, the call goes on alone in
/// the browser and its end is observed.
/// </summary>
public static class PageCall
{
    /// <summary>
    /// The bound of a call into the page where the command has no wait of its own: the bound
    /// of a press.
    /// </summary>
    public static TimeSpan Bound { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Waits for a call into the page within the bound.
    /// </summary>
    /// <typeparam name="T">The type of the answer of the call.</typeparam>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take; below zero counts as zero, and an infinite bound waits as long as the call.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the call.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    public static async Task<T> BoundAsync<T>(Task<T> call, TimeSpan bound, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return await call.WaitAsync(Clamp(bound), TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            HandOver.Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call into the page within the bound, on the clock given, as
    /// <see cref="BoundAsync{T}(Task{T}, TimeSpan, CancellationToken)"/> does on the clock of the
    /// system.
    /// </summary>
    /// <typeparam name="T">The type of the answer of the call.</typeparam>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take; below zero counts as zero, and an infinite bound waits as long as the call.</param>
    /// <param name="time">The clock of the bound.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the call.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    internal static async Task<T> ClockedAsync<T>(Task<T> call, TimeSpan bound, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return await call.WaitAsync(Clamp(bound), time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            HandOver.Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call into the page that gives no answer within the bound.
    /// </summary>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take; below zero counts as zero, and an infinite bound waits as long as the call.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The task of the wait.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    public static async Task BoundAsync(Task call, TimeSpan bound, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call.WaitAsync(Clamp(bound), TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            HandOver.Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call into the page whose answer must be let go (a handle of the page) within
    /// the bound, as <see cref="BoundAsync{T}(Task{T}, TimeSpan, CancellationToken)"/> does; an
    /// answer that comes after the wait stopped is let go when it comes.
    /// </summary>
    /// <typeparam name="T">The type of the answer of the call.</typeparam>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take; below zero counts as zero, and an infinite bound waits as long as the call.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the call; the caller lets it go.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    public static async Task<T> BoundOwnedAsync<T>(Task<T> call, TimeSpan bound, CancellationToken cancellationToken)
        where T : IAsyncDisposable
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return await call.WaitAsync(Clamp(bound), TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            HandOver.Observe(call);
            _ = call.ContinueWith(
                static done => HandOver.Observe(done.Result.DisposeAsync().AsTask()),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    // A bound the wait takes: a bound that passed already is zero, and the infinite one stays.
    private static TimeSpan Clamp(TimeSpan bound) =>
        bound < TimeSpan.Zero && bound != Timeout.InfiniteTimeSpan ? TimeSpan.Zero : bound;
}
