using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The net command: it tells which requests the current tab made since the mark, and what the
/// site answered to them; with <c>--all-tabs</c>, the requests of every open tab, each named by
/// its tab. The body of an answer is read only when a
/// path in it is asked for, and it never reaches the answer itself.
/// </summary>
public sealed class NetCommand : BrowserCommand
{
    // The time a request that is on its way may take before the answer says that it is
    // pending.
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(5);

    // The time the answer waits for a request that has not started yet.
    private static readonly TimeSpan _grace = TimeSpan.FromMilliseconds(300);

    // The number of characters of a number of a body that may reach an answer.
    private const int MaxNumber = 80;

    // The number of bytes of a body that is read for a path in it.
    private const long MaxBodyBytes = 8L * 1024 * 1024;

    // The received size over which a body without a length is not read: a coarse memory guard
    // only, the exact cap is checked after the read. The received size counts chunk framing, so
    // a body under the cap is read unless its framing more than doubles it (chunks of a few
    // bytes each), which only a pathological server sends; such a body is not read. Memory
    // stays bounded at 16 MB before the exact check.
    private const long MaxReceivedBytes = 2 * MaxBodyBytes;

    /// <summary>
    /// Starts the net command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public NetCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "net";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        // The option is the first word only: a glob or a path that reads like it stays a glob or
        // a path.
        bool allTabs = args.Length > 0 && string.Equals(args[0], AllTabs, StringComparison.Ordinal);
        string[] words = allTabs ? args[1..] : args;
        if (words.Length is 0)
        {
            return new Answer(NeedsGlob, ExitCode.Usage);
        }

        string glob = words[0];
        string? path = words.Length > 1 ? words[1] : null;

        IReadOnlyList<(string? Tab, NetEntry Entry)> matches = allTabs && session.Browser is SessionBrowser { Tabs: { } tabs }
            ? await AcrossAsync(tabs, glob, session.Context.Time, cancellationToken).ConfigureAwait(false)
            : await CurrentAsync(session.Browser, glob, session.Context.Time, cancellationToken).ConfigureAwait(false);

        List<string> items = [];
        foreach ((string? tab, NetEntry match) in matches)
        {
            string item = await ItemAsync(match, path).ConfigureAwait(false);
            items.Add(tab is null ? item : tab + " " + item);
        }

