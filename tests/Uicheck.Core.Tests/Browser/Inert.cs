using System.Reflection;

namespace Uicheck.Core.Tests.Browser;

// A member nobody may call: any call but a dispose fails the test.
internal class Inert : DispatchProxy
{
    // A browser of the host nobody may use.
    internal static Uicheck.Core.Host.IHostBrowser Host() => Create<Uicheck.Core.Host.IHostBrowser, Inert>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod?.Name is "Dispose"
            ? null
            : throw new NotSupportedException("nothing may call " + targetMethod?.Name);
    }
}
