using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Browser.Tests;

// A request a test feeds to the net table of a tab: its URL, the method GET and the type fetch; any other member fails
// the test. A table takes thousands of them at once without a page asking for them. A proxy made at run time derives
// from this class, so it is not sealed.
internal class FedRequest : DispatchProxy
{
    private string _url = string.Empty;

    public static IRequest Make(string url)
    {
        IRequest proxy = Create<IRequest, FedRequest>();
        ((FedRequest)(object)proxy)._url = url;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name switch
        {
            "get_Url" => _url,
            "get_Method" => "GET",
            "get_ResourceType" => "fetch",
            _ => throw new NotSupportedException("the fed request has no " + targetMethod?.Name),
        };
    }
}
