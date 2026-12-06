using System.Reflection;
using Microsoft.Playwright;

namespace Uicheck.Browser.Tests;

// A locator of the check of a hooked frame (HookedFrame): its count runs the steps of the frame around it; every member
// goes to the real locator. A proxy made at run time derives from this class, so it is not sealed.
internal class HookedLocator : DispatchProxy
{
    private ILocator _inner = null!;
    private HookedFrame _frame = null!;
    private string _word = string.Empty;

    public static ILocator Wrap(ILocator inner, HookedFrame frame, string word)
    {
        ILocator proxy = Create<ILocator, HookedLocator>();
        HookedLocator hooked = (HookedLocator)(object)proxy;
        hooked._inner = inner;
        hooked._frame = frame;
        hooked._word = word;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        if (targetMethod.Name is not "CountAsync")
        {
            return HookedFrame.Forward(targetMethod, _inner, args);
        }

        return CountAsync(targetMethod, args);
    }

    // The count of the real locator, with the steps of the frame around it.
    private async Task<int> CountAsync(MethodInfo count, object?[]? args)
    {
        int counted = await _frame.CountAsync(_word, async () => await (Task<int>)HookedFrame.Forward(count, _inner, args)!);
        return counted;
    }
}
