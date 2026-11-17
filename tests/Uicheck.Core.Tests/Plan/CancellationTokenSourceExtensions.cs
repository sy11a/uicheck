namespace Uicheck.Core.Tests.Plan;

// A cancel on a condition, for the hooks of the scripted host.
internal static class CancellationTokenSourceExtensions
{
    internal static void CancelIf(this CancellationTokenSource source, bool condition)
    {
        if (!condition)
        {
            return;
        }

        source.Cancel();
    }
}
