using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Core.Tests.Browser;

// A page of a browser without a browser: the members the tabs read (its URL, whether it is closed, its close, the
// wait for its document and, once a test gives them, its opener and its frames) and its events, which a test raises. Its close raises its Close event, as the browser does.
// A test may give more members, or answer one of these otherwise (On). Any other member fails the test. A proxy made at run time derives from this class, so it is not sealed.
internal class FakePage : DispatchProxy
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Delegate>> _handlers = [with(StringComparer.Ordinal)];
    private readonly List<Action> _onClose = [];

    // The members a test gave (On): they answer before the page's own.
    private readonly Dictionary<string, Func<object?>> _given = [with(StringComparer.Ordinal)];
    private int _closes;

    // The answer of OpenerAsync once a test gave one (Opener, OpenerUntold); until then the page has no such member.
    private object? _opener;

    // The URL of the main frame.
    public string Url { get; set; } = "about:blank";

    public bool IsClosed { get; private set; }

    // The calls of CloseAsync.
    public int Closes => Volatile.Read(ref _closes);

    // The wait for the document of the page: done at once unless a test says otherwise.
    public Func<Task> Load { get; set; } = () => Task.CompletedTask;

    public IPage Page { get; private set; } = null!;

    // The frames of the page, as the frame command reads them; until a test gives them the page has no such member.
    public IReadOnlyList<IFrame>? Frames { get; set; }

    // The main frame of the page: it knows its page, unless the page is made early (Early), until the context reports it
    // (FakeContext.Report).
    public FakeBag Frame { get; private set; } = null!;

    public static FakePage Make(string url = "about:blank")
    {
        IPage proxy = Create<IPage, FakePage>();
        FakePage page = (FakePage)(object)proxy;
        page.Page = proxy;
        page.Frame = FakeNet.Frame(proxy);
        page.Url = url;
        return page;
    }

    // A page the site opened whose first document is on its way: its main frame has no page until the context reports
    // the page.
    public static FakePage Early(string url)
    {
        FakePage page = Make(url);
        _ = page.Frame.Set("Page", value: null);
        return page;
    }

    // The page closes, as a close of the site or of the browser leaves it: its Close event comes.
    public void Close()
    {
        lock (_gate)
        {
            if (IsClosed)
            {
                return;
            }

            IsClosed = true;
        }

        Raise("Close", Page);
        Action[] closed;
        lock (_gate)
        {
            closed = [.. _onClose];
        }

        foreach (Action action in closed)
        {
            action();
        }
    }

    // Runs the action once the page closes, after its Close event.
    public void OnClose(Action action)
    {
        lock (_gate)
        {
            _onClose.Add(action);
        }
    }

    // The page tells its opener at once: the page given, or none (null), as the browser tells a page whose opener closed
    // or a page the core made.
    public void Opener(FakePage? opener) => _opener = FakeMaking.Done(opener);

    // The page is asked for its opener and never answers.
    public void OpenerUntold() => _opener = new FakeMaking().Task;

    // The page crashed: its Crash event comes; it is not closed by itself.
    public void Crash() => Raise("Crash", Page);

    // Sets a method, every overload of its name, to what a function gives on each call (it may throw); the arguments
    // are not read. It answers before the page's own member of the name (a close that never ends, for one).
    public FakePage On(string method, Func<object?> answer)
    {
        lock (_gate)
        {
            _given[method] = answer;
        }

        return this;
    }

    // The number of handlers of an event.
    public int Handlers(string name)
    {
        lock (_gate)
        {
            return _handlers.TryGetValue(name, out List<Delegate>? list) ? list.Count : 0;
        }
    }

    // Raises an event with its argument, the page being the sender.
    public void Raise(string name, object argument)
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

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        string name = targetMethod.Name;
        Func<object?>? given;
        lock (_gate)
        {
            given = _given.GetValueOrDefault(name);
        }

        if (given is not null)
        {
            return given();
        }

        if (name.StartsWith("add_", StringComparison.Ordinal) || name.StartsWith("remove_", StringComparison.Ordinal))
        {
            Subscribe(name, (Delegate)args![0]!);
            return null;
        }

        if (name is "CloseAsync")
        {
            _ = Interlocked.Increment(ref _closes);
            Close();
            return Task.CompletedTask;
        }

        return name switch
        {
            "get_Url" => Url,
            "get_IsClosed" => IsClosed,
            "get_MainFrame" => Frame.Self,
            "WaitForLoadStateAsync" => Load(),
            "OpenerAsync" when _opener is not null => _opener,
            "get_Frames" when Frames is not null => Frames,
            _ => throw new NotSupportedException("the fake page has no " + name),
        };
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
