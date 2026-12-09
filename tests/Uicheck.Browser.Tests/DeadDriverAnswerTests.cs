using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A driver that answers never becomes a death: a context that only takes too long is a timeout, never a refusal of the
// state of the login (the seam of CountingBrowser runs the real probe of the host and throws the timeout the host
// rethrows then), a cache clear whose fresh context times out is a timeout of the clear and leaves the old page, and
// the timeouts and the unexplained failures the driver answers, or the failures a page explains, drop nothing and ask
// the driver never: the browser stays, the next command answers normal, the marks stay. The tests of the dead driver
// and of the restarts are in DeadDriverTests.
public sealed class DeadDriverAnswerTests
{
    private const string Open = "open";

    // A context that only takes too long while the driver answers is a timeout, never a refusal of the state of the
    // login: the seam of CountingBrowser runs the real probe of the host and throws the timeout the host rethrows then.
    [Fact]
    public async Task ContextOpenTimesOut_DriverAnswers_AnswersTimeout_BrowserKept_NextOpenWorksAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("good", Open, "/")).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;
        int asked = counting.AskedContexts;
        int opened = counting.OpenedContexts;

        counting.TimeOutNextContexts(1);
        HostReply slow = await lab.AskAsync("t", Open, "/");
        int askedAfter = counting.AskedContexts;
        int openedAfter = counting.OpenedContexts;
        HostReply good = await lab.AskAsync("good", "get", "css:#desc");
        HostReply next = await lab.AskAsync("t", Open, "/");
        HostReply mark = await lab.AskAsync("t", "mark");

        Assert.Equal("timeout: open", slow.Line);
        Assert.Equal(4, slow.Code);
        Assert.Equal(asked + 1, askedAfter);
        Assert.Equal(opened, openedAfter);

        // the browser stayed: no launch, the other session untouched, the next open of t works
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
        Assert.True(counting.IsAlive);
        Assert.Equal(0, good.Code);
        Assert.DoesNotContain("restarted", good.Line, StringComparison.Ordinal);
        Assert.Equal(0, next.Code);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(opened + 1, counting.OpenedContexts);
    }

    [Fact]
    public async Task CacheClear_ItsFreshContextTimesOut_AnswersTimeoutCache_NoSecondProbe_TheOldPageStaysAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("c", Open, "/")).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;
        int opened = counting.OpenedContexts;
        int checks = counting.DriverChecks;

        counting.TimeOutNextContexts(1);
        HostReply slow = await lab.AskAsync("c", "cache", "clear");

        // the probe the host ran inside the context call (the fake runs it on the inner browser) is the only one: the
        // timeout of the clear does not reach the probe of a failure in the page
        int checksAfter = counting.DriverChecks;
        HostReply get = await lab.AskAsync("c", "get", "css:#desc");
        HostReply mark = await lab.AskAsync("c", "mark");
        int openedAfter = counting.OpenedContexts;
        HostReply clear = await lab.AskAsync("c", "cache", "clear");

        Assert.Equal("timeout: cache", slow.Line);
        Assert.Equal(4, slow.Code);
        Assert.Equal(checks, checksAfter);

        // the old page answers in its own context, the clear took no mark, and no context was made for it
        Assert.Equal(0, get.Code);
        Assert.DoesNotContain("restarted", get.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("not reopened", get.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(opened, openedAfter);
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
        Assert.True(counting.IsAlive);

        // the next clear works
        Assert.Equal("cache cleared origin=" + lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority) + " context=new", clear.Line);
    }

    [Theory]
    [InlineData("command failed: get", 3, "/__trap", "css:#plain", "get", "css:#crashed")]
    [InlineData("timeout: set", 4, "/", "css:#desc", "set", "css:#status", "x")]
    public async Task UnexplainedFailureOrTimeout_DriverAnswers_NormalAnswerAndNothingDroppedAsync(
        string expected,
        int code,
        string path,
        string probe,
        string command,
        string address,
        string? value = null)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("d", Open, path)).Code);
        Assert.Equal("mark 1", (await lab.AskAsync("d", "mark")).Line);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;
        int opened = counting.OpenedContexts;

        // the check is the real probe of the host on a live driver
        HostReply failed = await lab.AskAsync("d", value is null ? [command, address] : [command, address, value]);
        HostReply next = await lab.AskAsync("d", "get", probe);
        HostReply mark = await lab.AskAsync("d", "mark");

        Assert.Equal(expected, failed.Line);
        Assert.Equal(code, failed.Code);
        Assert.Equal(1, counting.DriverChecks);
        Assert.Equal(0, next.Code);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
        Assert.Equal("mark 2", mark.Line);
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
        Assert.Equal(opened, counting.OpenedContexts);
        Assert.True(counting.IsAlive);
    }

    [Fact]
    public async Task NormalAndExplainedAnswers_NeverCheckTheDriverAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Counting!.DriverDead(dead: true);

        HostReply[] replies =
        [
            await lab.AskAsync("n", Open, "/"),
            await lab.AskAsync("n", "get", "css:#desc"),
            await lab.AskAsync("n", "set", "css:#desc", "x"),
            await lab.AskAsync("n", "act", "css:#btn-save"),
            await lab.AskAsync("n", "mark"),
            await lab.AskAsync("n", "find", "Description"),
            await lab.AskAsync("n", "get", "css:#nope"),
            await lab.AskAsync("n", "get", "zzz-nothing-like-this"),
            await lab.AskAsync("n", "get", "ref:e99"),
            await lab.AskAsync("n", "net", "*api/save*"),
            await lab.AskAsync("n", "errors"),
            await lab.AskAsync("n", "cache"),
        ];
        // a navigation the browser refuses (nothing listens there) is an explained failure
        HostReply down = await lab.AskAsync("n", Open, "http://127.0.0.1:9/");

        Assert.Equal(0, replies[0].Code);
        Assert.Equal("not found: css:#nope", replies[6].Line);
        Assert.StartsWith("0 matches", replies[7].Line, StringComparison.Ordinal);
        Assert.Equal(2, replies[8].Code);
        Assert.All(replies, reply => Assert.DoesNotContain("browser closed", reply.Line, StringComparison.Ordinal));
        Assert.StartsWith("site unavailable: ", down.Line, StringComparison.Ordinal);
        Assert.Equal(0, lab.Counting.DriverChecks);
        Assert.Equal(0, lab.Counting.Restarts);
        Assert.True(lab.Counting.IsAlive);
    }
}
