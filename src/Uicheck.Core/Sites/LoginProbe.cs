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

    /// <summary>
    /// Checks the login of a site in a context of a browser. The probe opens a page of
    /// its own, goes to the URL of the probe and waits for the element of the probe to be
    /// there. The page is closed again. A caller that follows the pages of the context gets the
    /// page of the probe as soon as it is made, before it navigates, and knows it as the probe's
    /// own.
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
        cancellationToken.ThrowIfCancellationRequested();

        TimeSpan wait = timeout > TimeSpan.Zero ? timeout : _defaultTimeout;
        IPage page = await context.NewPageAsync().ConfigureAwait(false);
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

            if (!await WaitForProbeAsync(page, profile, wait).ConfigureAwait(false))
            {
                // The element of the probe is not there: the login is lost.
                return Expired(profile);
            }

            return null;
        }
        finally
        {
            await CloseAsync(page).ConfigureAwait(false);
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
        return new Answer("login expired: run uicheck login " + profile.Name, ExitCode.Unavailable);
    }

    /// <summary>
    /// Tells whether the element of the probe is there now, without waiting for it.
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
            return await page.Locator(profile.LoginProbe.Selector).First
                .IsVisibleAsync()
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The page is gone or the selector is wrong: the probe is not there.
            return false;
        }
    }

    // Goes to the URL of the probe: null when the page came. A failed connection goes once
    // more after a pause, as open does (ErrorPageCommit.RetriedAsync); a page that did not
    // come in time is a site timeout (exit 4), any other failure a site that is not there
    // (exit 3). The name of the page and the reason of the failure never reach an answer.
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
                async () => await page.GotoAsync(
                    url.AbsoluteUri,
                    new PageGotoOptions { Timeout = (float)timeout.TotalMilliseconds })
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

    // Waits for the element of the probe: false when it does not come.
    private static async Task<bool> WaitForProbeAsync(IPage page, SiteProfile profile, TimeSpan timeout)
    {
        try
        {
            await page.Locator(profile.LoginProbe.Selector).First
                .WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = (float)timeout.TotalMilliseconds,
                })
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The element of the probe did not come: the login is lost.
            return false;
        }
    }

    // Closes the page of the probe: a page that is already gone is no failure.
    private static async Task CloseAsync(IPage page)
    {
        try
        {
            await page.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The page is gone already.
        }
    }

    // The failure of a call of Playwright: the errors of the browser come as a
    // PlaywrightException, and the calls that ran out of time come as a
    // TimeoutException. Both of them are the failure of the probe.
    private static bool IsFailure(Exception exception) =>
        exception is PlaywrightException or TimeoutException;
}
