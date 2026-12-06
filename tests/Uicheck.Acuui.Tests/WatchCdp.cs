using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Uicheck.Acuui.Tests;

// A session of the protocol of the browser without a browser, for the read of the navigation entry of a fake page: it
// answers Page.getFrameTree with the main frame "main", Page.createIsolatedWorld with world 7, and Runtime.evaluate with
// the URL of the entry the page gives, cut to the bound the script names, as the browser would. A test may answer a read
// otherwise (Reply: an answer the read does not take, a time-out, an exception of the script, any JSON, no answer). It counts the detaches and
// keeps the calls it got. Any other member fails the test. A proxy made at run time derives from this class, so it is
// not sealed.
internal partial class WatchCdp : DispatchProxy
{
    // The id of the world the fake makes for a read, and of the main frame.
    public const int World = 7;
    public const string MainFrame = "main";

    private readonly Lock _gate = new();
    private readonly List<(string Method, Dictionary<string, object>? Args)> _calls = [];
    private WatchPage _page = null!;
    private int _detaches;

    // How a read of the entry answers.
    internal enum Kind
    {
        // The browser answers the JSON given.
        Json,

        // The bound cut the read.
        TimedOut,

        // The read never answers.
        Hung,
    }

    // The session, as its interface sees it.
    public ICDPSession Session { get; private set; } = null!;

    public int Detaches => Volatile.Read(ref _detaches);

    // The calls of the protocol the session got, in order.
    public IReadOnlyList<(string Method, Dictionary<string, object>? Args)> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    // A session for the page.
    public static WatchCdp Make(WatchPage page)
    {
        ICDPSession proxy = Create<ICDPSession, WatchCdp>();
        WatchCdp cdp = (WatchCdp)(object)proxy;
        cdp.Session = proxy;
        cdp._page = page;
        return cdp;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        if (targetMethod.Name is "DetachAsync")
        {
            _ = Interlocked.Increment(ref _detaches);
            return Task.CompletedTask;
        }

        if (targetMethod.Name is "SendAsync" && args is [string method, var given])
        {
            Dictionary<string, object>? parameters = given as Dictionary<string, object>;
            lock (_gate)
            {
                _calls.Add((method, parameters));
            }

            return SendAsync(method, parameters);
        }

        throw new NotSupportedException("the fake session has no " + targetMethod.Name);
    }

    [GeneratedRegex(@"\.slice\(0, (?<max>\d+)\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Bound { get; }

    private static JsonElement? Json(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    // The answer of one call of the protocol.
    private async Task<JsonElement?> SendAsync(string method, Dictionary<string, object>? args)
    {
        await Task.Yield();
        if (method is "Page.getFrameTree")
        {
            return Json("{\"frameTree\":{\"frame\":{\"id\":\"" + MainFrame + "\"}}}");
        }

        if (method is "Page.createIsolatedWorld")
        {
            return Json("{\"executionContextId\":" + World.ToString(CultureInfo.InvariantCulture) + "}");
        }

        if (method is not "Runtime.evaluate")
        {
            throw new NotSupportedException("the fake session answers no " + method);
        }

        int read = _page.EntryRead();
        Reply reply = _page.OnEntry?.Invoke(read) ?? Reply.Value(Cut(_page.Entry, args));
        if (reply.How is Kind.TimedOut)
        {
            throw new TimeoutException("the read ran out of time");
        }

        if (reply.How is Kind.Hung)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, new ManualTime(), _page.Stop);
            return null;
        }

        return Json(reply.Text);
    }

    // The entry cut to the bound the script names, as the script in the browser cuts it.
    private static string? Cut(string? entry, Dictionary<string, object>? args)
    {
        string expression = args is not null && args.TryGetValue("expression", out object? text) ? text as string ?? string.Empty : string.Empty;
        Match bound = Bound.Match(expression);
        if (entry is null || !bound.Success)
        {
            return entry;
        }

        int max = int.Parse(bound.Groups["max"].Value, CultureInfo.InvariantCulture);
        return entry.Length > max ? entry[..max] : entry;
    }

    // The answer of a read of the entry.
    internal sealed record Reply(Kind How, string Text)
    {
        // A read the browser answered with no result: the read does not take it.
        public static Reply Failed { get; } = new(Kind.Json, "{}");

        public static Reply TimedOut { get; } = new(Kind.TimedOut, string.Empty);

        public static Reply Hung { get; } = new(Kind.Hung, string.Empty);

        // A read whose script threw.
        public static Reply Thrown { get; } =
            new(Kind.Json, "{\"result\":{\"type\":\"object\",\"subtype\":\"error\"},\"exceptionDetails\":{\"text\":\"Uncaught\"}}");

        // A read whose entry is the URL given; null for a document with no entry.
        public static Reply Value(string? url)
        {
            return new(
                Kind.Json,
                url is null
                    ? "{\"result\":{\"type\":\"object\",\"subtype\":\"null\",\"value\":null}}"
                    : "{\"result\":{\"type\":\"string\",\"value\":" + JsonSerializer.Serialize(url) + "}}");
        }

        // A read the browser answered with the JSON given.
        public static Reply Raw(string json) => new(Kind.Json, json);
    }
}
