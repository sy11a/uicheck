using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Core.Tests.Browser;

// A context of a browser without a browser: its page, console and web error events, which a test raises when the site
// opens a page or a page logs an error, and the page it makes when the core asks for one, as the test gives it.
internal class FakeContext : DispatchProxy
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Delegate>> _handlers = [with(StringComparer.Ordinal)];

    public IBrowserContext Context { get; private set; } = null!;

    // The making of the page the context makes when the core asks for one (NewPageAsync); null: the context makes none.
    public FakeMaking? NewPage { get; set; }

    // The pages the context makes when the core asks for one (NewPageAsync), one per call (a probe makes its own, next
    // to the page of the session); null: NewPage, the one making, answers.
    public Func<FakePage>? NewPages { get; set; }

    public static FakeContext Make()
    {
        IBrowserContext proxy = Create<IBrowserContext, FakeContext>();
        FakeContext context = (FakeContext)(object)proxy;
        context.Context = proxy;
        return context;
    }

    // The site opened a page: the context reports it.
    public FakePage Open(string url)
    {
        FakePage page = FakePage.Make(url);
        Report(page);
        return page;
    }

    // The context reports a page.
    public void Report(FakePage page)
    {
        _ = page.Frame.Set("Page", page.Page);
        Raise("Page", page.Page);
    }

    // A request starts, as the context reports it.
    public void Request(object request) => Raise("Request", request);

    // A response comes, as the context reports it.
    public void Response(object response) => Raise("Response", response);

    // A request failed, as the context reports it.
    public void Failed(object request) => Raise("RequestFailed", request);

    // A message of the console of a page (null: of no page), as the context reports it.
    public void Console(FakePage? page, string type, string text) => Raise("Console", FakeConsole.Make(page?.Page, type, text));

    // An error of a page (null: of no page), as the context reports it.
    public void Error(FakePage? page, string text) => Raise("WebError", FakeWebError.Make(page?.Page, text));

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        string name = targetMethod.Name;
        if (name is "NewPageAsync" && NewPages is { } pages)
        {
            return FakeMaking.Done(pages());
        }

        if (name is "NewPageAsync" && NewPage is { } making)
        {
            return making.Ask();
        }

        if (name is "CloseAsync")
        {
            return Task.CompletedTask;
        }

        // The context of a browser a test does not name: no browser (the clear of the cache takes it for chromium), and a
        // session of the protocol that takes every call and detaches.
        if (name is "get_Browser")
        {
            return null;
        }

        if (name is "StorageStateAsync")
        {
            return Task.FromResult("{}");
        }

        if (name is "NewCDPSessionAsync")
        {
            (ICDPSession cdp, FakeBag bag) = FakeBag.Make<ICDPSession>();
            _ = bag.On("SendAsync", () => Task.FromResult<System.Text.Json.JsonElement?>(null))
                .On("DetachAsync", () => Task.CompletedTask);
            return Task.FromResult(cdp);
        }

        if (!name.StartsWith("add_", StringComparison.Ordinal))
        {
            throw new NotSupportedException("the fake context has no " + name);
        }

        lock (_gate)
        {
            string key = name[4..];
            if (!_handlers.TryGetValue(key, out List<Delegate>? list))
            {
                list = [];
                _handlers[key] = list;
            }

            list.Add((Delegate)args![0]!);
        }

        return null;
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
            _ = handler.DynamicInvoke(Context, argument);
        }
    }
}
