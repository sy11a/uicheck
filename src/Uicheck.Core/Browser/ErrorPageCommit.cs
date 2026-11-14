using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The error page of a navigation that failed. Playwright reports the failure of the
/// navigation (<c>net::ERR_...</c>) as soon as the browser answers it, and Chromium commits
/// its error page (<c>chrome-error://chromewebdata/</c>) a moment later, by itself: a
/// navigation that starts before that commit is interrupted by it. A navigation that fails
/// waits for that commit before its failure goes on, so the next navigation of the page
/// finds it settled.
/// </summary>
internal static class ErrorPageCommit
{
    // The time the error page may take to commit after the failure.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Runs a navigation of the page. When it fails because the site is not there, the
    /// failure goes on once the error page of the browser committed, or after a short time
    /// at most; an aborted navigation (no error page comes) and any other failure go on at
    /// once.
    /// </summary>
    /// <typeparam name="T">The result of the navigation.</typeparam>
    /// <param name="page">The page that navigates.</param>
    /// <param name="navigate">The navigation.</param>
    /// <param name="cancellationToken">The token that stops the wait for the error page.</param>
    /// <returns>The result of the navigation.</returns>
    internal static async Task<T> SettledAsync<T>(
        IPage page,
        Func<Task<T>> navigate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(navigate);

        // The watch is armed before the navigation starts: the commit may come before the
        // failure is read.
        Watch watch = new(page);
        page.FrameNavigated += watch.Navigated;
        try
        {
            return await navigate().ConfigureAwait(false);
        }
        catch (PlaywrightException exception) when (HasErrorPage(exception))
        {
            await watch.WaitAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
        finally
        {
            page.FrameNavigated -= watch.Navigated;
        }
    }

    // Tells whether the failure is a navigation that the browser answers with its error
    // page: a site that is not there, never an aborted navigation.
    private static bool HasErrorPage(PlaywrightException exception) =>
        BrowserCommand.IsNavigationFailure(exception) && !IsAborted(exception);

    /// <summary>
    /// Tells whether the failure of a navigation call is a navigation the browser aborted
    /// (<c>net::ERR_ABORTED</c>: a 204 answer, for one): the page stays where it was, and
    /// no error page comes. A download is not one of them: Playwright fails its navigation
    /// with "Download is starting", which is no <c>net::ERR_</c> failure.
    /// </summary>
    /// <param name="exception">The failure of the navigation call.</param>
    /// <returns>True when the browser aborted the navigation.</returns>
    internal static bool IsAborted(PlaywrightException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Message.Contains("net::ERR_ABORTED", StringComparison.OrdinalIgnoreCase);
    }

    // The watch of one navigation: it notes the commit of the main frame on the error page
    // of the browser.
    private sealed class Watch
    {
        private readonly IPage _page;

        private readonly TaskCompletionSource _committed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Watch(IPage page)
        {
            _page = page;
            Navigated = (_, frame) => OnNavigated(frame);
        }

        // The handler of the navigations of the page.
        public EventHandler<IFrame> Navigated { get; }

        // Waits for the commit of the error page; the wait never throws: a page that does
        // not settle in time, or a command that stops, is left as it is.
        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _committed.Task.WaitAsync(_timeout, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
            {
                // The error page did not come in time, or the command stops.
            }
        }

        private void OnNavigated(IFrame frame)
        {
            if (frame != _page.MainFrame
                || !frame.Url.StartsWith("chrome-error:", StringComparison.Ordinal))
            {
                return;
            }

            _ = _committed.TrySetResult();
        }
    }
}
