using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A browser that says it is connected but makes no context: the state of the login was refused (a plain context
// works, the browser stays), or the driver of Playwright died (the browser goes with it). A failure in the page that
// tells no reason asks the driver once. A real death of the driver cannot be provoked from this tier (the driver is a
// process of Playwright that the members banned here would reach): the dead driver is the seam of CountingBrowser,
// which answers the check false and leaves the browser gone, as the host does when its probe fails.
public sealed class DeadDriverTests
{
    private const string Open = "open";
    private const string Refused = "login state refused: run uicheck login lab";
    private const string Closed = "browser closed: run the command again";

    private static string Restarted(LabHost lab, string what, string path) =>
        what + " restarted: reopened " + lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority) + path + ", marks lost; ";

    // A state file that the reader of uicheck takes (valid JSON, owner-only) and the browser refuses. The cookie of
    // the login is on 127.0.0.1, as the fixture sets it.
    private static string BadState(string damage)
    {
        string cookie = damage switch
        {
            "no-name" => """{"value":"v","domain":"127.0.0.1","path":"/","expires":-1,"httpOnly":true,"secure":false,"sameSite":"Lax"}""",
            "bad-same-site" => """{"name":"n","value":"v","domain":"127.0.0.1","path":"/","expires":-1,"httpOnly":true,"secure":false,"sameSite":"Sometimes"}""",
            "expires-text" => """{"name":"n","value":"v","domain":"127.0.0.1","path":"/","expires":"tomorrow","httpOnly":true,"secure":false,"sameSite":"Lax"}""",
            "no-domain" => """{"name":"n","value":"v","expires":-1,"httpOnly":true,"secure":false,"sameSite":"Lax"}""",
            _ => throw new ArgumentOutOfRangeException(nameof(damage), damage, "unknown damage"),
        };
        return """{"cookies":[""" + cookie + """],"origins":[]}""";
    }

    [Theory]
    [InlineData("no-name")]
    [InlineData("bad-same-site")]
    [InlineData("expires-text")]
    [InlineData("no-domain")]
    public async Task LoginStateTheBrowserRefuses_AnswersRefusedEveryTime_NoRestart_OtherSessionAnswers_FixedFileWorksAsync(string damage)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("good", Open, "/")).Code);
        string path = lab.Paths.StorageStatePath;
        byte[] original = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;
        int asked = counting.AskedContexts;
        int opened = counting.OpenedContexts;

        // The file keeps its owner-only mode: only its text changes.
        await File.WriteAllTextAsync(path, BadState(damage), TestContext.Current.CancellationToken);
        HostReply bad = await lab.AskAsync("bad", Open, "/");
        HostReply good = await lab.AskAsync("good", "get", "css:#desc");
        HostReply badAgain = await lab.AskAsync("bad", Open, "/");
        int askedWhileBad = counting.AskedContexts;
        int openedWhileBad = counting.OpenedContexts;

        await File.WriteAllBytesAsync(path, original, TestContext.Current.CancellationToken);
        HostReply fixedReply = await lab.AskAsync("bad", Open, "/");
        HostReply mark = await lab.AskAsync("bad", "mark");

        Assert.Equal(Refused, bad.Line);
        Assert.Equal(3, bad.Code);
        Assert.Equal(0, good.Code);
        Assert.DoesNotContain("restarted", good.Line, StringComparison.Ordinal);
        Assert.Equal(Refused, badAgain.Line);
        Assert.Equal(3, badAgain.Code);

        // one context asked per refused command, none retried, none made; the browser stayed
        Assert.Equal(asked + 2, askedWhileBad);
        Assert.Equal(opened, openedWhileBad);
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
        Assert.True(counting.IsAlive);

        // the fixed file: the session opens, with no restart line (it never had a page)
        Assert.Equal(0, fixedReply.Code);
        Assert.DoesNotContain("restarted", fixedReply.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(generation, counting.Generation);
        Assert.Equal(0, counting.DriverChecks);
    }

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
    public async Task DeadPage_ItsNewContextTimesOut_AnswersTimeout_NoLaunch_NextCommandRestartsThePageAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("a", Open, "/__login/home")).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;

        Assert.Equal("page gone", (await lab.AskAsync("a", "__page-gone")).Line);
        counting.TimeOutNextContexts(1);
        HostReply slow = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply next = await lab.AskAsync("a", "get", "css:#signed-in");

        Assert.Equal("timeout: get", slow.Line);
        Assert.Equal(4, slow.Code);
        Assert.Equal(0, next.Code);
        Assert.StartsWith(Restarted(lab, "page", "/__login/home"), next.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", next.Line, StringComparison.Ordinal);
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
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

    // The unexplained failure is a real failure of Playwright in a command: on /__trap the tag of #crashed is read by a
    // getter of the page that throws (its words decide nothing, FailureMapTests). A selector the browser refuses is
    // explained (issue #138) and never asks the driver: SelectorErrorTests.
    [Theory]
    [InlineData("/__trap", "css:#plain", "get", "css:#crashed")]
    [InlineData("/", "css:#desc", "set", "css:#status", "x")]
    public async Task UnexplainedFailureOrTimeout_DriverDead_AnswersBrowserClosed_NextCommandSaysBrowserRestartedAsync(
        string path,
        string probe,
        string command,
        string address,
        string? value = null)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("d", Open, path)).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;

        counting.DriverDead(dead: true);
        HostReply failed = await lab.AskAsync("d", value is null ? [command, address] : [command, address, value]);
        counting.DriverDead(dead: false);
        HostReply next = await lab.AskAsync("d", "get", probe);
        HostReply after = await lab.AskAsync("d", "get", probe);

        Assert.Equal(Closed, failed.Line);
        Assert.Equal(3, failed.Code);
        Assert.Equal(1, counting.DriverChecks);
        Assert.Equal(0, next.Code);
        Assert.StartsWith(Restarted(lab, "browser", path), next.Line, StringComparison.Ordinal);
        Assert.Equal(0, after.Code);
        Assert.DoesNotContain("restarted", after.Line, StringComparison.Ordinal);
        Assert.Equal(1, counting.Restarts);
        Assert.Equal(generation + 1, counting.Generation);
        Assert.Equal(1, counting.DriverChecks);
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

    // The browser of the host alone, without a host or a site: a restart that a second session asks for after the
    // first one restarted the browser is no second launch, an older generation finds the browser alive, and the
    // forced restart launches again. The queue of the host never lets two restarts run at once, so they run in turn.
    [Fact]
    public async Task RestartSeen_SameGenerationTwiceIsOneLaunch_OlderGenerationAlive_ForcedRestartStillLaunchesAsync()
    {
        CancellationToken cancel = TestContext.Current.CancellationToken;
        using HostBrowser host = new(
            LabProfile.Make(new Uri("http://127.0.0.1:9/"), withBuild: false), Environment.GetEnvironmentVariables());
        Assert.False(await host.CheckDriverAsync(cancel));
        Assert.True(await host.EnsureAsync(cancel));
        int first = host.Generation;

        // the first session saw the browser of generation first gone: one launch
        Assert.True(await host.RestartAsync(first, cancel));
        Assert.Equal(first + 1, host.Generation);

        // a second session whose command saw the same generation: the new browser is there, no launch
        Assert.True(await host.RestartAsync(first, cancel));
        Assert.Equal(first + 1, host.Generation);

        // a session that saw an older generation finds the browser alive: no launch, and the browser makes a context
        // (the check of the driver is a plain context, made and closed; the options of a context are banned here)
        Assert.True(await host.RestartAsync(first - 1, cancel));
        Assert.Equal(first + 1, host.Generation);
        Assert.True(await host.CheckDriverAsync(cancel));
        Assert.Equal(first + 1, host.Generation);
        Assert.True(host.IsAlive);

        // the forced restart launches again
        Assert.True(await host.RestartAsync(cancel));
        Assert.Equal(first + 2, host.Generation);
        Assert.True(host.IsAlive);
    }
}
