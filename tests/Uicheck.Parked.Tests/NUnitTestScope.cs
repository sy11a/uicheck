namespace Uicheck.Parked.Tests;

// The NUnit test the set-up and the tear-down see, outside NUnit's engine: an isolated execution context whose test
// is the given method of the type and whose result is fresh. A helper that fails records the failure in that result
// (Assert.Fail does so in NUnit too), so the tear-down reads it through TestContext.CurrentContext.Result as it does
// under NUnit. Made and disposed in one frame of the caller, around the set-up, the test and the tear-down.
internal sealed class NUnitTestScope : IDisposable
{
    private readonly NUnit.Framework.Internal.TestExecutionContext.IsolatedContext _isolated;

    private readonly NUnit.Framework.Internal.TestExecutionContext _context;

    public NUnitTestScope(Type type, string method)
    {
        _isolated = new NUnit.Framework.Internal.TestExecutionContext.IsolatedContext();
        _context = NUnit.Framework.Internal.TestExecutionContext.CurrentContext;
        _context.CurrentTest = new NUnit.Framework.Internal.TestMethod(new NUnit.Framework.Internal.MethodWrapper(type, method));
        _context.CurrentResult = _context.CurrentTest.MakeTestResult();
    }

    // The fail count of the result, read the way the tear-down reads it.
    public static int FailCount => NUnit.Framework.TestContext.CurrentContext.Result.FailCount;

    // What the test wrote to its output (TestContext.Out).
    public string Output => _context.CurrentResult.Output;

    // The message of the result of the test.
    public string Message => _context.CurrentResult.Message;

    public void Dispose() => _isolated.Dispose();
}
