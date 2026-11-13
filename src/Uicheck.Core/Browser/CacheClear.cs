using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The clear of the cache: the browser side only (decision 0002 B7). The HTTP cache of the
/// browser, and the cache storage and the service workers of the origin of the site (never
/// of the origin of the page), go away; the cookies and the local storage stay, so the
/// login survives. Then the session gets a fresh context and page on the URL the page had.
/// </summary>
/// <remarks>
/// The queue of the host runs one command at a time, so no other command uses the session
/// while its context is replaced. Until the swap, a failure leaves the old context as it
/// was; after it, the session keeps the fresh context on the URL of the page, and only a
/// fresh page that is gone makes the next command restart it as a dead page.
/// </remarks>
internal static class CacheClear
{
    /// <summary>
    /// The only argument of the cache command that clears.
    /// </summary>
    internal const string Argument = "clear";

    // The answer of a session whose page is not there: the line of the other commands.
    private const string Closed = "browser closed: run the command again";

    // The time the whole clear may take.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(45);

    // The time the page may take to come back on the fresh context.
    private static readonly TimeSpan _reopenTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Clears the cache of the browser for the session and gives it a fresh context.
    /// </summary>
    /// <param name="session">The session whose context is replaced.</param>
    /// <param name="host">The browser of the host.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    internal static async Task<Answer> RunAsync(
        HostSession session,
        IHostBrowser host,
        SiteProfile profile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(profile);

        if (session.Browser is not { } old || old.Context is not { } context || old.Page is not { } page || page.IsClosed)
        {
            return new Answer(Closed, ExitCode.Unavailable);
        }

        if (Target(page, session) is not { } url)
        {
            // The page is on no page of the web, and the session never was: nothing is
            // cleared.
            return new Answer(Closed, ExitCode.Unavailable);
        }

        if (Refuse(context, session, profile) is { } refused)
        {
            return refused;
        }

        string origin = SiteAddress.Origin(profile.BaseUrl);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        CancellationToken token = deadline.Token;

        // The fresh browser belongs to this method until the swap hands it to the session.
        SessionBrowser? pending = new(session, host);
        try
        {
            // On the old context: nothing of the session changes until the swap. The state
            // of the login of the old context is read right before the fresh one opens.
            await ClearAsync(context, page, origin, token).ConfigureAwait(false);

            Answer? refusal = await pending
                .OpenAsync(profile, session.Context.Paths, context, token)
                .ConfigureAwait(false);
            if (refusal is not null)
            {
                return refusal;
            }

            SessionBrowser fresh = pending;
            pending = null;
            return await SwapAsync(session, old, fresh, url, origin, cancellationToken, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Timeout();
        }
        finally
        {
            // A fresh browser that never reached the session goes away.
            pending?.Dispose();
        }
    }

    // The swap: the session holds the fresh browser, the tables of the session start again
    // as after a mark, the old context is closed, and the fresh page goes where the old one
    // was. The session keeps the fresh browser from here on; only a fresh page that is gone
    // sends the session down the path of a dead page.
    private static async Task<Answer> SwapAsync(
        HostSession session,
        ISessionBrowser old,
        SessionBrowser fresh,
        Uri url,
        string origin,
        CancellationToken cancellationToken,
        CancellationToken token)
    {
        session.Browser = fresh;

        // As after a mark: the tables start again and the next mark is given, never the
        // mark 0 again. The refs belong to the old page.
        session.ResetRefs();
        fresh.Reset();
        _ = session.NextMark();

        if (old is SessionBrowser browser)
        {
            await browser.CloseAsync(token).ConfigureAwait(false);
        }
        else
        {
            old.Dispose();
        }

        try
        {
            IPage page = fresh.Page ?? throw new PlaywrightException(Closed);
            _ = await page
                .GotoAsync(
                    url.AbsoluteUri,
                    new PageGotoOptions
                    {
                        Timeout = (float)_reopenTimeout.TotalMilliseconds,
                        WaitUntil = WaitUntilState.Load,
                    })
                .WaitAsync(token)
                .ConfigureAwait(false);
            return Cleared(origin);
        }
        catch (Exception exception) when (
            exception is PlaywrightException or TimeoutException or OperationCanceledException)
        {
            // The fresh page did not come back where the old one was. The session keeps the
            // fresh browser: it is live and carries the login. The URL stays the one the
            // page goes to, for the next clear and for a restart.
            session.LastUrl = url;

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            if (Failed(fresh, url, exception) is { } answer)
            {
                return answer;
            }

            // Any other failure of the page: the map of the command answers it.
            throw;
        }
    }

