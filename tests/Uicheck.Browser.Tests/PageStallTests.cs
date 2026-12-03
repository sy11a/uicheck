using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A page whose main thread is stuck for longer than the bound of a call into the page (the calls lab of the fixture:
// #stall keeps it busy for 14 s). A command that reads the page answers its timeout, exit 4, once the bound of 10 s is
// over: never a miss, and never only once the page answers again. The host then answers the next command, of the same
// session once the page is free, of another session at once. Each test has a lab of its own: a page left stuck holds
// only the host of its test. A page that gets stuck while a command waits for its element (#appear adds the element and
// stops answering in the same task) is the timeout of the command as well, or the element once the page answered:
// never not found.
public sealed class PageStallTests
{
    // The longest one of these tests may take: a command that waits for the stuck page without a bound fails the test
    // instead of holding the run.
    private const int Limit = 75_000;

    private const string Who = "p\"calls\"";

    // The session on the calls page, whose main thread is now stuck for the stall of the lab (from 300 ms after the
    // click on).
    private static async Task StallAsync(LabHost lab, string session, CancellationToken cancellationToken)
    {
        Assert.Equal(0, (await lab.AskAsync(session, "open", FixtureServer.CallsPath)).Code);
        Assert.Equal(("clicked css:#stall", 0), Reply(await lab.AskAsync(session, "act", "css:#stall")));
        await Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System, cancellationToken);
    }

    // get on the stuck page answers its timeout within the bound, before the page answers again. Another session of the
    // host answers right after it, while the page is still stuck; the same get answers the value once the page is free.
    [Fact(Timeout = Limit)]
    public async Task Get_OnAPageStuckPastTheBound_IsATimeoutCode4_ThenTheHostAnswersAgainAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("other", "open", FixtureServer.CallsPath)).Code);
        await StallAsync(lab, "stuck", TestContext.Current.CancellationToken);

        long began = TimeProvider.System.GetTimestamp();
        HostReply stuck = await lab.AskAsync("stuck", "get", "css:#who");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply other = await lab.AskAsync("other", "get", "css:#who");
        HostReply free = await lab.AskAsync("stuck", "get", "css:#who");

        Assert.Equal(("timeout: get", 4), Reply(stuck));
        Assert.True(took < FixtureServer.CallsStall, "the get answered after " + took.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        Assert.Equal((Who, 0), Reply(other));
        Assert.Equal((Who, 0), Reply(free));
    }

    // A step of a plan that wants its element absent (exit 1) on the stuck page does not pass: the page did not say
    // the element is not there, the step ends as the timeout of its get.
    [Fact(Timeout = Limit)]
    public async Task Plan_ANegativeStepOnAPageStuckPastTheBound_DoesNotPassAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await StallAsync(lab, "plan", ct);

        PlanRunResult result = await LabPlan.RunAsync(
            lab,
            "plan",
            "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#nothere\",\"expect\":{\"exit\":1}}",
            ct);

        StepRecord record = Assert.Single(result.Records);
        Assert.Equal(("error", "timeout: get"), (PlanRunner.Status(record.Status), record.Answer));
    }

    // cache clear on the stuck page answers its timeout: the state of the login of the old context is not read, so no
    // new context opens, and the session goes on with its old context, logged in.
    [Fact(Timeout = Limit)]
    public async Task CacheClear_OnAPageStuckPastTheBound_IsATimeoutCode4_AndTheSessionKeepsItsContextAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await StallAsync(lab, "clear", TestContext.Current.CancellationToken);
        int contexts = lab.Counting!.OpenedContexts;

        long began = TimeProvider.System.GetTimestamp();
        HostReply clear = await lab.AskAsync("clear", "cache", "clear");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply free = await lab.AskAsync("clear", "get", "css:#who");
        HostReply home = await lab.AskAsync("clear", "open", "/__login/home");
        HostReply signedIn = await lab.AskAsync("clear", "get", "css:#signed-in");

        Assert.Equal(("timeout: cache", 4), Reply(clear));
        Assert.True(took < FixtureServer.CallsStall, "the clear answered after " + took.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        Assert.Equal((Who, 0), Reply(free));
        Assert.Equal(0, home.Code);
        Assert.Equal(0, signedIn.Code);
        Assert.DoesNotContain("login expired", signedIn.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", signedIn.Line, StringComparison.Ordinal);
        Assert.Equal(contexts, lab.Counting.OpenedContexts);
    }

    // cache on the stuck page answers its timeout: the page did not tell its build, so there is no verdict to give, not
    // even an unknown one. Once the page is free it answers again.
    [Fact(Timeout = Limit)]
    public async Task Cache_OnAPageStuckPastTheBound_IsATimeoutCode4Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await StallAsync(lab, "cache", TestContext.Current.CancellationToken);

        long began = TimeProvider.System.GetTimestamp();
        HostReply cache = await lab.AskAsync("cache", "cache");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply free = await lab.AskAsync("cache", "get", "css:#who");
        HostReply after = await lab.AskAsync("cache", "cache");

        Assert.Equal(("timeout: cache", 4), Reply(cache));
        Assert.True(took < FixtureServer.CallsStall, "the cache answered after " + took.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        Assert.Equal((Who, 0), Reply(free));
        Assert.Equal(0, after.Code);
    }

    // The element comes while get waits for it, in the task that then keeps the page busy past the wait of the element
    // and the count after it: the page never said the element is not there, so get answers its timeout (or the value,
    // had the page answered), never not found.
    [Fact(Timeout = Limit)]
    public async Task Get_AnElementThatComesAsThePageGetsStuck_IsATimeoutOrItsValue_NeverNotFoundAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("appear", "open", FixtureServer.CallsPath)).Code);
        Assert.Equal(("clicked css:#appear", 0), Reply(await lab.AskAsync("appear", "act", "css:#appear")));

        HostReply get = await lab
            .AskAsync("appear", "get", "css:#late-el")
            .WaitAsync(TimeSpan.FromSeconds(40), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.DoesNotContain("not found", get.Line, StringComparison.Ordinal);
        Assert.True(Reply(get) is ("timeout: get", 4) or ("p\"late\"", 0), get.Line);
    }

    // A step of a plan that wants that element absent (exit 1) does not pass: the click and the get are steps of one
    // plan, so the get waits for the element as the page gets stuck.
    [Fact(Timeout = Limit)]
    public async Task Plan_ANegativeStepOnAnElementThatComesAsThePageGetsStuck_DoesNotPassAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("appear-plan", "open", FixtureServer.CallsPath)).Code);

        PlanRunResult result = await LabPlan.RunAsync(
            lab,
            "appear-plan",
            "{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"css:#appear\"}," +
            "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"css:#late-el\",\"expect\":{\"exit\":1}}",
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Records.Count);
        Assert.Equal("pass", PlanRunner.Status(result.Records[0].Status));
        StepRecord get = result.Records[1];
        Assert.NotEqual("pass", PlanRunner.Status(get.Status), StringComparer.Ordinal);
        Assert.True(
            (PlanRunner.Status(get.Status), get.Answer) is ("error", "timeout: get") or ("fail", "p\"late\""),
            PlanRunner.Status(get.Status) + ": " + get.Answer);
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);
}
