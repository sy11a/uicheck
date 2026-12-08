using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The probe of the login of a site: it tells whether the user is signed in. The
/// core owns the browser, so the probe lives here and not in the command
/// line: every command of a site asks the probe before it works.
/// </summary>
public static class LoginProbe
{
    // The time the probe waits for its element when the caller names none.
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(10);

    // The head of the answer of a lost login.
    private const string ExpiredHead = "login expired: ";

    // The head of the answer of a lost login whose saved state was renewed while the session was up.
    private const string RenewedHead = "login renewed: ";

    /// <summary>
    /// Checks the login of a site in a context of a browser. The probe opens a page of
    /// its own, goes to the URL of the probe and waits for the element of the probe to be
    /// there. The page is closed again. A caller that follows the pages of the context gets the
    /// page of the probe as soon as it is made, before it navigates, and knows it as the probe's
    /// own. A page that does not come within <see cref="LoginCall.Bound"/> fails the probe as a
    /// timeout, and is closed when it comes; a close that does not end within
    /// <see cref="LoginCall.PageClose"/> is given up, and the answer of the probe stands. The
    /// go-to and the wait for the element each wait the timeout and <see cref="LoginCall.Margin"/>
    /// at most: a go-to the driver does not answer in time is a site that did not answer in time,
    /// and a wait for the element the driver does not answer in time fails the probe as a
    /// timeout, never as a lost login.
    /// </summary>
    /// <param name="context">The context of the browser that holds the login.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="timeout">The time the probe waits for its element.</param>
    /// <param name="cancellationToken">The token that stops the probe.</param>
    /// <param name="made">Gets the page of the probe once it is made; null for none.</param>
    /// <returns>
    /// Null when the login is alive; the answer of a lost login, of a site that did not
    /// answer in time or of a site that is not there otherwise.
    /// </returns>
    /// <exception cref="TimeoutException">
    /// The page of the probe did not come in time, or the driver did not answer the wait for the
    /// element in time.
    /// </exception>
    [CLSCompliant(false)]
    public static async Task<Answer?> CheckAsync(
        IBrowserContext context,
        SiteProfile profile,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action<IPage>? made = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(profile);
        Answer? answer = await CheckAsync(context, profile, timeout, made, abandoned: null, cancellationToken)
            .ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Checks the login of a site in a context of a browser, as
    /// <see cref="CheckAsync(IBrowserContext, SiteProfile, TimeSpan, CancellationToken, Action{IPage})"/>
    /// does; a caller that follows the pages of the context lets go of a page whose making the
    /// probe stopped waiting for.
    /// </summary>
    /// <param name="context">The context of the browser that holds the login.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="timeout">The time the probe waits for its element.</param>
    /// <param name="made">Gets the page of the probe once it is made; null for none.</param>
    /// <param name="abandoned">
    /// Gets the making of the page of the probe when the probe stopped waiting for it, and lets
    /// go of its page; null: the probe closes the page when it comes.
    /// </param>
    /// <param name="cancellationToken">The token that stops the probe.</param>
    /// <returns>
    /// Null when the login is alive; the answer of a lost login, of a site that did not
    /// answer in time or of a site that is not there otherwise.
    /// </returns>
    /// <exception cref="TimeoutException">
    /// The page of the probe did not come in time, or the driver did not answer the wait for the
    /// element in time.
    /// </exception>
    internal static async Task<Answer?> CheckAsync(
        IBrowserContext context,
        SiteProfile profile,
        TimeSpan timeout,
        Action<IPage>? made,
        Action<Task<IPage>>? abandoned,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        TimeSpan wait = timeout > TimeSpan.Zero ? timeout : _defaultTimeout;
        IPage page = await MakeAsync(context, abandoned, cancellationToken).ConfigureAwait(false);
        made?.Invoke(page);
        try
        {
            Answer? notThere = await GoAsync(page, profile.LoginProbe.Url, wait, cancellationToken)
                .ConfigureAwait(false);
            if (notThere is not null)
            {
                // The site did not answer: the probe cannot tell anything about the login.
                return notThere;
            }

            if (!await WaitForProbeAsync(page, profile, wait, cancellationToken).ConfigureAwait(false))
            {
                // The element of the probe is not there: the login is lost.
                return Expired(profile);
            }

            return null;
        }
        finally
        {
            // A page that is gone already is no failure, and a close that does not end in time
            // goes on alone: the answer stands.
            await LoginCall
                .CloseAsync(page.CloseAsync(), LoginCall.PageClose, cancellationToken)
                .ConfigureAwait(false);

            // The close gives up its wait at a stop, and says nothing of it: the stop goes on here.
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// The answer of a lost login: the operator must sign in to the site again.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>The answer of the caller.</returns>
    public static Answer Expired(SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new Answer(ExpiredHead + "run uicheck login " + profile.Name, ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a lost login whose saved state was renewed while the session was up: the
    /// file of the state of the login holds other text than the session recorded when it last
    /// opened from the file, and a restart of the session picks the renewed sign-in up. Every
    /// other case keeps the answer of the probe: the answer is not a lost login (a site that
    /// did not answer in time or is not there), the file holds the same state, the file is
    /// gone or may not be used, or the session recorded no text of the file.
    /// </summary>
    /// <param name="probe">The answer of the probe.</param>
    /// <param name="use">The file of the state of the login, as the reader of the file read it.</param>
    /// <param name="state">The text of the file of the state as the last open of the session from the file read it; null when no open read it.</param>
    /// <returns>The answer of the caller.</returns>
    internal static Answer RenewedOrProbe(Answer probe, StorageStateUse use, string? state)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(use);

        return probe.Line.StartsWith(ExpiredHead, StringComparison.Ordinal)
            && use.Status is StorageStateStatus.Ready
            && state is not null
            && !string.Equals(use.Json, state, StringComparison.Ordinal)
            ? new Answer(RenewedHead + "rerun after uicheck stop", ExitCode.Unavailable)
            : probe;
    }

    /// <summary>
    /// Tells whether the element of the probe is there now, without waiting for it. The look
    /// itself waits <see cref="LoginCall.Bound"/> at most: a page that does not answer in time
    /// does not show the probe now.
    /// </summary>
    /// <param name="page">The page of the browser.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>True when the element of the probe is visible.</returns>
    internal static async Task<bool> IsVisibleAsync(IPage page, SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(profile);

        try
        {
            Task<bool> look = page.Locator(profile.LoginProbe.Selector).First.IsVisibleAsync();
            return await LoginCall.BoundAsync(look, LoginCall.Bound, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The page is gone, the selector is wrong or the page did not answer in time: the
            // probe is not there.
            return false;
        }
    }

    // Goes to the URL of the probe: null when the page came. A failed connection goes once
    // more after a pause, as open does (ErrorPageCommit.RetriedAsync); a page that did not
    // come in time is a site timeout (exit 4), any other failure a site that is not there
    // (exit 3). The name of the page and the reason of the failure never reach an answer. Each
    // try waits the timeout and the margin at most: a go-to the driver does not answer in time
    // goes on alone, observed, and is a site timeout too; a stop ends the wait at once.
    internal static async Task<Answer?> GoAsync(
        IPage page,
        Uri url,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(url);

        try
        {
            _ = await ErrorPageCommit.RetriedAsync(
                page,
                async () => await LoginCall
                    .BoundAsync(
                        page.GotoAsync(
                            url.AbsoluteUri,
                            new PageGotoOptions { Timeout = (float)timeout.TotalMilliseconds }),
                        timeout + LoginCall.Margin,
                        cancellationToken)
                    .ConfigureAwait(false),
                cancellationToken)
                .ConfigureAwait(false);
            return null;
        }
        catch (TimeoutException)
        {
            // The site did not answer in time: it may be slow, not gone.
            return SiteAddress.TimedOut(url);
        }
        catch (PlaywrightException)
        {
            // The site is not there.
            return SiteAddress.Unavailable(url);
        }
    }

    // Waits for the element of the probe: false when it does not come. The wait waits the
    // timeout and the margin at most: a driver that does not answer it in time fails the probe
    // with the timeout of the bound, which tells nothing of the login, and the wait goes on
    // alone, observed. Only the driver's own failure of the wait (its own timeout among them)
    // tells that the element did not come. A stop ends the wait at once.
    private static async Task<bool> WaitForProbeAsync(
        IPage page,
        SiteProfile profile,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Task? wait = null;
        try
        {
            wait = page.Locator(profile.LoginProbe.Selector).First
                .WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = (float)timeout.TotalMilliseconds,
                });
            await LoginCall.BoundAsync(wait, timeout + LoginCall.Margin, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (IsFailure(exception) && wait is null or { IsFaulted: true })
        {
            // The driver refused the wait, or answered it with a failure: the element of the
            // probe did not come, and the login is lost.
            return false;
        }
    }

    // Makes the page of the probe within the bound: a page that does not come in time fails the
    // probe as a timeout, and the caller, or else the probe, lets it go when it comes.
    private static async Task<IPage> MakeAsync(
        IBrowserContext context,
        Action<Task<IPage>>? abandoned,
        CancellationToken cancellationToken)
    {
        if (abandoned is null)
        {
            return await LoginCall
                .MakeAsync(context.NewPageAsync(), LoginCall.Bound, cancellationToken)
                .ConfigureAwait(false);
        }

        Task<IPage> making = context.NewPageAsync();
        try
        {
            return await making
                .WaitAsync(LoginCall.Bound, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or OperationCanceledException)
        {
            abandoned(making);
            throw;
        }
    }

    // The failure of a call of Playwright: the errors of the browser come as a
    // PlaywrightException, and the calls that ran out of time come as a
    // TimeoutException. Both of them are the failure of the probe.
    private static bool IsFailure(Exception exception) =>
        exception is PlaywrightException or TimeoutException;
}
