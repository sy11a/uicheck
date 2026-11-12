using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The net command: it tells which requests the page made since the mark, and what the
/// site answered to them (decision 0002 B7). The body of an answer is read only when a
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
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length is 0)
        {
            return new Answer("net needs a glob", ExitCode.Usage);
        }

        string glob = args[0];
        string? path = args.Length > 1 ? args[1] : null;

        List<NetEntry> matches = await CollectAsync(session, glob, cancellationToken)
            .ConfigureAwait(false);

        List<string> items = [];
        foreach (NetEntry match in matches)
        {
            items.Add(await ItemAsync(match, path).ConfigureAwait(false));
        }

        // The count comes first, and the rest of the matches go to a spill when there are
        // more of them than the writer shows (decision 0002 B2).
        string noun = matches.Count is 1 ? "match" : "matches";
        return session.Writer.List("net", noun, items, ExitCode.Ok);
    }

    // The requests that match the glob: a request that is still on its way holds the
    // answer until it gets its answer or fails (decision 0002 B7).
    private static async Task<List<NetEntry>> CollectAsync(
        HostSession session,
        string glob,
        CancellationToken cancellationToken)
    {
        ISessionBrowser? browser = session.Browser;
        if (browser is null)
        {
            return [];
        }

        TimeProvider time = session.Context.Time;
        DateTimeOffset deadline = time.GetUtcNow() + _wait;
        List<NetEntry> matches = Match(browser.Net, glob);
        bool grace = matches.Count is 0;

        while (true)
        {
            List<Task> waiting = Waiting(matches);
            if (waiting.Count is 0)
            {
                if (!grace)
                {
                    return matches;
                }

                // The request of a click may not have started yet: the answer waits a
                // moment for it.
                grace = false;
                TimeSpan left = deadline - time.GetUtcNow();
                if (left <= TimeSpan.Zero)
                {
                    return matches;
                }

                await Task.Delay(left < _grace ? left : _grace, time, cancellationToken)
                    .ConfigureAwait(false);
                matches = Match(browser.Net, glob);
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
                return Match(browser.Net, glob);
            }

            matches = Match(browser.Net, glob);
        }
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

        string size = await SizeAsync(entry).ConfigureAwait(false);
        string item = string.Create(
            CultureInfo.InvariantCulture,
            $"{method} {shown} {entry.Status} {size}");

        if (path is null)
        {
            return item;
        }

        string body = await BodyAsync(entry).ConfigureAwait(false);
        return item + " " + path + "=" + Value(body, path);
    }

    // The method of a request as it may reach an answer: the methods of the standard
    // reach the answer as they are, and any other method is text of the page and it is
    // quoted.
    private static string Method(string method)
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

    // The body of the answer: it is read only when a path in it is asked for.
    private static async Task<string> BodyAsync(NetEntry entry)
    {
        IResponse? response = entry.Response;
        if (response is null)
        {
            return string.Empty;
        }

        try
        {
            return await response.TextAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The body is not there: the answer says that it is not JSON.
            return string.Empty;
        }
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
