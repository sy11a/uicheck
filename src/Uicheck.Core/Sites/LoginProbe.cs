using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The probe of the login of a site: it tells whether the user is signed in (decision
/// 0002 B4). The core owns the browser, so the probe lives here and not in the command
/// line: every command of a site asks the probe before it works.
/// </summary>
public static class LoginProbe
{
    // The time the probe waits for its element when the caller names none.
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Checks the login of a site in a context of a browser. The probe opens a page of
    /// its own, goes to the URL of the probe and waits for the element of the probe to be
    /// there. The page is closed again.
    /// </summary>
    /// <param name="context">The context of the browser that holds the login.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="timeout">The time the probe waits for its element.</param>
    /// <param name="cancellationToken">The token that stops the probe.</param>
    /// <returns>
    /// Null when the login is alive; the answer of a lost login or of a site that is not
    /// there otherwise.
    /// </returns>
    [CLSCompliant(false)]
    public static async Task<Answer?> CheckAsync(
        IBrowserContext context,
        SiteProfile profile,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        TimeSpan wait = timeout > TimeSpan.Zero ? timeout : _defaultTimeout;
        IPage page = await context.NewPageAsync().ConfigureAwait(false);
        try
        {
            if (!await GoAsync(page, profile.LoginProbe.Url, wait).ConfigureAwait(false))
            {
                // The site is not there: the probe cannot tell anything about the login.
                return SiteAddress.Unavailable(profile.LoginProbe.Url);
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
    internal static Answer Expired(SiteProfile profile)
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

    // Goes to the URL of the probe: false when the site is not there.
    internal static async Task<bool> GoAsync(IPage page, Uri url, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(url);

        try
        {
            _ = await page.GotoAsync(
                url.AbsoluteUri,
                new PageGotoOptions { Timeout = (float)timeout.TotalMilliseconds })
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The site is not there: the name of the host, the name of the page and the
            // reason of the failure never reach an answer.
            return false;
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
