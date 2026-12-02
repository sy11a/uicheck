using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Core.Tests.Browser;

// An error of a page as the context reports it: its page and its text.
internal class FakeWebError : DispatchProxy
{
    private object? _page;
    private string _error = string.Empty;

    public static object Make(object? page, string error)
    {
        IWebError proxy = Create<IWebError, FakeWebError>();
        FakeWebError made = (FakeWebError)(object)proxy;
        made._page = page;
        made._error = error;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name switch
        {
            "get_Page" => _page,
            "get_Error" => _error,
            _ => throw new NotSupportedException("the fake web error has no " + targetMethod?.Name),
        };
    }
}
