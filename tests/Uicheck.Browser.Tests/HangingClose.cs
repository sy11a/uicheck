using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Playwright;

namespace Uicheck.Browser.Tests;

// A context whose close never finishes: every other member goes to the real context, and the close closes the real
// context but answers with a task that never completes. A proxy made at run time derives from this class, so it is
// not sealed.
#pragma warning disable MA0053, CA1852 // DispatchProxy derives from it at run time
internal class HangingClose : DispatchProxy
#pragma warning restore MA0053, CA1852
{
    private IBrowserContext? _real;
    private Action? _closing;

    // closing runs when the close is asked for, before the real context closes.
    public static IBrowserContext Wrap(IBrowserContext real, Action? closing = null)
    {
        IBrowserContext proxy = Create<IBrowserContext, HangingClose>();
        HangingClose made = (HangingClose)(object)proxy;
        made._real = real;
        made._closing = closing;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        if (targetMethod.Name is "CloseAsync")
        {
            _closing?.Invoke();
        }

        try
        {
            object? result = targetMethod.Invoke(_real, args);
            return targetMethod.Name is "CloseAsync" ? new TaskCompletionSource().Task : result;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }
    }
}
