using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The clear of the cache: the browser side only. The HTTP cache of the
/// browser, and the cache storage and the service workers of the origin of the site (never
/// of the origin of the page), go away; the cookies and the local storage stay, so the
/// login survives. Then the session gets a fresh context and page on the URL the page had;
/// a blank clear (<c>cache clear blank</c>) sends the page to <c>about:blank</c> first and
/// leaves the fresh page there, so nothing is reopened.
/// </summary>
/// <remarks>
/// The queue of the host runs one command at a time, so no other command uses the session
/// while its context is replaced. Until the swap, a failure leaves the old context as it
/// was; after it, the session keeps the fresh context on the URL of the page, and only a
/// fresh page that is gone makes the next command restart it as a dead page.
/// <para>
/// The clear holds the one queue of the host for as long as it runs, up to its deadline of
/// 45 seconds (the page may take <see cref="BrowserCommand.ReopenTimeout"/> of it to come
/// back; a blank clear has no reopen). Meanwhile a command of any other session waits for its turn only as long as the
/// busy wait of the host (5 seconds unless the host is started with another), then answers
/// <c>busy: cache since HH:mm:ss</c> with the exit code of a timeout and runs nothing; the
/// client asks again.
/// </para>
/// </remarks>
internal static class CacheClear
{
    /// <summary>
    /// The only argument of the cache command that clears.
    /// </summary>
    internal const string Argument = "clear";

    /// <summary>
    /// The argument after the clear that leaves the page blank: <c>cache clear blank</c>
    /// sends the page to <c>about:blank</c> before the clear and gives the fresh page no URL,
    /// so no reopen holds the queue of the host. The stale check of a run asks it.
    /// </summary>
    internal const string BlankArgument = "blank";

    // The page of the browser that loads nothing.
    private const string Blank = "about:blank";

    // The answer of a session whose page is not there: the line of the other commands.
    private const string Closed = "browser closed: run the command again";

    // The least time a detach of the session of the protocol is waited for.
    private static readonly TimeSpan _detach = TimeSpan.FromSeconds(1);

