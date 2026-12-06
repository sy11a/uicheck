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

    // The time the sizes of the answers of one command may take, read side by side: the browser
    // tells a size once the body is in, and a body the page never reads never comes in.
    private static readonly TimeSpan _sizesWait = TimeSpan.FromSeconds(3);

    // The time the bodies of the answers of one command may take, read side by side, when a
    // path in them is asked for: a body that is still coming is read once it is in.
    private static readonly TimeSpan _bodiesWait = PageCall.Bound;

    // The number of bodies one command reads at a time: a body may hold up to 8 MB, and the
    // host and the driver keep copies of it while it is read.
    private const int BodyReads = 4;

    // The value token of a body that came in and is not JSON, cannot be read, or is over the cap.
    private const string NotJson = NetWords.NotJson;

    /// <summary>
    /// The value token of a body that was not read because it did not come in within the wait:
    /// <see cref="NetWords.Pending"/>.
    /// </summary>
    public const string PendingValue = NetWords.Pending;

    /// <summary>
    /// Tells whether this command cut a value token to its cap: <see cref="NetWords.IsCut"/>.
    /// </summary>
    /// <param name="token">The value token.</param>
    /// <returns>True when the token was cut.</returns>
    public static bool IsCut(string token) => NetWords.IsCut(token);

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

        // The tabs whose tables are read are taken once, before the wait. The rows of each table
        // and the rows it let go are read together, and the last read gives both.
        IReadOnlyList<Tab> read = Read(session.Browser, allTabs);
        (IReadOnlyList<(string? Tab, NetEntry Entry)> matches, int dropped) = allTabs && session.Browser is SessionBrowser
            ? await AcrossAsync(read, glob, session.Context.Time, cancellationToken).ConfigureAwait(false)
            : await CurrentAsync(session.Browser, read, glob, session.Context.Time, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<string> lines = await ItemsAsync([.. matches.Select(match => match.Entry)], path, cancellationToken)
            .ConfigureAwait(false);
        List<string> items = [];
        for (int index = 0; index < matches.Count; index++)
        {
            items.Add(matches[index].Tab is { } tab ? tab + " " + lines[index] : lines[index]);
        }

        // The count comes first, and the rest of the matches go to a spill when there are
        // more of them than the writer shows. A table that let older rows go says so right after
        // the count: the count is of the rows kept, and no reader takes it for the count of every
        // request.
        string noun = matches.Count is 1 ? "match" : "matches";
        if (dropped > 0)
        {
            string head = matches.Count.ToString(CultureInfo.InvariantCulture) + " " + noun + TabTables.NetDropped(dropped);
            return session.Writer.Items("net", head, items, ExitCode.Ok);
        }

        return session.Writer.List("net", noun, items, ExitCode.Ok);
    }

    // The tabs a net reads: every open tab with the option, else the current tab; none for a
    // browser without tabs. No current tab is no table: the failure is answered as a page that
    // closed.
    private static IReadOnlyList<Tab> Read(ISessionBrowser? browser, bool allTabs)
    {
        if (browser is not SessionBrowser { Tabs: { } tabs })
        {
            return [];
        }

        return allTabs ? tabs.Open : [tabs.Current ?? throw new PlaywrightException("no current tab")];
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
    private static async Task<(IReadOnlyList<(string? Tab, NetEntry Entry)> Matches, int Dropped)> CurrentAsync(
        ISessionBrowser? browser,
        IReadOnlyList<Tab> read,
        string glob,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (browser is null)
        {
            return ([], 0);
        }

        int dropped = 0;
        IReadOnlyList<NetEntry> matches = await CollectAsync(() => Table(), glob, 0, time, cancellationToken)
            .ConfigureAwait(false);
        return ([.. matches.Select(match => ((string?)null, match))], dropped);

        // The table of the tab, read again at every call with the rows it let go.
        IReadOnlyList<NetEntry> Table()
        {
            if (read.Count is 0)
            {
                return browser.Net;
            }

            (IReadOnlyList<NetEntry> entries, int lost) = read[0].Net.Read();
            dropped = lost;
            return entries;
        }
    }

    // The matches of the net tables of the open tabs, in the order of the tabs, then of each
    // table, each named by its tab. The tables are read together with one wait, and each read
    // notes the tab of every entry it gives: the last read gives the matches.
    private static async Task<(IReadOnlyList<(string? Tab, NetEntry Entry)> Matches, int Dropped)> AcrossAsync(
        IReadOnlyList<Tab> open,
        string glob,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        Dictionary<NetEntry, string> owners = [with(ReferenceEqualityComparer.Instance)];
        int dropped = 0;
        IReadOnlyList<NetEntry> matches = await CollectAsync(() => Table(), glob, 0, time, cancellationToken)
            .ConfigureAwait(false);
        return ([.. matches.Select(match => (owners.TryGetValue(match, out string? id) ? id : "t?", match))], dropped);

        // The tables of the tabs, read again at every call, each with the rows it let go.
        IReadOnlyList<NetEntry> Table()
        {
            owners.Clear();
            dropped = 0;
            List<NetEntry> entries = [];
            foreach (Tab tab in open)
            {
                (IReadOnlyList<NetEntry> rows, int lost) = tab.Net.Read();
                dropped += lost;
                foreach (NetEntry entry in rows)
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

    // The lines of the matches, in their order. The answers are read side by side under one wait
    // of the command: their sizes, and their bodies when a path is asked for. An answer whose
    // body never comes in holds its own row only: an answer that is in gives its size and its
    // value whatever its place in the table. A size that did not come in the wait is pending, and
    // so is a value whose body did not come, or was not read in the wait. A read that fails
    // in a way the browser does not explain ends the wait, and its failure reaches the failure
    // map of the command.
    private static async Task<IReadOnlyList<string>> ItemsAsync(
        IReadOnlyList<NetEntry> entries,
        string? path,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using SemaphoreSlim gate = new(BodyReads, BodyReads);
        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        HandOver.Observe(failed.Task);
        Reads reads = Start(entries, path, gate, failed, stop.Token);
        if (reads.All.Count > 0)
        {
            try
            {
                _ = await PageCall
                    .BoundAsync(Task.WhenAny(Task.WhenAll(reads.All), failed.Task), path is null ? _sizesWait : _bodiesWait, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The reads that did not end show what they lack.
            }
        }

        // A body that did not get its turn in the wait is not read any more.
        await stop.CancelAsync().ConfigureAwait(false);
        if (failed.Task.IsFaulted)
        {
            await failed.Task.ConfigureAwait(false);
        }

        List<string> lines = [];
        for (int index = 0; index < entries.Count; index++)
        {
            // A read that did not end in the wait shows what it lacks; one that ended is read
            // without a wait.
            string size = reads.Sizes[index] is { IsCompletedSuccessfully: true } sized ? await sized.ConfigureAwait(false) : "pending";
            string value = reads.Values[index] is { IsCompletedSuccessfully: true } valued ? await valued.ConfigureAwait(false) : PendingValue;
            lines.Add(Line(entries[index], path, size, value));
        }

        return lines;
    }

    // Starts the reads of the answers of the matches that have one: their sizes, and with a path
    // the rows that read their bodies through one gate of the reads of the bodies.
    private static Reads Start(
        IReadOnlyList<NetEntry> entries,
        string? path,
        SemaphoreSlim gate,
        TaskCompletionSource failed,
        CancellationToken stop)
    {
        Reads reads = new(new Task<string>?[entries.Count], new Task<string>?[entries.Count], []);

        for (int index = 0; index < entries.Count; index++)
        {
            if (entries[index] is not { Pending: false, Failed: false, Response: { } response })
            {
                continue;
            }

            if (path is null)
            {
                reads.Sizes[index] = SizeTextAsync(response);
                reads.All.Add(reads.Sizes[index]!);
                continue;
            }

            TaskCompletionSource<string> size = new(TaskCreationOptions.RunContinuationsAsynchronously);
            reads.Sizes[index] = size.Task;
            reads.Values[index] = RowAsync(new Row(response, path, size, gate, failed), stop);
            HandOver.Observe(reads.Values[index]!);
            reads.All.Add(reads.Values[index]!);
        }

        return reads;
    }

    // The size of an answer, given as soon as the browser tells it (once the body is in), then
    // the value of the path in its body, read when one of the reads of the bodies is free: a body
    // that never comes in holds no read. A failure of another kind than the browser's is the
    // failure of the command; a row the wait of the command left behind meets its gate stopped
    // or let go (a cancellation, or the gate disposed), which is no failure.
    private static async Task<string> RowAsync(Row row, CancellationToken stop)
    {
        try
        {
            _ = row.Size.TrySetResult(await SizeTextAsync(row.Response).ConfigureAwait(false));
            await row.Gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                return await BodyValueAsync(row.Response, row.Path).ConfigureAwait(false);
            }
            finally
            {
                _ = row.Gate.Release();
            }
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or ObjectDisposedException))
        {
            _ = row.Failed.TrySetException(exception);
            throw;
        }
    }

    // The reads of the answers of one command, by the place of their match: the sizes, the
    // values (with a path), and all of them to wait for.
    private sealed record Reads(Task<string>?[] Sizes, Task<string>?[] Values, List<Task> All);

    // One row of a net with a path: its answer, the path, the size it gives, the gate of the
    // reads of the bodies and the failure of the command.
    private sealed record Row(
        IResponse Response,
        string Path,
        TaskCompletionSource<string> Size,
        SemaphoreSlim Gate,
        TaskCompletionSource Failed);

    // The line of one match: the method, the path, the status and the size of the answer,
    // and the value of the path in the body when one was asked for.
    private static string Line(NetEntry entry, string? path, string size, string value)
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

        string item = string.Create(
            CultureInfo.InvariantCulture,
            $"{method} {shown} {entry.Status} {size}");
        return path is null ? item : item + " " + path + "=" + value;
    }

    /// <summary>
    /// The value token of a JSON path in the body of the answer of a request, as the
    /// answer of the command shows it: a string and an object are quoted as page content,
    /// a number, a boolean and null are shown as they are, a missing path says
    /// <c>missing</c>, and a body that is not JSON, cannot be read or holds more than 8 MB
    /// says <c>not-json</c>. A body that is not in within the bound of a call into the page (a
    /// body the page never reads never comes in) was not read: it says
    /// <see cref="NetWords.Pending"/>. The body never leaves here whole. The caller owes the probe
    /// of the login and the map of the exceptions that <see cref="BrowserCommand"/> gives the
    /// host.
    /// </summary>
    /// <param name="entry">The request and its answer.</param>
    /// <param name="path">The JSON path in the body.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The value token.</returns>
    [CLSCompliant(false)]
    public static async Task<string> ValueAsync(NetEntry entry, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(path);

        string? body = await BodyAsync(entry, cancellationToken).ConfigureAwait(false);
        return body is null ? PendingValue : Value(body, path);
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

    // The size of the body of the answer, without a bound of its own (the caller bounds the
    // wait): a size the browser does not know, or cannot tell, is pending.
    private static async Task<string> SizeTextAsync(IResponse response)
    {
        try
        {
            RequestSizesResult sizes = await response.Request.SizesAsync().ConfigureAwait(false);
            long size = sizes.ResponseBodySize;
            return size < 0 ? "pending" : size.ToString("N0", CultureInfo.InvariantCulture) + " B";
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return "pending";
        }
    }

    // The value token of the path in the body of the answer, without a bound of its own (the
    // caller bounds the wait): a body that cannot be read is not JSON, and one whose read ran
    // out of time was not read.
    private static async Task<string> BodyValueAsync(IResponse response, string path)
    {
        string body;
        try
        {
            body = await ReadAsync(response).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return PendingValue;
        }
        catch (PlaywrightException)
        {
            body = string.Empty;
        }

        return Value(body, path);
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
    // The whole read is bounded as one call into the page: the browser gives the headers, the
    // size and the body of an answer once its body is in, and a body the page never reads
    // never comes in: a body that is not in within the bound was not read, null.
    private static async Task<string?> BodyAsync(NetEntry entry, CancellationToken cancellationToken)
    {
        IResponse? response = entry.Response;
        if (response is null)
        {
            return string.Empty;
        }

        try
        {
            return await PageCall.BoundAsync(ReadAsync(response), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The body did not come in: it was not read, and its value is no value.
            return null;
        }
        catch (PlaywrightException)
        {
            // The body is not there: the answer says that it is not JSON.
            return string.Empty;
        }
    }

    // The body of an answer as BodyAsync reads it, without a bound.
    private static async Task<string> ReadAsync(IResponse response)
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
            JsonPath.Kind.Missing => NetWords.Missing,
            _ => NotJson,
        };
    }

    // The number of a body as it may reach an answer: a number may hold a million
    // digits, and it is cut as the quote cuts.
    private static string Cut(string text) =>
        text.Length <= MaxNumber ? text : text[..Math.Max(MaxNumber - 1, 0)] + NetWords.NumberCut;
}
