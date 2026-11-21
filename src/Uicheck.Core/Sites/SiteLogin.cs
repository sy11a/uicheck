using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The login of a site: the browser that the operator signs in by hand, and the check of
/// a login that is already there (decision 0002 B4).
/// </summary>
public static class SiteLogin
{
    // The time between two looks at the pages of the browser.
    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(1);

    // The clock of the sign-in.
    private static readonly TimeProvider _time = TimeProvider.System;

    /// <summary>
    /// The time the probe waits for the element of the probe.
    /// </summary>
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Signs in to a site by hand: the browser opens, the operator signs in, and the
    /// state of the login is saved when the probe of the site tells that the login is
    /// alive. No password is ever stored: only the state of the browser is.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="timeout">The time the operator may take to sign in.</param>
    /// <param name="headless">Runs the browser without a window (for the tests).</param>
    /// <param name="cancellationToken">The token that stops the sign-in.</param>
    /// <returns>The answer of the sign-in: the line and the code of the caller.</returns>
    public static async Task<Answer> SignInAsync(
        SiteProfile profile,
        IStatePaths paths,
        TimeSpan timeout,
        bool headless,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            IBrowser browser = await playwright.Chromium.LaunchAsync(LaunchOptions(profile, headless)).ConfigureAwait(false);
            try
            {
                return await WaitForLoginAsync(browser, profile, paths, timeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                await CloseAsync(browser).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            return Failure(exception);
        }
    }

    /// <summary>
    /// Checks the login of a site: the state of the login must be there, and the probe of
    /// the site must tell that it is alive.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="timeout">The time the probe waits for its element.</param>
    /// <param name="cancellationToken">The token that stops the check.</param>
    /// <returns>The answer of the check: the line and the code of the caller.</returns>
    public static async Task<Answer> CheckAsync(
        SiteProfile profile,
        IStatePaths paths,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);

        StorageStateUse use = StorageState.TryOpenForUse(paths);
        if (use.Status is StorageStateStatus.Refused)
        {
            return new Answer(use.Message ?? "login failed", ExitCode.Unavailable);
        }

        if (use.Status is not StorageStateStatus.Ready || use.Json is null)
        {
            // There is no login to use: the operator must sign in to the site.
            return LoginProbe.Expired(profile);
        }

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            IBrowser browser = await playwright.Chromium.LaunchAsync(LaunchOptions(profile, headless: true)).ConfigureAwait(false);
            try
            {
                IBrowserContext context = await browser
                    .NewContextAsync(new BrowserNewContextOptions { StorageState = use.Json })
                    .ConfigureAwait(false);
                Answer? answer = await LoginProbe
                    .CheckAsync(context, profile, timeout, cancellationToken)
                    .ConfigureAwait(false);
                return answer ?? new Answer("login ok: " + profile.Name, ExitCode.Ok);
            }
            finally
            {
                await CloseAsync(browser).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            return Failure(exception);
        }
    }

    // Waits for the operator to sign in: the pages of the browser are looked at, and the
    // probe of the site has the last word.
    private static async Task<Answer> WaitForLoginAsync(
        IBrowser browser,
        SiteProfile profile,
        IStatePaths paths,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        IBrowserContext context = await browser.NewContextAsync().ConfigureAwait(false);
        IPage page = await context.NewPageAsync().ConfigureAwait(false);
        Uri start = profile.LoginUrl ?? profile.BaseUrl;
        Answer? notThere = await LoginProbe
            .GoAsync(page, start, TimeSpan.FromSeconds(30), cancellationToken)
            .ConfigureAwait(false);
        if (notThere is not null)
        {
            // The site did not answer in time, or it is not there.
            return notThere;
        }

        DateTimeOffset deadline = _time.GetUtcNow() + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!browser.IsConnected)
            {
                return Aborted();
            }

            IReadOnlyList<IPage> pages = context.Pages;
            if (pages.Count is 0)
            {
                // Every page of the browser is closed: the operator closed the browser.
                return Aborted();
            }

            if (await ProbeShowsAsync(pages, profile).ConfigureAwait(false))
            {
                Answer? answer = await LoginProbe
                    .CheckAsync(context, profile, ProbeTimeout, cancellationToken)
                    .ConfigureAwait(false);
                if (answer is null)
                {
                    return await SaveAsync(context, profile, paths).ConfigureAwait(false);
                }
            }

            if (_time.GetUtcNow() >= deadline)
            {
                return TimedOut(timeout);
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // Tells whether the element of the probe is there in one of the pages of the browser.
    private static async Task<bool> ProbeShowsAsync(IReadOnlyList<IPage> pages, SiteProfile profile)
    {
        foreach (IPage page in pages)
        {
            if (page.IsClosed)
            {
                continue;
            }

            if (await LoginProbe.IsVisibleAsync(page, profile).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    // Saves the state of the browser: it is the state of the login, and it belongs to the
    // user alone.
    private static async Task<Answer> SaveAsync(IBrowserContext context, SiteProfile profile, IStatePaths paths)
    {
        string json = await context.StorageStateAsync().ConfigureAwait(false);
        if (!StorageState.Save(paths, json))
        {
            return new Answer("login failed", ExitCode.Unavailable);
        }

        return new Answer("login saved: " + profile.Name, ExitCode.Ok);
    }

    // The options of the browser of the site: the browser of the system when the profile
    // names a channel, the browser of Playwright otherwise.
    private static BrowserTypeLaunchOptions LaunchOptions(SiteProfile profile, bool headless)
    {
        BrowserTypeLaunchOptions options = new() { Headless = headless };
        if (profile.Channel is { } channel)
        {
            options.Channel = channel;
        }

        return options;
    }

    // Closes the browser: a browser that is gone already is no failure.
    private static async Task CloseAsync(IBrowser browser)
    {
        try
        {
            await browser.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            // The browser is gone already.
        }
    }

    // The answer of a browser that is not there: the browser of Playwright is not
    // installed, or the browser of the system does not start.
    private static Answer Failure(Exception exception)
    {
        if (IsBrowserMissing(exception))
        {
            return new Answer("browser not installed", ExitCode.Unavailable);
        }

        return new Answer("login failed", ExitCode.Unavailable);
    }

    // Tells whether the browser is not installed: the message of Playwright says so, and
    // it never reaches an answer.
    internal static bool IsBrowserMissing(Exception exception)
    {
        string message = exception.Message;
        return message.Contains("download new browsers", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase);
    }

    // The failure of a call of Playwright: the errors of the browser come as a
    // PlaywrightException, and the calls that ran out of time come as a
    // TimeoutException. Both of them are the failure of the login.
    private static bool IsFailure(Exception exception) =>
        exception is PlaywrightException or TimeoutException;

    // The answer of a sign-in that the operator stopped by closing the browser.
    private static Answer Aborted() =>
        new("login aborted: the browser was closed", ExitCode.Unavailable);

    // The answer of a sign-in that took too long.
    private static Answer TimedOut(TimeSpan timeout)
    {
        int minutes = (int)timeout.TotalMinutes;
        return new Answer(
            string.Create(CultureInfo.InvariantCulture, $"login timed out after {minutes} min"),
            ExitCode.Timeout);
    }
}
