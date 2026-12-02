using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Core.Tests.Browser;

// A message of the console: its page, its type and its text.
internal class FakeConsole : DispatchProxy
{
    private object? _page;
    private string _type = "log";
    private string _text = string.Empty;

    public static object Make(object? page, string type, string text)
    {
        IConsoleMessage proxy = Create<IConsoleMessage, FakeConsole>();
        FakeConsole message = (FakeConsole)(object)proxy;
        message._page = page;
        message._type = type;
        message._text = text;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name switch
        {
            "get_Page" => _page,
            "get_Type" => _type,
            "get_Text" => _text,
            _ => throw new NotSupportedException("the fake message has no " + targetMethod?.Name),
        };
    }
}
