using Xunit;

namespace Uicheck.Core.Tests.Browser;

// A wait of a test for the code under test to reach a state (a wait on the clock of the test, a count): the code runs on
// other threads meanwhile, and the test fails when the state is not reached within the limit.
internal static class Reached
{
    // The time a test waits for the state.
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(30);

    // Waits until the state is reached; fails the test when it is not reached in time.
    public static void Until(Func<bool> reached, string what) =>
        Assert.True(SpinWait.SpinUntil(reached, _limit), "not reached in time: " + what);
}
