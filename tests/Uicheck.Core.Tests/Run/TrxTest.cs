namespace Uicheck.Core.Tests.Run;

// One test of a test results file (TrxText): its result and its definition (empty for none). This file is compiled
// into Uicheck.Host.Tests too.
internal sealed record TrxTest(string Result, string Definition)
{
    // Tells whether the result failed.
    public bool Failed => Result.Contains("outcome=\"Failed\"", StringComparison.Ordinal);
}
