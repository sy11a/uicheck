using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The virtual clock of the frame lookup tests: timers fire in the order of their due times, whatever the order they were
// set in, a wait on a call bounded on the clock ends at the earlier of the two, and a work that goes on off a step of
// the run and uses the clock there fails the run instead of letting a timer fire early.
public sealed class LookupClockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Three waits set in another order than their due times end in the order of their due times, each at its time.
    [Fact]
    public async Task Run_TimersFireInTheOrderOfTheirDueTimesAsync()
    {
        LookupClock clock = new();
        List<(string Name, TimeSpan At)> ended = [];

        async Task WaitAsync(string name, int milliseconds)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), clock, Ct);
            ended.Add((name, clock.Now));
        }

        _ = await clock.RunAsync(
            async () =>
            {
                await Task.WhenAll(WaitAsync("late", 900), WaitAsync("early", 100), WaitAsync("middle", 400));
                return 0;
            },
            Ct);

        Assert.Equal(
            [("early", TimeSpan.FromMilliseconds(100)), ("middle", TimeSpan.FromMilliseconds(400)), ("late", TimeSpan.FromMilliseconds(900))],
            ended);
        Assert.Equal(TimeSpan.FromMilliseconds(900), clock.Ended);
    }

    // A call bounded on the clock: one that ends before its bound gives its answer at its time; one that does not ends
    // with a timeout at the bound, and the call left behind never moves the end of the run.
    [Theory]
    [InlineData(300, 1000, "answered", 300)]
    [InlineData(5000, 1000, "timeout", 1000)]
    public async Task Run_ABoundedCall_EndsAtTheEarlierOfTheCallAndItsBoundAsync(int call, int bound, string expected, int at)
    {
        LookupClock clock = new();

        string outcome = await clock.RunAsync(
            async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(call), clock, Ct).WaitAsync(TimeSpan.FromMilliseconds(bound), clock, Ct);
                    return "answered";
                }
                catch (TimeoutException)
                {
                    return "timeout";
                }
            },
            Ct);

        Assert.Equal(expected, outcome);
        Assert.Equal(TimeSpan.FromMilliseconds(at), clock.Ended);
    }

    // A work that goes on on another thread of the pool and sets a timer there fails the run: the clock says so, and
    // fires nothing in its place.
    [Fact]
    public async Task Run_AWorkThatUsesTheClockOffAStep_FailsTheRunAsync()
    {
        LookupClock clock = new();

        InvalidOperationException failed = await Assert.ThrowsAsync<InvalidOperationException>(async () => await clock.RunAsync(
            async () =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), clock, Ct);
                await Task.Run(async () => await Task.Delay(TimeSpan.FromMilliseconds(100), clock, Ct), Ct);
                return 0;
            },
            Ct));

        Assert.Contains("outside a step", failed.Message, StringComparison.Ordinal);
    }
}