    // The answer of a fresh page that did not come back: null for a failure that the map
    // of the command answers.
    private static Answer? Failed(SessionBrowser fresh, Uri url, Exception exception)
    {
        if (exception is PlaywrightException && BrowserCommand.IsNavigationFailure(exception))
        {
            // The site is not there: the answer of a failed open. The page is live.
            return SiteAddress.Unavailable(url);
        }

        // Gone is decided from the state of the page alone, never from the words of a
        // message: a page closed by itself or with its context, or no page at all.
        if (fresh.IsDead || fresh.Page is null)
        {
            // The fresh page or its context is gone: the session takes the path of a dead
            // page, and the next command restarts it on the URL.
            fresh.MarkDead();
            return new Answer(Closed, ExitCode.Unavailable);
        }

        return exception is PlaywrightException ? null : Timeout();
    }

    // The answer of a clear that may not start: a browser that is not Chromium, or a file
    // of the state of the login that may not be used. The file is checked before anything
    // is cleared, so a refused clear clears nothing.
    private static Answer? Refuse(IBrowserContext context, HostSession session, SiteProfile profile)
    {
        if (context.Browser is { } browser
            && !string.Equals(browser.BrowserType.Name, "chromium", StringComparison.Ordinal))
        {
            // The protocol of the clear belongs to Chromium alone.
            return new Answer("cache clear needs chromium", ExitCode.Unavailable);
        }

        return SessionBrowser.Refusal(StorageState.TryOpenForUse(session.Context.Paths), profile);
    }

    // The URL the fresh page goes to: the URL of the page when it is on the web, and the
    // last URL of the session otherwise (a page that a failed reopen left on a blank or an
    // error page). Null when the session has none.
    private static Uri? Target(IPage page, HostSession session)
    {
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? read) && IsHttp(read))
        {
            return read;
        }

        return session.LastUrl is { } last && IsHttp(last) ? last : null;
    }

    // Clears the HTTP cache of the browser, and the cache storage and the service workers
    // of the origin of the site. The session of the protocol is detached in every case.
    private static async Task ClearAsync(IBrowserContext context, IPage page, string origin, CancellationToken token)
    {
        // Either this method takes the session of the protocol, or the attach sees that
        // nobody waits any more and detaches it itself.
        HandOver handOver = new();
        Task<ICDPSession> made = AttachAsync();
        ICDPSession? cdp = null;
        try
        {
            cdp = await made.WaitAsync(token).ConfigureAwait(false);
            await SendAsync(cdp, origin, token).ConfigureAwait(false);
        }
        finally
        {
            if (cdp is null && handOver.Abandon())
            {
                // The session of the protocol came as the wait stopped.
                cdp = await made.ConfigureAwait(false);
            }

            if (cdp is not null)
            {
                await DetachAsync(cdp, token).ConfigureAwait(false);
            }
        }

        // Attaches the session of the protocol: a session that comes after nobody waits
        // any more detaches itself.
        async Task<ICDPSession> AttachAsync()
        {
            ICDPSession attached = await context.NewCDPSessionAsync(page).ConfigureAwait(false);
            if (!handOver.Claim())
            {
                await DetachAsync(attached, CancellationToken.None).ConfigureAwait(false);
                throw new OperationCanceledException(token);
            }

            return attached;
        }
    }

    // The two calls of the clear: the HTTP cache of the browser, then the cache storage and
    // the service workers of the origin of the site. Cookies and local storage stay.
    private static async Task SendAsync(ICDPSession cdp, string origin, CancellationToken token)
    {
        _ = await cdp.SendAsync("Network.clearBrowserCache").WaitAsync(token).ConfigureAwait(false);
        _ = await cdp
            .SendAsync(
                "Storage.clearDataForOrigin",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["origin"] = origin,
                    ["storageTypes"] = "cache_storage,service_workers",
                })
            .WaitAsync(token)
            .ConfigureAwait(false);
    }

    // Detaches the session of the protocol; the detach goes on without a waiter when the
    // token stops the wait.
    private static async Task DetachAsync(ICDPSession cdp, CancellationToken token)
    {
        try
        {
            await cdp.DetachAsync().WaitAsync(token).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is PlaywrightException or TimeoutException or OperationCanceledException)
        {
            // The session is gone already, or the detach goes on without a waiter.
        }
    }

    // The answer of a clear: the origin is the origin of the site, never text of the page.
    private static Answer Cleared(string origin) =>
        new("cache cleared origin=" + origin + " context=new", ExitCode.Ok);

    // The answer of a clear that took too long.
    private static Answer Timeout() => new("timeout: cache", ExitCode.Timeout);

    // Tells whether the URL is an http or https URL.
    private static bool IsHttp(Uri uri)
    {
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
    }
}
