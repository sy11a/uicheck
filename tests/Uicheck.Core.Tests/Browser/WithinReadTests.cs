using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The wait of a read (--within): the option words, the seconds it takes, and the retry loop on a virtual clock. The word of the
// wait carries the whole milliseconds from the first send to the try that answered, cut at the millisecond.
public sealed class WithinReadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("2", 2)]
    [InlineData("1.5", 1.5)]
    [InlineData("30", 30)]
    [InlineData("0.25", 0.25)]
    public void TrySeconds_SecondsOfARead_AreTaken(string word, double seconds)
    {
        Assert.True(Within.TrySeconds(word, out double taken));
        Assert.Equal(seconds, taken);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("31")]
    [InlineData("30.001")]
    [InlineData("junk")]
    [InlineData("")]
    [InlineData(null)]
    public void TrySeconds_AnyOtherWord_IsRefused(string? word) =>
        Assert.False(Within.TrySeconds(word, out _));

    [Fact]
    public void WithoutOption_AWellFormedPair_IsTakenAwayWhereverItStands()
    {
        Assert.Equal(["a"], Within.WithoutOption(["a", "--within", "2"], out double tail));
        Assert.Equal(2, tail);
        Assert.Equal(["a"], Within.WithoutOption(["--within", "1.5", "a"], out double head));
        Assert.Equal(1.5, head);
    }

    [Fact]
    public void WithoutOption_AMalformedPair_StaysAsStrayWords()
    {
        Assert.Equal(["a", "--within", "0"], Within.WithoutOption(["a", "--within", "0"], out double zero));
        Assert.Equal(0, zero);
        Assert.Equal(["a", "--within"], Within.WithoutOption(["a", "--within"], out _));
        Assert.Equal(["a", "--within", "junk"], Within.WithoutOption(["a", "--within", "junk"], out _));
    }

    // Three misses and a hit, a tick of 250 ms between the tries: the answer waited 750 ms.
    [Fact]
    public async Task ReadAsync_AMissThatImproves_CarriesTheWaitedMillisecondsAsync()
    {
        LookupClock clock = new();
        int tries = 0;

        Answer answer = await clock.RunAsync(
            async () => await Within.ReadAsync(
                () =>
                {
                    tries++;
                    return Task.FromResult((new Answer("line", tries < 4 ? ExitCode.CheckFalse : ExitCode.Ok), tries < 4));
                },
                TimeSpan.FromSeconds(2),
                clock,
                Ct),
            Ct);

        Assert.Equal(("line waited-750", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal(4, tries);
    }

    // A read that answers at once answers as it does without the wait.
    [Fact]
    public async Task ReadAsync_AnAnswerAtOnce_CarriesNoWordAsync()
    {
        LookupClock clock = new();

        Answer answer = await clock.RunAsync(
            async () => await Within.ReadAsync(
                () => Task.FromResult((new Answer("line", ExitCode.Ok), false)), TimeSpan.FromSeconds(2), clock, Ct),
            Ct);

        Assert.Equal(("line", ExitCode.Ok), (answer.Line, answer.Code));
    }

    // The first try takes 1.9999 ms: the second answers at 251.9999 ms, and the word is cut at the millisecond (251), not
    // rounded (252).
    [Fact]
    public async Task ReadAsync_TheMillisecondsAreTruncatedNotRoundedAsync()
    {
        LookupClock clock = new();
        int tries = 0;

        Answer answer = await clock.RunAsync(
            async () => await Within.ReadAsync(
                async () =>
                {
                    tries++;
                    if (tries is 1)
                    {
                        await Task.Delay(TimeSpan.FromTicks(19_999), clock, Ct);
                    }

                    return (new Answer("line", ExitCode.CheckFalse), tries < 2);
                },
                TimeSpan.FromSeconds(2),
                clock,
                Ct),
            Ct);

        Assert.Equal("line waited-251", answer.Line);
        Assert.Equal(ExitCode.CheckFalse, answer.Code);
    }

    // A miss that never improves ends at the deadline: the last try is the one that answers, and it carries the word.
    [Fact]
    public async Task ReadAsync_AMissThatNeverImproves_EndsAtTheDeadlineWithTheWordAsync()
    {
        LookupClock clock = new();

        Answer answer = await clock.RunAsync(
            async () => await Within.ReadAsync(
                () => Task.FromResult((new Answer("miss", ExitCode.CheckFalse), true)), TimeSpan.FromSeconds(1), clock, Ct),
            Ct);

        Assert.Equal(("miss waited-1000", ExitCode.CheckFalse), (answer.Line, answer.Code));
    }
}
