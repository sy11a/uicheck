using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Playwright;

namespace Uicheck.Browser.Tests;

// A context whose protocol sessions write down the origin of every Storage.clearDataForOrigin they send: every member
// goes to the real context, and a protocol session it makes is wrapped the same way, so the argument the clear gives the
// browser can be read. A proxy made at run time derives from this class, so it is not sealed.
#pragma warning disable MA0053, CA1852 // DispatchProxy derives from it at run time
internal class ClearRecorder : DispatchProxy
#pragma warning restore MA0053, CA1852
{
    private const string ClearForOrigin = "Storage.clearDataForOrigin";

    private object? _real;
    private ConcurrentQueue<string>? _origins;

    public static IBrowserContext Wrap(IBrowserContext real, ConcurrentQueue<string> origins)
    {
        IBrowserContext proxy = Create<IBrowserContext, ClearRecorder>();
        ((ClearRecorder)(object)proxy).Hold(real, origins);
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        ConcurrentQueue<string> origins = _origins ?? throw new InvalidOperationException("the proxy holds nothing");
        if (targetMethod.Name is "SendAsync"
            && args is [string method, Dictionary<string, object> parameters, ..]
            && string.Equals(method, ClearForOrigin, StringComparison.Ordinal)
            && parameters.TryGetValue("origin", out object? origin))
        {
            origins.Enqueue(origin as string ?? "(not a string)");
        }

        try
        {
            object? result = targetMethod.Invoke(_real, args);
#pragma warning disable CA2000 // the task goes to the caller of the proxy, as the task of the real context would
            return targetMethod.Name is "NewCDPSessionAsync" && result is Task<ICDPSession> made
                ? WrapAsync(made, origins)
                : result;
#pragma warning restore CA2000
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }
    }

    private static async Task<ICDPSession> WrapAsync(Task<ICDPSession> made, ConcurrentQueue<string> origins)
    {
#pragma warning disable VSTHRD003 // the task of the real context, which the caller of the proxy would await itself
        ICDPSession real = await made;
#pragma warning restore VSTHRD003
        ICDPSession proxy = Create<ICDPSession, ClearRecorder>();
        ((ClearRecorder)(object)proxy).Hold(real, origins);
        return proxy;
    }

    private void Hold(object real, ConcurrentQueue<string> origins)
    {
        _real = real;
        _origins = origins;
    }
}