        // The count comes first, and the rest of the matches go to a spill when there are
        // more of them than the writer shows.
        string noun = matches.Count is 1 ? "match" : "matches";
        return session.Writer.List("net", noun, items, ExitCode.Ok);
    }

    /// <summary>
    /// The line of a net command without a glob.
    /// </summary>
    public const string NeedsGlob = "net needs a glob";

    /// <summary>
    /// The option that reads the net tables of every open tab: each match is named by its tab. It
    /// counts only as the first word of the command.
    /// </summary>
    public const string AllTabs = "--all-tabs";

    // The matches of the net table of the current tab, untagged. The tab is taken once: every
    // read of the wait reads its table, never the table of a tab made current since (a tab that
    // went meanwhile has no result: the command answers that it closed).
    private static async Task<IReadOnlyList<(string? Tab, NetEntry Entry)>> CurrentAsync(
        ISessionBrowser? browser,
        string glob,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (browser is null)
        {
            return [];
        }

        // No current tab is no table: the failure is answered as a page that closed.
        Func<IReadOnlyList<NetEntry>> table = browser is SessionBrowser session
            ? Table(session.Tabs.Current ?? throw new PlaywrightException("no current tab"))
            : () => browser.Net;
        IReadOnlyList<NetEntry> matches = await CollectAsync(table, glob, 0, time, cancellationToken)
            .ConfigureAwait(false);
        return [.. matches.Select(match => ((string?)null, match))];
    }

    // The table of a tab, read again at every call.
    private static Func<IReadOnlyList<NetEntry>> Table(Tab tab) => () => tab.Net.Entries;

    // The matches of the net tables of the open tabs, in the order of the tabs, then of each
    // table, each named by its tab. The tables are read together with one wait, and each read
    // notes the tab of every entry it gives: the last read gives the matches.
    private static async Task<IReadOnlyList<(string? Tab, NetEntry Entry)>> AcrossAsync(
        TabList tabs,
        string glob,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Tab> open = tabs.Open;
        Dictionary<NetEntry, string> owners = [with(ReferenceEqualityComparer.Instance)];
        IReadOnlyList<NetEntry> matches = await CollectAsync(() => Table(), glob, 0, time, cancellationToken)
            .ConfigureAwait(false);
        return [.. matches.Select(match => (owners.TryGetValue(match, out string? id) ? id : "t?", match))];

        IReadOnlyList<NetEntry> Table()
        {
            owners.Clear();
            List<NetEntry> entries = [];
            foreach (Tab tab in open)
            {
                foreach (NetEntry entry in tab.Net.Entries)
                {
                    owners[entry] = tab.Id;
                    entries.Add(entry);
                }
            }

            return entries;
        }
    }

    /// <summary>
    /// The requests of the table that match the glob, in the order of the table: a request
    /// that is still on its way holds the answer until it gets its answer or fails, and
    /// the answer waits until at least <paramref name="minimum"/> matches have their
    /// answer or failed, up to the wait of the command. A match that is
    /// still on its way when the wait ends is in the list as well, and so is a match that
    /// failed.
    /// </summary>
    /// <param name="table">The table of the requests, read again after each wait.</param>
    /// <param name="glob">The glob of the path of the requests.</param>
    /// <param name="minimum">The number of the matches with an answer to wait for; the
    /// command of the host waits for none.</param>
    /// <param name="time">The clock of the wait.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The matches.</returns>
    [CLSCompliant(false)]
    public static async Task<IReadOnlyList<NetEntry>> CollectAsync(
        Func<IReadOnlyList<NetEntry>> table,
        string glob,
        int minimum,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(glob);
        ArgumentNullException.ThrowIfNull(time);

        DateTimeOffset deadline = time.GetUtcNow() + _wait;
        List<NetEntry> matches = Match(table(), glob);
        bool grace = matches.Count is 0;

        while (true)
        {
            List<Task> waiting = Waiting(matches);
            if (waiting.Count is 0)
            {
                // The caller may wait for more matches than there are: the request of a
                // click may still be to come, and the answer looks again until the wait is
                // over.
                bool more = Answered(matches) < minimum;
                if (!more && !grace)
                {
                    return matches;
                }

                // The request of a click may not have started yet: the answer waits a
                // moment for it.
                grace = grace && more;
                TimeSpan left = deadline - time.GetUtcNow();
                if (left <= TimeSpan.Zero)
                {
                    return matches;
                }

                await Task.Delay(left < _grace ? left : _grace, time, cancellationToken)
                    .ConfigureAwait(false);
                matches = Match(table(), glob);
                continue;
            }

            TimeSpan remaining = deadline - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return matches;
            }

            try
            {
                await Task.WhenAll(waiting).WaitAsync(remaining, time, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The request is still on its way: the answer says that it is pending.
                return Match(table(), glob);
            }

            matches = Match(table(), glob);
        }
    }

    // The number of the matches that have their answer or failed.
    private static int Answered(IReadOnlyList<NetEntry> matches)
    {
        int answered = 0;
        foreach (NetEntry entry in matches)
        {
            if (!entry.Pending)
            {
                answered++;
            }
        }

        return answered;
    }

    // The tasks of the requests that are still on their way.
    private static List<Task> Waiting(IReadOnlyList<NetEntry> matches)
    {
        List<Task> waiting = [];
        foreach (NetEntry entry in matches)
        {
            if (entry.Pending)
            {
                waiting.Add(entry.Done);
            }
        }

        return waiting;
    }

    // The requests of the table of the session that match the glob.
    private static List<NetEntry> Match(IReadOnlyList<NetEntry> table, string glob)
    {
        List<NetEntry> matches = [];
        foreach (NetEntry entry in table)
        {
            if (UrlGlob.IsMatch(glob, entry.Url.PathAndQuery))
            {
                matches.Add(entry);
            }
        }

        return matches;
    }

    // The line of one match: the method, the path, the status and the size of the
    // answer, and the value of the path in the body when one was asked for.
    private static async Task<string> ItemAsync(NetEntry entry, string? path)
    {
        // The path of the request holds no query and no fragment: a query may hold
        // tokens, and it never reaches the answer.
        string shown = PageText.Path(entry.Url.AbsolutePath);
        string method = Method(entry.Method);
        if (entry.Pending)
        {
            // The request is on its way: it has no answer yet.
            return method + " " + shown + " pending";
        }

        if (entry.Failed)
        {
            // The request failed: it has no status and no size, and the text of the failure
            // (it may hold the URL) never reaches the answer. It has no body, so a path in
            // its body has no token either.
            return method + " " + shown + " failed";
        }

        string size = await SizeAsync(entry).ConfigureAwait(false);
        string item = string.Create(
            CultureInfo.InvariantCulture,
            $"{method} {shown} {entry.Status} {size}");

        if (path is null)
        {
            return item;
        }

        return item + " " + path + "=" + await ValueAsync(entry, path).ConfigureAwait(false);
    }

    /// <summary>
    /// The value token of a JSON path in the body of the answer of a request, as the
    /// answer of the command shows it: a string and an object are quoted as page content,
    /// a number, a boolean and null are shown as they are, a missing path says
    /// <c>missing</c>, and a body that is not JSON, cannot be read or holds more than 8 MB
    /// says <c>not-json</c>. The body never
    /// leaves here whole. The caller owes the probe of the login and the map of the
    /// exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="entry">The request and its answer.</param>
    /// <param name="path">The JSON path in the body.</param>
    /// <returns>The value token.</returns>
    [CLSCompliant(false)]
    public static async Task<string> ValueAsync(NetEntry entry, string path)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(path);

        string body = await BodyAsync(entry).ConfigureAwait(false);
        return Value(body, path);
    }

    /// <summary>
    /// The method of a request as it may reach an answer: the methods of the standard
    /// reach the answer as they are, and any other method is text of the page and it is
    /// quoted.
    /// </summary>
    /// <param name="method">The method of the request.</param>
    /// <returns>The method token.</returns>
    public static string Method(string method)
    {
        return method switch
        {
            "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" => method,
            _ => PageText.Quote(method, 16),
        };
    }

    // The size of the body of the answer: a request that is still on its way has no size
    // yet.
    private static async Task<string> SizeAsync(NetEntry entry)
    {
        IResponse? response = entry.Response;
        if (response is null)
        {
            return "pending";
        }

        try
        {
            RequestSizesResult sizes = await response.Request.SizesAsync().ConfigureAwait(false);
            long size = sizes.ResponseBodySize;
            if (size < 0)
            {
                return "pending";
            }

            return size.ToString("N0", CultureInfo.InvariantCulture) + " B";
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return "pending";
        }
    }

    // The body of the answer: it is read only when a path in it is asked for. A body over
    // the cap is not looked into: the length the site gives is checked before the read (a
    // length of digits too long for a number counts as over the cap), the size of the body
    // after it, and the answer says that it is not JSON. A body without a length of digits,
    // compressed or chunked, is first measured by the size the browser received: over the cap,
    // it is not read. That size is the encoded one (it may hold the framing of the chunks), so
    // a compressed body under the cap encoded and over it decoded is still read whole:
    // Playwright reads no body in parts, and the decoded body already sits in the driver. The
    // check after the read stays for it.
    private static async Task<string> BodyAsync(NetEntry entry)
    {
        IResponse? response = entry.Response;
        if (response is null)
        {
            return string.Empty;
        }

        try
        {
            string? length = await response.HeaderValueAsync("content-length").ConfigureAwait(false);
            if (length is not null && IsOverCap(length))
            {
                return string.Empty;
            }

            if (!IsLength(length) && await IsReceivedOverCapAsync(response).ConfigureAwait(false))
            {
                return string.Empty;
            }

            byte[] body = await response.BodyAsync().ConfigureAwait(false);
            return body.LongLength > MaxBodyBytes ? string.Empty : Encoding.UTF8.GetString(body);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The body is not there: the answer says that it is not JSON.
            return string.Empty;
        }
    }

    // Tells whether the length the site gives is over the cap: a length of digits only that
    // does not fit a number is over it; any other text is no length.
    private static bool IsOverCap(string length)
    {
        if (!IsLength(length))
        {
            return false;
        }

        return !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out long given)
            || given > MaxBodyBytes;
    }

    // Tells whether the site gives a length: digits only, at least one.
    private static bool IsLength(string? length) =>
        length is { Length: > 0 } && length.All(character => char.IsAsciiDigit(character));

    // Tells whether the size of the body the browser received, framing included, is over the
    // memory guard; a size the browser does not know (below 0) is not. It waits for the answer
    // to finish, as the read of the body does, and a failure of it is a failure of the read:
    // the body is not there.
    private static async Task<bool> IsReceivedOverCapAsync(IResponse response)
    {
        RequestSizesResult sizes = await response.Request.SizesAsync().ConfigureAwait(false);
        return sizes.ResponseBodySize > MaxReceivedBytes;
    }

    // The value of the path in the body: a string is quoted as page content, a number, a
    // boolean and null are shown as they are, an object and an array are quoted as page
    // content, and a body that is not JSON says so.
    private static string Value(string body, string path)
    {
        JsonPath.Value value = JsonPath.Read(body, path);
        return value.Kind switch
        {
            JsonPath.Kind.Value => value.IsScalar && !value.IsString
                ? Cut(value.Text ?? string.Empty)
                : PageText.Quote(value.Text),
            JsonPath.Kind.Missing => "missing",
            _ => "not-json",
        };
    }

    // The number of a body as it may reach an answer: a number may hold a million
    // digits, and it is cut as the quote cuts.
    private static string Cut(string text) =>
        text.Length <= MaxNumber ? text : text[..Math.Max(MaxNumber - 1, 0)] + "…";
}
