using Microsoft.Playwright;

namespace Uicheck.Core.Sites;

/// <summary>
/// A call of the browser on the way of a login, with a bound of its own: a driver that never
/// answers a call makes it wait without end. Past the bound the call goes on alone, and its end
/// is observed, so its failure never surfaces unseen. A call that makes something fails as a
/// timeout, and what it makes after the wait stopped is let go when it comes; a close that does
/// not end in time is cleanup only: it is given up, and the answer stands. The browser of the
/// host starts, closes and ends its driver through the same calls.
/// </summary>
internal static class LoginCall
{
    /// <summary>
    /// The bound of a call that makes a page or a context, or reads one: the time a context of
    /// the host may take to come.
    /// </summary>
    internal static TimeSpan Bound { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The bound of the close of a page: the close of a tab of the host, below the busy wait of
    /// the host, as a probe of the host holds its one queue.
    /// </summary>
    internal static TimeSpan PageClose { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The time the driver may take to answer a call past the call's own timeout (a go-to or a
    /// wait for an element): past it the driver itself does not answer.
    /// </summary>
    internal static TimeSpan Margin { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Waits for a call of the browser within the bound.
    /// </summary>
    /// <typeparam name="T">The type of the answer of the call.</typeparam>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The answer of the call.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The wait was stopped.</exception>
    internal static async Task<T> BoundAsync<T>(Task<T> call, TimeSpan bound, CancellationToken cancellationToken)
    {
        try
        {
            return await call.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call of the browser that answers nothing within the bound, as
    /// <see cref="BoundAsync{T}(Task{T}, TimeSpan, CancellationToken)"/> does.
    /// </summary>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the wait.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The wait was stopped.</exception>
    internal static async Task BoundAsync(Task call, TimeSpan bound, CancellationToken cancellationToken)
    {
        try
        {
            await call.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call of the browser that answers nothing within the bound, on the clock given,
    /// as <see cref="BoundAsync(Task, TimeSpan, CancellationToken)"/> does on the clock of the
    /// system.
    /// </summary>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take.</param>
    /// <param name="time">The clock of the bound.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the wait.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The wait was stopped.</exception>
    internal static async Task ClockedAsync(Task call, TimeSpan bound, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            await call.WaitAsync(bound, time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            Observe(call);
            throw;
        }
    }

    /// <summary>
    /// Waits for a call of the browser that makes something within the bound, as
    /// <see cref="BoundAsync{T}(Task{T}, TimeSpan, CancellationToken)"/> does; what the call
    /// makes after the wait stopped is let go (closed) when it comes.
    /// </summary>
    /// <typeparam name="T">The type of what the call makes.</typeparam>
    /// <param name="call">The call of the browser.</param>
    /// <param name="bound">The time the call may take.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>What the call made; the caller owns it.</returns>
    /// <exception cref="TimeoutException">The call did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The wait was stopped.</exception>
    internal static async Task<T> MakeAsync<T>(Task<T> call, TimeSpan bound, CancellationToken cancellationToken)
        where T : IAsyncDisposable
    {
        try
        {
            return await call.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            LetGo(call, static made => Observe(made.DisposeAsync().AsTask()));
            throw;
        }
    }

    /// <summary>
    /// Waits for the start of the driver of Playwright within the bound, as
    /// <see cref="BoundAsync{T}(Task{T}, TimeSpan, CancellationToken)"/> does; a driver that
    /// comes after the wait stopped is ended when it comes (see
    /// <see cref="EndAsync(IPlaywright, TimeSpan, CancellationToken)"/>).
    /// </summary>
    /// <param name="start">The start of the driver.</param>
    /// <param name="bound">The time the start may take.</param>
    /// <param name="end">The time the end of a late driver may take.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The driver; the caller ends it.</returns>
    /// <exception cref="TimeoutException">The driver did not start within the bound.</exception>
    /// <exception cref="OperationCanceledException">The wait was stopped.</exception>
    internal static async Task<IPlaywright> StartAsync(
        Task<IPlaywright> start,
        TimeSpan bound,
        TimeSpan end,
        CancellationToken cancellationToken)
    {
        try
        {
            return await start.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            LetGo(start, made => Observe(EndAsync(made, end, CancellationToken.None)));
            throw;
        }
    }

    /// <summary>
    /// Lets go of a making nobody waits for any more: what it makes is let go when it comes,
    /// on the pool, and the failure of the making or of the let-go is observed.
    /// </summary>
    /// <typeparam name="T">The type of what the call makes.</typeparam>
    /// <param name="call">The making.</param>
    /// <param name="letGo">Lets go of what the making made; it observes what it starts.</param>
    internal static void LetGo<T>(Task<T> call, Action<T> letGo)
    {
        Observe(call);
        Observe(call.ContinueWith(
            done => letGo(done.Result),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default));
    }

    /// <summary>
    /// Waits for a close of the browser within the bound, or until the token stops the wait.
    /// A close that fails (what it closes is gone already) or that is given up goes on alone,
    /// and its end is observed: the close never fails the caller.
    /// </summary>
    /// <param name="close">The close.</param>
    /// <param name="bound">The time the close may take.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the wait.</returns>
    internal static async Task CloseAsync(Task close, TimeSpan bound, CancellationToken cancellationToken)
    {
        try
        {
            await close.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is PlaywrightException or TimeoutException or OperationCanceledException)
        {
            // What the close closes is gone already, or the close goes on alone.
            Observe(close);
        }
    }

    /// <summary>
    /// Waits for a close of the browser within the bound, on the clock given, as
    /// <see cref="CloseAsync(Task, TimeSpan, CancellationToken)"/> does on the clock of the system.
    /// </summary>
    /// <param name="close">The close.</param>
    /// <param name="bound">The time the close may take.</param>
    /// <param name="time">The clock of the bound.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the wait.</returns>
    internal static async Task CloseClockedAsync(Task close, TimeSpan bound, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            await close.WaitAsync(bound, time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is PlaywrightException or TimeoutException or OperationCanceledException)
        {
            // What the close closes is gone already, or the close goes on alone.
            Observe(close);
        }
    }

    /// <summary>
    /// Ends the driver of Playwright, and with it the browser it launched (see
    /// <see cref="EndDriverAsync(IPlaywright)"/>), and waits for the end within the bound; past it the
    /// end goes on alone, observed. The end is cleanup: a dispose that fails never fails the
    /// caller. A stopped command waits for the end a moment only (<see cref="StoppedEnd"/>), and
    /// then its stop goes on: the end goes on alone, as past the bound.
    /// </summary>
    /// <param name="playwright">The driver of Playwright.</param>
    /// <param name="bound">The time the end may take.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The task of the wait.</returns>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    internal static async Task EndAsync(IPlaywright playwright, TimeSpan bound, CancellationToken cancellationToken)
    {
        Task ended = EndDriverAsync(playwright);
        try
        {
            await ended.WaitAsync(bound, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The command stops: the end has a moment more, then goes on alone.
            _ = await Task.WhenAny(ended, Task.Delay(StoppedEnd, TimeProvider.System, CancellationToken.None))
                .ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The driver did not leave in time: its input is closed, so it leaves alone. The
            // answer stands.
        }

        // A command stopped while its driver ended gives no answer.
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Ends the driver of Playwright on a thread of its own and gives the task of that end, which
    /// never fails: a dispose that fails is cleanup that failed. The dispose closes the input of the driver, which
    /// then closes its browsers and leaves, and waits for the driver to leave. That wait has no
    /// bound of its own, so it never runs on a thread of the pool: a long-running task has a
    /// thread of its own, and a driver that never leaves holds that thread, and no command and
    /// no thread of the pool.
    /// </summary>
    /// <param name="playwright">The driver of Playwright.</param>
    /// <returns>The task of the end; the caller may wait for it within a bound of its own.</returns>
    internal static async Task EndDriverAsync(IPlaywright playwright)
    {
        ArgumentNullException.ThrowIfNull(playwright);
        try
        {
            await Task.Factory.StartNew(
                static state => ((IPlaywright)state!).Dispose(),
                playwright,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The end is cleanup: a driver whose input closed leaves alone.
        }
    }

    /// <summary>
    /// Ends the driver of Playwright on a thread of its own, as
    /// <see cref="EndDriverAsync(IPlaywright)"/> does, and waits for the end within the bound
    /// on the thread of the caller; past it the end goes on alone. For a caller that cannot
    /// wait otherwise (a dispose); a dispose that fails counts as an end.
    /// </summary>
    /// <param name="playwright">The driver of Playwright.</param>
    /// <param name="bound">The time the caller waits for the end.</param>
    /// <returns>True when the driver ended within the bound.</returns>
    internal static bool EndDriver(IPlaywright playwright, TimeSpan bound) =>
        ((IAsyncResult)EndDriverAsync(playwright)).AsyncWaitHandle.WaitOne(bound);

    /// <summary>
    /// Waits for the end of a driver (the task <see cref="EndDriverAsync(IPlaywright)"/> gave)
    /// within the bound on the thread of the caller: the wait stops when the bound passed on the
    /// clock given, and the same bound on the clock of the system holds it as well, so a clock
    /// that nobody moves never makes the wait endless. On the clock of the system both are one.
    /// </summary>
    /// <param name="ended">The task of the end of the driver.</param>
    /// <param name="bound">The time the caller waits for the end.</param>
    /// <param name="time">The clock of the bound.</param>
    /// <returns>True when the driver ended within the bound.</returns>
    internal static bool WaitEnd(Task ended, TimeSpan bound, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(ended);
        Task waited = ended.WaitAsync(bound, time, CancellationToken.None);
        Observe(waited);
        _ = ((IAsyncResult)waited).AsyncWaitHandle.WaitOne(bound);
        return ended.IsCompleted;
    }

    /// <summary>
    /// The time a stopped command waits for the end of its driver.
    /// </summary>
    internal static TimeSpan StoppedEnd { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The task of the browser that nobody waits for any more goes on alone: its failure is
    /// read when it comes, so it never surfaces as a failure that nobody saw.
    /// </summary>
    /// <param name="task">The task that goes on without a waiter.</param>
    internal static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
