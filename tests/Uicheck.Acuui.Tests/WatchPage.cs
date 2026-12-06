using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Acuui.Tests;

// A page of a browser without a browser, for a dashboard watch: whether it is closed, the handlers of its events, and the
// events a test raises as the browser would: a new document of the main frame (its navigation request, then its
// navigation), a change of its history in place (a navigation with no request), a request of the page and the close.
// For the wait for a dashboard it also answers what that wait reads: its URL (the URL of the main frame), the wait for
// the built dashboard (done at once), the fingerprint script (always the same text, so the dashboard is quiet; a test
// may act on each read), the navigation-entry script (the URL a test gives) and the title (empty). Any other member fails the test. A proxy made at run time derives from this class, so it is not sealed.
internal class WatchPage : DispatchProxy
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Delegate>> _handlers = [with(StringComparer.Ordinal)];
    private WatchBag _frame = null!;
    private string _url = "about:blank";
    private int _fingerprints;
    private int _entries;

    public IPage Page { get; private set; } = null!;

    public bool IsClosed { get; private set; }

    // The URL the navigation entry of the document names; null when the page has none.
    public string? Entry { get; set; }

    // Runs on each read of the fingerprint, with its number from 1, before the read answers.
    public Action<int>? OnFingerprint { get; set; }

    // The reads of the fingerprint and of the navigation entry so far.
    public int Fingerprints => Volatile.Read(ref _fingerprints);

    public int Entries => Volatile.Read(ref _entries);

    // A page, open unless told otherwise.
    public static WatchPage Make(bool closed = false)
    {
        IPage proxy = Create<IPage, WatchPage>();
        WatchPage page = (WatchPage)(object)proxy;
        page.Page = proxy;
        page.IsClosed = closed;
        (IFrame _, WatchBag frame) = WatchBag.Make<IFrame>();
        page._frame = frame.Set("ParentFrame", value: null).Set("Url", "about:blank");
        return page;
    }

    // The main frame asks for a document and shows it.
    public void NewDocument(string url)
    {
        (IRequest request, WatchBag bag) = WatchBag.Make<IRequest>();
        _ = bag.Set("Url", url).Set("IsNavigationRequest", value: true).Set("Frame", _frame.Self).Set("Method", "GET");
        Raise("Request", request);
        InPlace(url);
    }

    // The main frame shows another URL with no request: a change of its history within its document.
    public void InPlace(string url)
    {
        _url = url;
        _ = _frame.Set("Url", url);
        Raise("FrameNavigated", _frame.Self);
    }

    // The page asks for a URL that is no document.
    public IRequest Fetch(string url)
    {
        (IRequest request, WatchBag bag) = WatchBag.Make<IRequest>();
        _ = bag.Set("Url", url).Set("IsNavigationRequest", value: false).Set("Frame", _frame.Self).Set("Method", "POST");
        Raise("Request", request);
        return request;
    }

    // The page closes: its close event comes.
    public void Close()
    {
        IsClosed = true;
        Raise("Close", Page);
    }

    // The number of handlers of all events.
    public int AllHandlers()
    {
        lock (_gate)
        {
            return _handlers.Values.Sum(list => list.Count);
        }
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        string name = targetMethod.Name;
        if (name.StartsWith("add_", StringComparison.Ordinal) || name.StartsWith("remove_", StringComparison.Ordinal))
        {
            Subscribe(name, (Delegate)args![0]!);
            return null;
        }

        return name switch
        {
            "get_IsClosed" => IsClosed,
            "get_Url" => _url,
            "WaitForFunctionAsync" => Task.FromResult(Handle()),
            "EvaluateAsync" when args is [string script, ..] => Task.FromResult(Evaluate(script)),
            "TitleAsync" => Task.FromResult(string.Empty),
            _ => throw new NotSupportedException("the fake page has no " + name),
        };
    }

    // A handle of the wait for the built dashboard: the wait lets it go.
    private static IJSHandle Handle()
    {
        (IJSHandle handle, WatchBag bag) = WatchBag.Make<IJSHandle>();
        _ = bag.On("DisposeAsync", () => default(ValueTask));
        return handle;
    }

    // The answer of a script the wait reads, told apart by its text.
    private string? Evaluate(string script)
    {
        if (script.Contains("0x811c9dc5", StringComparison.Ordinal))
        {
            int read = Interlocked.Increment(ref _fingerprints);
            OnFingerprint?.Invoke(read);
            return "1:1:0";
        }

        if (script.Contains("getEntriesByType('navigation')", StringComparison.Ordinal))
        {
            _ = Interlocked.Increment(ref _entries);
            return Entry;
        }

        throw new NotSupportedException("the fake page runs no such script");
    }

    private void Raise(string name, object argument)
    {
        Delegate[] handlers;
        lock (_gate)
        {
            handlers = _handlers.TryGetValue(name, out List<Delegate>? list) ? [.. list] : [];
        }

        foreach (Delegate handler in handlers)
        {
            _ = handler.DynamicInvoke(Page, argument);
        }
    }

    private void Subscribe(string accessor, Delegate handler)
    {
        bool add = accessor.StartsWith("add_", StringComparison.Ordinal);
        string name = accessor[(accessor.IndexOf('_', StringComparison.Ordinal) + 1)..];
        lock (_gate)
        {
            if (!_handlers.TryGetValue(name, out List<Delegate>? list))
            {
                list = [];
                _handlers[name] = list;
            }

            if (add)
            {
                list.Add(handler);
            }
            else
            {
                _ = list.Remove(handler);
            }
        }
    }
}
