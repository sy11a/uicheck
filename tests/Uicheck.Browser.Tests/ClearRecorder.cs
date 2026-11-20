using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Playwright;

namespace Uicheck.Browser.Tests;

// A context whose protocol sessions write down the origin of every Storage.clearDataForOrigin they send: every member
// goes to the real context, and a protocol session it makes is wrapped the same way, so the argument the clear gives the
// browser can be read. A proxy made at run time derives from this class, so it is not sealed.
internal class ClearRecorder : DispatchProxy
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

        if (targetMethod.Name is "NewCDPSessionAsync")
        {
            return WrapAsync(targetMethod, args, origins);
        }

        return Call(targetMethod, args);
    }

    // The protocol session the real context makes, wrapped the same way.
    private async Task<ICDPSession> WrapAsync(MethodInfo targetMethod, object?[]? args, ConcurrentQueue<string> origins)
    {
        ICDPSession real = await (Task<ICDPSession>)Call(targetMethod, args)!;
        ICDPSession proxy = Create<ICDPSession, ClearRecorder>();
        ((ClearRecorder)(object)proxy).Hold(real, origins);
        return proxy;
    }

    // The member of the real object, which throws what the real member throws.
    private object? Call(MethodInfo targetMethod, object?[]? args)
    {
        try
        {
            return targetMethod.Invoke(_real, args);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }
    }

    private void Hold(object real, ConcurrentQueue<string> origins)
    {
        _real = real;
        _origins = origins;
    }
}
