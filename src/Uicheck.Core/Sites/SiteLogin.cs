using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The login of a site: the browser that the operator signs in by hand, and the check of
/// a login that is already there.
/// </summary>
public static class SiteLogin
{
    // The time between two looks at the pages of the browser.
    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(1);

    // The clock of the sign-in.
    private static readonly TimeProvider _time = TimeProvider.System;

    // The time the driver of Playwright may take to start.
    private static readonly TimeSpan _driverStart = TimeSpan.FromSeconds(30);

    // The time a launch may take: the driver's own bound of a launch (180 s), and a margin for
    // its answer. Past it the driver itself does not answer.
    private static readonly TimeSpan _launch = TimeSpan.FromSeconds(190);

    // The time the close of the browser may take; past it the end of the driver takes the
    // browser with it.
    private static readonly TimeSpan _browserClose = TimeSpan.FromSeconds(5);

    // The time the end of the driver may take; past it the driver, whose input is closed,
    // leaves alone.
    private static readonly TimeSpan _driverEnd = TimeSpan.FromSeconds(10);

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
        Answer answer = await SignInAsync(
            profile,
            paths,
            timeout,
            headless,
            async () => await Playwright.CreateAsync().ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Signs in to a site by hand with the driver of Playwright the caller starts, as
    /// <see cref="SignInAsync(SiteProfile, IStatePaths, TimeSpan, bool, CancellationToken)"/>
    /// does. Internal for the tests: they give a driver whose calls never answer.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="timeout">The time the operator may take to sign in.</param>
    /// <param name="headless">Runs the browser without a window (for the tests).</param>
    /// <param name="start">Starts the driver of Playwright.</param>
    /// <param name="cancellationToken">The token that stops the sign-in.</param>
    /// <returns>The answer of the sign-in: the line and the code of the caller.</returns>
    internal static async Task<Answer> SignInAsync(
        SiteProfile profile,
        IStatePaths paths,
        TimeSpan timeout,
        bool headless,
        Func<Task<IPlaywright>> start,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(start);

        try
        {
            return await WithBrowserAsync(
                start,
                LaunchOptions(profile, headless),
                async browser => await WaitForLoginAsync(browser, profile, paths, timeout, cancellationToken)
                    .ConfigureAwait(false),
                cancellationToken)
                .ConfigureAwait(false);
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
        Answer answer = await CheckAsync(
            profile,
            paths,
            timeout,
            async () => await Playwright.CreateAsync().ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Checks the login of a site with the driver of Playwright the caller starts, as
    /// <see cref="CheckAsync(SiteProfile, IStatePaths, TimeSpan, CancellationToken)"/> does.
    /// Internal for the tests: they give a driver whose calls never answer.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="timeout">The time the probe waits for its element.</param>
    /// <param name="start">Starts the driver of Playwright.</param>
    /// <param name="cancellationToken">The token that stops the check.</param>
    /// <returns>The answer of the check: the line and the code of the caller.</returns>
    internal static async Task<Answer> CheckAsync(
        SiteProfile profile,
        IStatePaths paths,
        TimeSpan timeout,
        Func<Task<IPlaywright>> start,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(start);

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
            return await WithBrowserAsync(
                start,
                LaunchOptions(profile, headless: true),
                async browser =>
                {
                    IBrowserContext context = await LoginCall
                        .MakeAsync(
                            browser.NewContextAsync(new BrowserNewContextOptions { StorageState = use.Json }),
                            LoginCall.Bound,
                            cancellationToken)
                        .ConfigureAwait(false);
                    Answer? answer = await LoginProbe
                        .CheckAsync(context, profile, timeout, cancellationToken)
                        .ConfigureAwait(false);
                    return answer ?? new Answer("login ok: " + profile.Name, ExitCode.Ok);
                },
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            return Failure(exception);
        }
    }

    // Starts the driver of Playwright and launches the browser of the site in it, each within
    // its bound, and runs the work with the browser. The browser is closed after the work, and
    // the driver ends, each within its bound: a close or an end that does not come in time goes
    // on alone, and the answer of the work stands.
    private static async Task<Answer> WithBrowserAsync(
        Func<Task<IPlaywright>> start,
        BrowserTypeLaunchOptions options,
        Func<IBrowser, Task<Answer>> work,
        CancellationToken cancellationToken)
    {
        IPlaywright playwright = await LoginCall
            .StartAsync(start(), _driverStart, _driverEnd, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            IBrowser browser = await LoginCall
                .MakeAsync(playwright.Chromium.LaunchAsync(options), _launch, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                return await work(browser).ConfigureAwait(false);
            }
            finally
            {
                // A browser that is gone already is no failure. A stopped command does not wait
                // for the close: the end of the driver takes the browser with it.
                await LoginCall
                    .CloseAsync(browser.CloseAsync(), _browserClose, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            // The driver takes with it a browser whose close was given up.
            await LoginCall.EndAsync(playwright, _driverEnd, cancellationToken).ConfigureAwait(false);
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
        IBrowserContext context = await LoginCall
            .MakeAsync(browser.NewContextAsync(), LoginCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        IPage page = await LoginCall
            .MakeAsync(context.NewPageAsync(), LoginCall.Bound, cancellationToken)
            .ConfigureAwait(false);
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

            if (await ProbeShowsAsync(pages, profile, deadline, cancellationToken).ConfigureAwait(false))
            {
                Answer? answer = await LoginProbe
                    .CheckAsync(context, profile, ProbeTimeout, cancellationToken)
                    .ConfigureAwait(false);
                if (answer is null)
                {
                    return await SaveAsync(context, profile, paths, cancellationToken).ConfigureAwait(false);
                }
            }

            if (_time.GetUtcNow() >= deadline)
            {
                return TimedOut(timeout);
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // Tells whether the element of the probe is there in one of the pages of the browser. The
    // stop of the command and the deadline of the sign-in are read between two pages: a page
    // whose look did not answer in time holds the sign-in one look at most.
    private static async Task<bool> ProbeShowsAsync(
        IReadOnlyList<IPage> pages,
        SiteProfile profile,
        DateTimeOffset deadline,
        CancellationToken cancellationToken)
    {
        foreach (IPage page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_time.GetUtcNow() >= deadline)
            {
                // The caller answers the sign-in that took too long.
                return false;
            }

            if (page.IsClosed)
            {
                continue;
            }

            // The look has its own bound; the stop of the command ends the wait for it at once,
            // and the look goes on alone, observed.
            Task<bool> look = LoginProbe.IsVisibleAsync(page, profile);
            if (await LoginCall.BoundAsync(look, Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    // Saves the state of the browser: it is the state of the login, and it belongs to the
    // user alone. A state that does not come within the bound is a timeout: nothing is saved.
    private static async Task<Answer> SaveAsync(
        IBrowserContext context,
        SiteProfile profile,
        IStatePaths paths,
        CancellationToken cancellationToken)
    {
        string json = await LoginCall
            .BoundAsync(context.StorageStateAsync(), LoginCall.Bound, cancellationToken)
            .ConfigureAwait(false);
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

    // The answer of a failure of the login. A call of the browser that did not answer in time
    // (a bound of the login, or the driver's own bound of a launch) is a timeout of the
    // command, as a command of the host answers it. Otherwise the browser is not there: the
    // browser of Playwright is not installed, or the browser of the system does not start.
    private static Answer Failure(Exception exception)
    {
        if (exception is TimeoutException)
        {
            return new Answer("timeout: login", ExitCode.Timeout);
        }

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
    // TimeoutException. Both of them end the login (see Failure).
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