    // The deadline of the whole clear: the open of the fresh context, the close of the old
    // one and the reopen of the page all count against it. The cache command passes it.
    internal static TimeSpan Deadline { get; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Clears the cache of the browser for the session with the deadline given: the one path
    /// of the clear. Production passes the deadline of 45 seconds and no step; a test passes
    /// a short deadline, and a step that holds the clear, to reach a timeout or a cancellation.
    /// </summary>
    /// <param name="session">The session whose context is replaced.</param>
    /// <param name="host">The browser of the host.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="blank">True for a blank clear (see <see cref="BlankArgument"/>).</param>
    /// <param name="deadline">The deadline of the whole clear.</param>
    /// <param name="step">
    /// Null in production. A test hook awaited with the token of the deadline once the session
    /// of the protocol is attached and before the clear calls go out, so nothing of the
    /// session has changed yet.
    /// </param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    internal static async Task<Answer> RunAsync(
        HostSession session,
        IHostBrowser host,
        SiteProfile profile,
        bool blank,
        TimeSpan deadline,
        Func<CancellationToken, Task>? step,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(profile);

        if (session.Browser is not { } old || old.Context is not { } context || old.Page is not { } page || page.IsClosed)
        {
            return new Answer(Closed, ExitCode.Unavailable);
        }

        Uri? url = blank ? null : Target(page, session, profile);
        if (!blank && url is null)
        {
            // The page is on no page of the web, the session never was, and the site has
            // no address of the web: nothing is cleared.
            return new Answer(Closed, ExitCode.Unavailable);
        }

        if (Refuse(context, session, profile) is { } refused)
        {
            return refused;
        }

        // The origin of the site with its host in the ASCII (punycode) form: the form the
        // protocol of the browser takes, and the one the answer shows, as every other line.
        string origin = SiteOrigin.Of(profile.BaseUrl);
        using CancellationTokenSource clock = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        clock.CancelAfter(deadline);
        CancellationToken token = clock.Token;

        // The fresh browser belongs to this method until the swap hands it to the session.
        SessionBrowser? pending = new(session, host);
        try
        {
            // On the old context: nothing of the session changes until the swap. The state of the
            // login of the old context is read right before the fresh one opens. The calls to the
            // old page share one bound: a stuck page makes the clear its timeout, no context opens.
            long start = await ClearAsync(context, page, origin, blank, step, token).ConfigureAwait(false);

            Answer? refusal = await OpenFreshAsync(pending, session, profile, context, Left(start), token).ConfigureAwait(false);
            if (refusal is not null)
            {
                return refusal;
            }

            SessionBrowser fresh = pending;
            pending = null;
            return await SwapAsync(session, old, fresh, url, profile, cancellationToken, token).ConfigureAwait(false);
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

    // Opens the fresh context: the refusal of the browser, or the answer of a slow clear when
    // the context does not come in time (the driver just answered, so it is not asked again).
    private static async Task<Answer?> OpenFreshAsync(
        SessionBrowser pending,
        HostSession session,
        SiteProfile profile,
        IBrowserContext context,
        TimeSpan bound,
        CancellationToken token)
    {
        try
        {
            return await pending
                .OpenAsync(profile, session.Context.Paths, context, bound, token)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return Timeout();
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
        Uri? url,
        SiteProfile profile,
        CancellationToken cancellationToken,
        CancellationToken token)
    {
        // The fresh context has the one page: the other tabs of the old one are lost, and the
        // next answer says so.
        fresh.Tabs.NoteLost(BrowserCommand.Lost(old));
        TakeFresh(session, fresh);

        // The old context closes: it is waited for the same short time as the close of a
        // restart, and goes on alone after it.
        await old.CloseAsync(token).ConfigureAwait(false);
        if (url is null)
        {
            // A blank clear: the fresh page stays blank, and the next open sends it on.
            session.NotReopened = null;
            return Cleared(SiteOrigin.Of(profile.BaseUrl));
        }

        return await ReopenAsync(session, fresh, url, profile, cancellationToken, token).ConfigureAwait(false);
    }

    // The fresh page goes where the old one was. Only a fresh page that is gone sends the
    // session down the path of a dead page; any other failure of the page is the command's.
    private static async Task<Answer> ReopenAsync(
        HostSession session,
        SessionBrowser fresh,
        Uri url,
        SiteProfile profile,
        CancellationToken cancellationToken,
        CancellationToken token)
    {
        Task<IResponse?>? navigation = null;
        try
        {
            IPage page = fresh.Page ?? throw new PlaywrightException(Closed);

            // A failed navigation goes on once the error page of the browser committed: the
            // error page never interrupts the next navigation of the fresh page.
            _ = await ErrorPageCommit.SettledAsync(
                page,
                async () =>
                {
                    navigation = page.GotoAsync(
                        url.AbsoluteUri,
                        new PageGotoOptions
                        {
                            Timeout = (float)BrowserCommand.ReopenTimeout.TotalMilliseconds,
                            WaitUntil = WaitUntilState.Load,
                        });
                    return await navigation.WaitAsync(token).ConfigureAwait(false);
                },
                token)
                .ConfigureAwait(false);
            session.NotReopened = null;
            return Cleared(SiteOrigin.Of(profile.BaseUrl));
        }
        catch (Exception exception) when (
            exception is PlaywrightException or TimeoutException or OperationCanceledException)
        {
            if (navigation is not null)
            {
                // The navigation goes on without a waiter, or failed as the wait stopped: its
                // failure is read when it comes.
                HandOver.Observe(navigation);
            }

            Missed(session, url, profile);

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

    // The session takes the fresh browser.
    private static void TakeFresh(HostSession session, SessionBrowser fresh)
    {
        session.Browser = fresh;

        // As after a mark: the next mark is given, never the mark 0 again, and the tables
        // start again at it. The refs belong to the old page.
        session.ResetRefs();

        // As after a restart: the arm of the next native dialog was set for the pages that
        // are gone. The dialogs that came are still said.
        session.Dialogs.Disarm();

        _ = session.NextMark();
        fresh.Reset();
    }

    // The fresh page did not come back where the old one was. The session keeps the fresh
    // browser: it is live and carries the login. The URL stays the one the page goes to, for
    // the next clear and for a restart. The next command that reads the page says once that
    // the page is not there; a restart that brings the page back, any open, or a page that
    // reached the URL by itself clears it.
    private static void Missed(HostSession session, Uri url, SiteProfile profile)
    {
        session.LastUrl = url;
        session.NotReopened = BrowserCommand.Reopened(url, profile);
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

    // The URL the fresh page goes to: the URL of the page when it is on the web, the last
    // URL of the session otherwise (a page that a failed reopen left on a blank or an error
    // page), and the address of the site when the session has none (its first command), as
    // the restart does. Null when the site has no address of the web either. A page that
    // removed its own query in place goes back to the query of the last URL, which the
    // document was loaded with, with the fragment the page has now.
    private static Uri? Target(IPage page, HostSession session, SiteProfile profile)
    {
        Uri? last = session.LastUrl;
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? read) && IsHttp(read))
        {
            return last is not null && IsHttp(last) ? SiteAddress.QueryKept(last, read) : read;
        }

        if (last is not null && IsHttp(last))
        {
            return last;
        }

        return profile.BaseUrl is { IsAbsoluteUri: true } site && IsHttp(site) ? site : null;
    }

    // Sends the page to about:blank before a blank clear: a navigation the deadline stops
    // goes on without a waiter, and its failure is read when it comes.
    private static async Task BlankAsync(IPage page, CancellationToken token)
    {
        Task<IResponse?> navigation = page.GotoAsync(
            Blank,
            new PageGotoOptions { Timeout = (float)BrowserCommand.ReopenTimeout.TotalMilliseconds });
        try
        {
            _ = await navigation.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            HandOver.Observe(navigation);
            throw;
        }
    }

    // Clears the HTTP cache of the browser, and the cache storage and the service workers
    // of the origin of the site; a blank clear sends the page to about:blank first, so the
    // page loads nothing during the clear. The session of the protocol is detached in every
    // case. The attach and the clear calls go to the page: a page whose main thread is stuck
    // holds them, so together they take no longer than the bound of a call into the page, and
    // past it the clear is the timeout of the command (TimeoutException) with nothing of the
    // session changed; calls that went out may still clear the cache of the browser. Gives the
    // start of that bound: the read of the state of the login shares it.
    private static async Task<long> ClearAsync(
        IBrowserContext context,
        IPage page,
        string origin,
        bool blank,
        Func<CancellationToken, Task>? step,
        CancellationToken token)
    {
        // The blank page comes within its own wait (the time of a reopen, and the deadline of
        // the clear); the bound of the calls to the page starts after it.
        if (blank)
        {
            await BlankAsync(page, token).ConfigureAwait(false);
        }

        long start = TimeProvider.System.GetTimestamp();
        // Either this method takes the session of the protocol, or the attach sees that
        // nobody waits any more and detaches it itself.
        HandOver handOver = new();
        Task<ICDPSession> made = AttachAsync();
        ICDPSession? cdp = null;
        try
        {
            cdp = await PageCall.BoundAsync(made, Left(start), token).ConfigureAwait(false);
            if (step is not null)
            {
                // A test holds the clear here (null in production).
                await step(token).ConfigureAwait(false);
            }

            await SendAsync(cdp, origin, start, token).ConfigureAwait(false);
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
                await DetachAsync(cdp, Left(start), token).ConfigureAwait(false);
            }
        }

        return start;

        // Attaches the session of the protocol: a session that comes after nobody waits
        // any more detaches itself.
        async Task<ICDPSession> AttachAsync()
        {
            ICDPSession attached = await context.NewCDPSessionAsync(page).ConfigureAwait(false);
            if (!handOver.Claim())
            {
                await DetachAsync(attached, _detach, CancellationToken.None).ConfigureAwait(false);
                throw new OperationCanceledException(token);
            }

            return attached;
        }
    }

    // The time left of the bound of the calls of the clear to the page since the start.
    private static TimeSpan Left(long start) => PageCall.Bound - TimeProvider.System.GetElapsedTime(start);

    // The two calls of the clear: the HTTP cache of the browser, then the cache storage and
    // the service workers of the origin of the site. Cookies and local storage stay.
    private static async Task SendAsync(ICDPSession cdp, string origin, long start, CancellationToken token)
    {
        _ = await PageCall.BoundAsync(cdp.SendAsync("Network.clearBrowserCache"), Left(start), token).ConfigureAwait(false);
        _ = await PageCall
            .BoundAsync(
                cdp.SendAsync(
                    "Storage.clearDataForOrigin",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["origin"] = origin,
                        ["storageTypes"] = "cache_storage,service_workers",
                    }),
                Left(start),
                token)
            .ConfigureAwait(false);
    }

    // Detaches the session of the protocol within the time left of the bound of the calls of
    // the clear (at least a moment); the detach goes on without a waiter past it or when the
    // token stops the wait, and its failure is read when it comes.
    private static async Task DetachAsync(ICDPSession cdp, TimeSpan bound, CancellationToken token)
    {
        try
        {
            await PageCall.BoundAsync(cdp.DetachAsync(), bound > _detach ? bound : _detach, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The detach goes on without a waiter.
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The session is gone already, or the page holds the detach: it goes on alone.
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
