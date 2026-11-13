namespace Uicheck.Core.Run;

/// <summary>
/// Runs the test runner once: one <c>dotnet test</c> for one category on the private copy of
/// the test project. The executable owns the process (the core never starts one); the core
/// says what to run, with which arguments and in which environment.
/// </summary>
public interface ITestRunner
{
    /// <summary>
    /// Runs the request and waits for its end. When the token fires, the runner kills the
    /// whole tree of the process at once, from the callback of the token, and answers that it
    /// killed it.
    /// </summary>
    /// <param name="request">What to run.</param>
    /// <param name="cancellationToken">The budget of the run and the stop of the user.</param>
    /// <returns>How the run ended.</returns>
    Task<TestRunOutcome> RunAsync(TestRunRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether the child a run lock names still runs: the process of its id is there and
    /// has the same start. It only looks; nothing is ever killed. A runner that starts no
    /// process sees none running.
    /// </summary>
    /// <param name="child">The child the run lock named.</param>
    /// <returns>True when that process still runs.</returns>
    bool IsRunning(TestRunChild child) => false;
}
