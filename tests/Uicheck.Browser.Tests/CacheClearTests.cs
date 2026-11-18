using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Browser.Tests;

// cache clear: the browser side of the cache of one session, then a fresh context and page on the same URL
// (decision 0002 B7). The clear replaces the context and the page of a live session, so most of these tests
// look at what the rest of the host sees of the swap.
public sealed partial class CacheClearTests
{
    private const string Open = "open";
    private const string Bundle = "/static/app.";

    [GeneratedRegex(@"^build=p""b1"" page=p""b1"" stale=no from_cache=yes transfer=0 delivery=cache$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FromCache { get; }

    [GeneratedRegex(@"^build=p""b1"" page=p""b1"" stale=no from_cache=no transfer=[1-9]\d* delivery=network$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Refetched { get; }

    [GeneratedRegex(@"^busy: cache since \d\d:\d\d:\d\d$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BusyOnClear { get; }

    private static string Origin(LabHost lab) => lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);

    private static string Cleared(LabHost lab) => "cache cleared origin=" + Origin(lab) + " context=new";

    private static int BundleRequests(LabHost lab) => lab.Fixture.RequestedPaths.Count(path => path.StartsWith(Bundle, StringComparison.Ordinal));

    // The page is loaded twice: the second load takes the immutable bundle from the cache of the browser.
    private static async Task WarmAsync(LabHost lab, string session)
    {
        _ = await lab.AskAsync(session, Open, "/");
        _ = await lab.AskAsync(session, Open, "/");
    }

    // Every file under the state directory, relative, in a stable order.
    private static string[] Files(LabHost lab)
    {
        IEnumerable<string> all = Directory.EnumerateFiles(lab.StatePath, "*", SearchOption.AllDirectories);
        return [.. all.Select(path => Path.GetRelativePath(lab.StatePath, path)).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task Clear_BundleFromCacheBefore_RefetchedAfterAndFixtureSawItAgainAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await WarmAsync(lab, "c");
        HostReply before = await lab.AskAsync("c", "cache");
        int requestsBefore = BundleRequests(lab);

        HostReply clear = await lab.AskAsync("c", "cache", "clear");
        HostReply after = await lab.AskAsync("c", "cache");
        HostReply where = await lab.AskAsync("c", "get", "css:#desc");

        Assert.Matches(FromCache, before.Line);
        Assert.Equal(0, clear.Code);
        Assert.Equal(Cleared(lab), clear.Line);
        Assert.Equal(0, after.Code);
        Assert.Matches(Refetched, after.Line);
        Assert.Equal(requestsBefore + 1, BundleRequests(lab));
        Assert.Equal(0, where.Code);
    }

    [Fact]
    public async Task Clear_ThePageStaysOnTheSameUrlAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("u", Open, "/screen/SO301000");
        Assert.Equal(1, lab.Fixture.RequestedPaths.Count(path => path is "/screen/SO301000"));

        HostReply clear = await lab.AskAsync("u", "cache", "clear");
        HostReply mark = await lab.AskAsync("u", "mark");

        Assert.Equal(0, clear.Code);
        // the fresh page asked the server for the page of the screen again: it is on the same URL
        Assert.Equal(2, lab.Fixture.RequestedPaths.Count(path => path is "/screen/SO301000"));
        Assert.Equal(0, mark.Code);
    }

    [Fact]
    public async Task Clear_LoginSurvives_NoLoginExpiredAndTheLoggedInPageAnswersAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("l", Open, "/__login/home");

        HostReply clear = await lab.AskAsync("l", "cache", "clear");
        HostReply signedIn = await lab.AskAsync("l", "get", "css:#signed-in");

        Assert.Equal(0, clear.Code);
        Assert.Equal(0, signedIn.Code);
        Assert.DoesNotContain("login expired", signedIn.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", signedIn.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_CookieSetAfterTheLoginStateWasWritten_SurvivesInTheFreshContextAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("k", Open, "/");

        // The cookie of the file is dead now; the page signs in again and holds a newer cookie.
        lab.Fixture.InvalidateLoginSessions();
        _ = await lab.AskAsync("k", Open, "/__login/auto");
        HostReply before = await lab.AskAsync("k", "get", "css:#signed-in");

        HostReply clear = await lab.AskAsync("k", "cache", "clear");
        HostReply after = await lab.AskAsync("k", "get", "css:#signed-in");

        Assert.Equal(0, before.Code);
        Assert.Equal(0, clear.Code);
        // the fresh page shows /__login/home: it is signed in only when the newer cookie came along
        Assert.Equal(0, after.Code);
        Assert.Contains("signed in", after.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_StateFileUntouchedAndNoNewFileButJournalAndOutAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await WarmAsync(lab, "f");
        _ = await lab.AskAsync("f", "cache");
        byte[] stateBefore = await File.ReadAllBytesAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        string[] filesBefore = Files(lab);
        UnixFileMode modeBefore = OperatingSystem.IsWindows() ? default : File.GetUnixFileMode(lab.Paths.StorageStatePath);

        HostReply clear = await lab.AskAsync("f", "cache", "clear");
        HostReply after = await lab.AskAsync("f", "cache");

        byte[] stateAfter = await File.ReadAllBytesAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        Assert.Equal(0, clear.Code);
        Assert.Equal(0, after.Code);
        Assert.Equal(stateBefore, stateAfter);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(modeBefore, File.GetUnixFileMode(lab.Paths.StorageStatePath));
        }

        string[] added = [.. Files(lab).Except(filesBefore, StringComparer.Ordinal)];
        Assert.All(added, path => Assert.True(
            path.StartsWith("journal" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || path.StartsWith("out" + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            path));
        Assert.Empty(filesBefore.Except(Files(lab), StringComparer.Ordinal));
    }

    [Fact]
    public async Task Clear_NetErrorsMarksAndRefsRestartAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("r", Open, "/");
        HostReply find = await lab.AskAsync("r", "find", "Description");
        Assert.EndsWith("e1", find.Line, StringComparison.Ordinal);
        Assert.Equal(0, (await lab.AskAsync("r", "get", "ref:e1")).Code);
        _ = await lab.AskAsync("r", "act", "css:#btn-save");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        HostReply netBefore = await lab.AskAsync("r", "net", "*api/save*");
        _ = await lab.AskAsync("r", "mark");
        HostReply mark2 = await lab.AskAsync("r", "mark");

        HostReply clear = await lab.AskAsync("r", "cache", "clear");
        HostReply netAfter = await lab.AskAsync("r", "net", "*api/save*");
        HostReply staleRef = await lab.AskAsync("r", "get", "ref:e1");
        HostReply mark = await lab.AskAsync("r", "mark");

        Assert.StartsWith("1 match", netBefore.Line, StringComparison.Ordinal);
        Assert.Equal("mark 2", mark2.Line);
        Assert.Equal(0, clear.Code);
        Assert.StartsWith("0 matches", netAfter.Line, StringComparison.Ordinal);
        Assert.Equal("unknown ref: e1 (run find or tree)", staleRef.Line);
        Assert.Equal(2, staleRef.Code);
        // the clear behaves as a mark: it took number 3, the next mark is 4, never 1 again
        Assert.Equal("mark 4", mark.Line);

        JsonElement[] journal = await JournalAsync(lab, "r");
        JsonElement clearLine = Assert.Single(journal, line => IsClear(line));
        Assert.Equal(3, clearLine.GetProperty("mark").GetInt32());
        IEnumerable<int> numbers = journal
            .Where(line => IsClear(line) || line.GetProperty("cmd").GetString() is "mark")
            .Select(line => line.GetProperty("mark").GetInt32());
        Assert.Equal([1, 2, 3, 4], numbers);
    }

    private static bool IsClear(JsonElement line) =>
        line.GetProperty("cmd").GetString() is "cache" && line.GetProperty("args").GetArrayLength() is 1;

    private static async Task<JsonElement[]> JournalAsync(LabHost lab, string session)
    {
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(lab.StatePath, "journal", session + ".jsonl"), TestContext.Current.CancellationToken);
        return [.. lines.Select(line => JsonDocument.Parse(line).RootElement.Clone())];
    }

    [Fact]
    public async Task Clear_ErrorsOfTheOldPageAreNotCountedAfterAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("e", Open, "/__errors");
        _ = await lab.AskAsync("e", Open, "/__errors");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        HostReply before = await lab.AskAsync("e", "errors");

        HostReply clear = await lab.AskAsync("e", "cache", "clear");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        HostReply after = await lab.AskAsync("e", "errors");

        Assert.StartsWith("2 console, 2 page errors", before.Line, StringComparison.Ordinal);
        Assert.Equal(0, clear.Code);
        // the fresh page loads the page of errors once: its own two errors, not four
        Assert.StartsWith("1 console, 1 page errors", after.Line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("clear extra")]
    [InlineData("bogus")]
    [InlineData("clear clear")]
    [InlineData("CLEAR")]
    public async Task Cache_WrongArguments_UsageCode2AndThePageStaysAsync(string arguments)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await WarmAsync(lab, "w");
        string[] args = ["cache", .. arguments.Split(' ')];

        HostReply reply = await lab.AskAsync("w", args);
        HostReply after = await lab.AskAsync("w", "cache");

        Assert.Equal(2, reply.Code);
        Assert.Equal("cache takes clear or nothing", reply.Line);
        // nothing was cleared: the page is the old one and still has its bundle from the cache
        Assert.Matches(FromCache, after.Line);
    }

    [Fact]
    public async Task Clear_SessionThatNeverOpenedAPage_GoesToTheBaseUrlAndAnswersClearedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        int rootBefore = lab.Fixture.RequestedPaths.Count(path => path is "/");

        // The page of the session is blank and the session has no URL: the clear goes to the base URL of the site.
        HostReply clear = await lab.AskAsync("fresh", "cache", "clear");
        int contextsAfterClear = lab.Counting!.OpenedContexts;
        int rootAfterClear = lab.Fixture.RequestedPaths.Count(path => path is "/");
        HostReply desc = await lab.AskAsync("fresh", "get", "css:#desc");
        HostReply mark = await lab.AskAsync("fresh", "mark");

        Assert.Equal(0, clear.Code);
        Assert.Equal(Cleared(lab), clear.Line);
        // the context the first command of the session opens, and the one of the swap of the clear
        Assert.Equal(2, contextsAfterClear);
        // the fresh page loaded the base URL once, and the next command runs on it as it is, no restart line
        Assert.Equal(rootBefore + 1, rootAfterClear);
        Assert.Equal(0, desc.Code);
        Assert.DoesNotContain("restarted", desc.Line, StringComparison.Ordinal);
        // the clear took the mark 1
        Assert.Equal("mark 2", mark.Line);
        Assert.Equal(2, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task Clear_FirstCommandAndTheBaseUrlIsNotOfTheWeb_AnswersBrowserClosedClearsNothingAsync()
    {
        // The reader of sites.json refuses such a base URL; a profile built in code may still hold one.
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            shape: profile => profile with { BaseUrl = new Uri("file:///lab/") });

        HostReply clear = await lab.AskAsync("fresh", "cache", "clear");
        int contextsAfterClear = lab.Counting!.OpenedContexts;
        HostReply open = await lab.AskAsync("fresh", Open, lab.Url("/").AbsoluteUri);
        HostReply mark = await lab.AskAsync("fresh", "mark");

        Assert.Equal(3, clear.Code);
        Assert.Equal("browser closed: run the command again", clear.Line);
        // the context of the first command only: the clear opened none of its own
        Assert.Equal(1, contextsAfterClear);
        Assert.Equal(0, open.Code);
        // nothing was cleared and no mark was taken
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(1, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task Clear_IdnBaseUrl_AnswerShowsThePunycodeOriginAndThePageComesBackAsync()
    {
        // The page is on the fixture (127.0.0.1); only the base URL of the profile names an IDN host. The protocol
        // gets its punycode form (a host that the browser never saw: nothing to clear there, and no failure), and the
        // answer shows the same form, as every answer line shows an origin (SiteOrigin.Of). The call of the protocol
        // is read through the recorder of the contexts.
        Uri idn = new("http://bücher.example:8123/");
        await using LabHost lab = await LabHost.StartAsync(login: true, shape: profile => profile with { BaseUrl = idn });
        lab.Counting!.RecordsClears = true;
        _ = await lab.AskAsync("i", Open, lab.Url("/screen/SO301000").AbsoluteUri);

        HostReply clear = await lab.AskAsync("i", "cache", "clear");
        HostReply mark = await lab.AskAsync("i", "mark");

        Assert.Equal(["http://xn--bcher-kva.example:8123"], lab.Counting.ClearedOrigins);
        Assert.Equal(0, clear.Code);
        Assert.Equal("cache cleared origin=http://xn--bcher-kva.example:8123 context=new", clear.Line);
        Assert.DoesNotContain("bücher", clear.Line, StringComparison.Ordinal);
        Assert.Equal(2, lab.Fixture.RequestedPaths.Count(path => path is "/screen/SO301000"));
        Assert.Equal("mark 2", mark.Line);
    }

    [Fact]
    public async Task Cache_BogusArgumentOnSessionWithoutBrowser_OpensNoContextAndIsJournaledWithCode2Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);

        HostReply reply = await lab.AskAsync("nb", "cache", "bogus");

        Assert.Equal(2, reply.Code);
        Assert.Equal("cache takes clear or nothing", reply.Line);
        Assert.Equal(0, lab.Counting!.OpenedContexts);
        JsonElement line = Assert.Single(await JournalAsync(lab, "nb"));
        Assert.Equal("cache", line.GetProperty("cmd").GetString());
        Assert.Equal(2, line.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Clear_JournalHoldsCacheWithArgsClearAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("j", Open, "/");

        HostReply clear = await lab.AskAsync("j", "cache", "clear");
        _ = await lab.AskAsync("j", "cache", "bogus");

        string[] lines = await File.ReadAllLinesAsync(Path.Combine(lab.StatePath, "journal", "j.jsonl"), TestContext.Current.CancellationToken);
        Assert.Equal(3, lines.Length);
        using JsonDocument step = JsonDocument.Parse(lines[1]);
        Assert.Equal("cache", step.RootElement.GetProperty("cmd").GetString());
        Assert.Equal(["clear"], step.RootElement.GetProperty("args").EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(0, step.RootElement.GetProperty("code").GetInt32());
        Assert.Equal(clear.Line, step.RootElement.GetProperty("answer").GetString());
        using JsonDocument bogus = JsonDocument.Parse(lines[2]);
        Assert.Equal(2, bogus.RootElement.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Clear_OffSitePage_AnswerNamesTheProfileOriginAndThePageComesBackAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);

        // localhost is another origin than 127.0.0.1 for the browser; the fixture listens on 127.0.0.1 only.
        string offSite = "http://localhost:" + lab.Fixture.BaseAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/";
        HostReply open = await lab.AskAsync("o", Open, offSite);
        HostReply clear = await lab.AskAsync("o", "cache", "clear");
        HostReply next = await lab.AskAsync("o", "mark");

        Assert.Equal(0, open.Code);
        Assert.Equal(Cleared(lab), clear.Line);
        Assert.DoesNotContain("localhost", clear.Line, StringComparison.Ordinal);
        // the clear took the mark 1
        Assert.Equal("mark 2", next.Line);
    }

    [Fact]
    public async Task Clear_SecondSessionOfTheHost_PageNetLoginAndCacheUntouchedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await WarmAsync(lab, "a");
        await WarmAsync(lab, "b");
        _ = await lab.AskAsync("b", "act", "css:#btn-save");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        HostReply netBefore = await lab.AskAsync("b", "net", "*api/save*");
        HostReply bBefore = await lab.AskAsync("b", "cache");
        int requestsBefore = BundleRequests(lab);

        HostReply clear = await lab.AskAsync("a", "cache", "clear");

        HostReply netAfter = await lab.AskAsync("b", "net", "*api/save*");
        HostReply bAfter = await lab.AskAsync("b", "cache");
        _ = await lab.AskAsync("b", Open, "/");
        HostReply bReloaded = await lab.AskAsync("b", "cache");
        _ = await lab.AskAsync("b", Open, "/__login/home");
        HostReply login = await lab.AskAsync("b", "get", "css:#signed-in");

        Assert.Equal(0, clear.Code);
        Assert.Equal(netBefore.Line, netAfter.Line);
        Assert.Equal(bBefore.Line, bAfter.Line);
        // b loads its page again after the clear of a: its bundle still comes from its cache, the fixture did not
        // see the bundle again from b (the one request is the refetch of a)
        Assert.Matches(FromCache, bReloaded.Line);
        Assert.Equal(requestsBefore + 1, BundleRequests(lab));
        Assert.Equal(0, login.Code);
        Assert.Contains("signed in", login.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_CommandsQueuedBehindIt_RunOnTheNewPageAndAnswerNormallyAsync()
    {
        // the queued commands wait for their turn behind the swap of the clear, which under load takes longer than
        // the default wait of 5 s (the busy answer would then be right)
        await using LabHost lab = await LabHost.StartAsync(login: true, busyWait: TimeSpan.FromSeconds(60));
        await WarmAsync(lab, "q");

        Task<HostReply> clear = Task.Run(async () => await lab.AskAsync("q", "cache", "clear"), TestContext.Current.CancellationToken);
        await Task.Delay(30, TestContext.Current.CancellationToken);
        HostReply[] queued = await Task.WhenAll(
            lab.AskAsync("q", "get", "css:#desc"),
            lab.AskAsync("q", "get", "css:#desc"),
            lab.AskAsync("q", "cache"),
            lab.AskAsync("q", "mark"));
        HostReply cleared = await clear;
        HostReply last = await lab.AskAsync("q", "cache");

        Assert.Equal(0, cleared.Code);
        Assert.Equal(Cleared(lab), cleared.Line);
        Assert.All(queued, reply => Assert.DoesNotContain("browser closed", reply.Line, StringComparison.Ordinal));
        Assert.All(queued, reply => Assert.True(reply.Code is 0, reply.Line));
        // whichever of the queued commands ran after the clear ran on the new page; the last one certainly did
        Assert.Matches(Refetched, last.Line);
        Assert.Equal(2, lab.Counting!.OpenedContexts);
    }

    // The clear is held inside its turn of the queue (its fresh context waits on a gate of the test), so the commands
    // behind it are asked while the queue is certainly held by the cache command: no race of the ping and the clear for
    // the queue, and no ping between the turn being taken and the name of the clear going into the queue.
    [Fact]
    public async Task Clear_WithNoWait_ACommandBehindItAnswersBusyCode4Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, busyWait: TimeSpan.Zero);
        await WarmAsync(lab, "n");
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lab.Counting!.HoldNextContext(release.Task);

        Task<HostReply> clear = Task.Run(async () => await lab.AskAsync("n", "cache", "clear"), TestContext.Current.CancellationToken);
        List<HostReply> busy = [];
        try
        {
            // A clear that answers without asking for its context answers here, and the test fails on its line.
            Task held = lab.Counting.ContextHeldAsync(TestContext.Current.CancellationToken);
            Task first = await Task.WhenAny(held, clear);
            Assert.True(
                first == held,
                "the clear answered without asking for its fresh context: " + (clear.IsCompleted ? (await clear).Line : string.Empty));
            for (int i = 0; i < 3; i++)
            {
                busy.Add(await lab.AskAsync("n", "ping"));
            }
        }
        finally
        {
            release.SetResult();
        }

        HostReply cleared = await clear;
        HostReply after = await lab.AskAsync("n", "cache");

        Assert.Equal(0, cleared.Code);
        Assert.NotEmpty(busy);
        Assert.All(busy, reply => Assert.Equal(4, reply.Code));
        Assert.All(busy, reply => Assert.Matches(BusyOnClear, reply.Line));
        Assert.Matches(Refetched, after.Line);
    }

    // cache clear blank (what the stale check of a run sends): the page goes to about:blank before the clear and the
    // fresh page stays there, so nothing is reopened: the request log of the fixture shows no request of the page after
    // the clear started, and none at all once it answered. The page is on no page of the site: a cache tied to the URL
    // it had answers "page left the target". The session goes on with the next open.
    [Fact]
    public async Task ClearBlank_LeavesThePageOnAboutBlank_AndReopensNothingAsync()
    {
        const string Page = "/screen/SO301000";
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("b", Open, Page)).Code);
        Assert.Equal(1, lab.Fixture.RequestedPaths.Count(path => path is Page));

        HostReply clear = await lab.AskAsync("b", "cache", "clear", "blank");
        int answered = lab.Fixture.RequestedPaths.Count;
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        string[] later = [.. lab.Fixture.RequestedPaths.Skip(answered)];
        HostReply expect = await lab.AskAsync("b", "cache", "expect", lab.Url(Page).AbsoluteUri);
        HostReply reopen = await lab.AskAsync("b", Open, Page);

        Assert.Equal(0, clear.Code);
        Assert.Equal(Cleared(lab), clear.Line);
        Assert.Equal(2, lab.Counting!.OpenedContexts);
        // the page of the screen was asked once, by the open before the clear: the clear reopened nothing
        Assert.Equal(1, lab.Fixture.RequestedPaths.Take(answered).Count(path => path is Page));
        Assert.True(later.Length is 0, "requests after the blank clear answered: " + string.Join(", ", later));
        Assert.Equal(new HostReply("page left the target", 3), expect);
        Assert.Equal(0, reopen.Code);
        Assert.Equal(2, lab.Fixture.RequestedPaths.Count(path => path is Page));
    }

    // The stale check of a run clears blank on its own session before its first open; a session that never opened a
    // page (the session of the run on a fresh host) is cleared as well, never "browser closed". (The start of the
    // session itself may ask the site; that is not a reopen.)
    [Fact]
    public async Task ClearBlank_OnASessionThatNeverOpened_ClearsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);

        HostReply clear = await lab.AskAsync("never", "cache", "clear", "blank");

        Assert.Equal(new HostReply(Cleared(lab), 0), clear);
    }

    // A run holds the one queue of the host only briefly: while the session of the run does what its stale check does
    // (cache clear blank, open the screen, cache expect the screen: the exact calls RunStaleCheckTests pins), the get of
    // an agent session answers, its own answer or busy, within the busy wait of the host (and the time of the get
    // itself). The run is replayed through the pipe: the stale check of the executable sends nothing else.
    [Fact]
    public async Task ClearBlank_DuringTheStaleCheckOfARun_AnAgentGetAnswersWithinTheBusyWaitAsync()
    {
        TimeSpan busyWait = TimeSpan.FromSeconds(5);
        TimeSpan ownTime = TimeSpan.FromSeconds(3);
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: true, acuui: true, busyWait: busyWait);
        Assert.Equal(0, (await lab.AskAsync("agent", Open, "SO301000")).Code);
        Assert.Equal(0, (await lab.AskAsync("run-check", Open, "SO301000")).Code);

        // The first get of the agent is on its way before the stale check starts; the next ones follow each other
        // until the stale check has answered.
        long at = TimeProvider.System.GetTimestamp();
        Task<HostReply> get = lab.AskAsync("agent", "get", "Order.Status");
        Task<HostReply[]> staleCheck = Task.Run(
            async () => new[]
            {
                await lab.AskAsync("run-check", "cache", "clear", "blank"),
                await lab.AskAsync("run-check", Open, "SO301000"),
                await lab.AskAsync("run-check", "cache", "expect", "SO301000"),
            },
            TestContext.Current.CancellationToken);

        List<(HostReply Reply, TimeSpan Took)> gets = [];
        while (true)
        {
            HostReply reply = await get;
            gets.Add((reply, TimeProvider.System.GetElapsedTime(at)));
            if (staleCheck.IsCompleted)
            {
                break;
            }

            at = TimeProvider.System.GetTimestamp();
            get = lab.AskAsync("agent", "get", "Order.Status");
        }

        HostReply[] check = await staleCheck;
        Assert.Equal(Cleared(lab), check[0].Line);
        Assert.True(check[1].Code is 0, check[1].Line);
        Assert.True(check[2].Code is 0 or 1, check[2].Line);
        Assert.All(gets, get => Assert.True(
            get.Reply.Code is 0 || (get.Reply.Code is 4 && get.Reply.Line.StartsWith("busy: ", StringComparison.Ordinal)),
            get.Reply.Line));
        TimeSpan longest = gets.Max(get => get.Took);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{gets.Count} gets of the agent during the stale check, {gets.Count(get => get.Reply.Code is 4)} busy, longest {longest.TotalMilliseconds:F0} ms"));
        Assert.True(
            longest < busyWait + ownTime,
            "the longest get of the agent took " + longest.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s");
    }

    [Fact]
    public async Task Clear_TwoInARow_BothSucceedAndEachOpensOneContextAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("t", Open, "/");
        Assert.Equal(1, lab.Counting!.OpenedContexts);

        HostReply first = await lab.AskAsync("t", "cache", "clear");
        HostReply second = await lab.AskAsync("t", "cache", "clear");
        HostReply after = await lab.AskAsync("t", "cache");

        Assert.Equal(Cleared(lab), first.Line);
        Assert.Equal(Cleared(lab), second.Line);
        Assert.Matches(Refetched, after.Line);
        Assert.Equal(3, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task Clear_ThenStop_HostLeavesCleanlyAfterTheSwapAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("s", Open, "/");
        _ = await lab.AskAsync("s", "cache", "clear");

        // The host stops and its browser goes with the contexts; a context left behind would hold the stop
        // (the wait of StopAsync is 30 s). The count of live contexts cannot be asked in this tier.
        await lab.StopAsync();

        Assert.Equal(2, lab.Counting!.OpenedContexts);
    }

    [Theory]
    [InlineData("group-readable")]
    [InlineData("unreadable")]
    [InlineData("missing")]
    public async Task Clear_LoginStateRefused_TheOldPageStillAnswersAndNoContextIsLeakedAsync(string damage)
    {
        if (OperatingSystem.IsWindows())
        {
            // modes of files are a Unix matter
            return;
        }

        await using LabHost lab = await LabHost.StartAsync(login: true);
        await WarmAsync(lab, "d");
        string path = lab.Paths.StorageStatePath;
        byte[] original = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        if (damage is "group-readable")
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        }
        else if (damage is "unreadable")
        {
            File.SetUnixFileMode(path, UnixFileMode.None);
        }
        else
        {
            File.Delete(path);
        }

        int requestsBefore = BundleRequests(lab);
        HostReply clear = await lab.AskAsync("d", "cache", "clear");
        HostReply old = await lab.AskAsync("d", "cache");
        HostReply get = await lab.AskAsync("d", "get", "css:#desc");

        // the refusal clears nothing: the bundle of the old page still comes from the cache, no request
        Assert.Equal(requestsBefore, BundleRequests(lab));

        // the refusal is the refusal the open of a page gives for such a file; the old page answers
        Assert.NotEqual(0, clear.Code);
        Assert.DoesNotContain("cache cleared", clear.Line, StringComparison.Ordinal);
        Assert.Matches(FromCache, old.Line);
        Assert.Equal(0, get.Code);
        Assert.Equal(1, lab.Counting!.OpenedContexts);
        if (damage is "missing")
        {
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(original, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Clear_PageDoesNotComeBack_SessionKeepsTheFreshContextAndARetryGoesToTheUrlAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("h", Open, "/__login/home");
        _ = await lab.AskAsync("other", Open, "/");

        // The site goes away: the clear itself works, the fresh page cannot load the old URL.
        await lab.SiteDownAsync();
        HostReply clear = await lab.AskAsync("h", "cache", "clear");
        HostReply next = await lab.AskAsync("h", "mark");
        HostReply other = await lab.AskAsync("other", "mark");
        int contextsWhileDown = lab.Counting!.OpenedContexts;

        // The site comes back on its address: a retried clear goes to the URL of the page.
        await lab.SiteBackAsync();
        HostReply retry = await lab.AskAsync("h", "cache", "clear");
        HostReply signedIn = await lab.AskAsync("h", "get", "css:#signed-in");

        // the answer of a failed open for an unreachable site, or the timeout of the clear; never "browser closed"
        Assert.True(
            (clear.Code is 3 && clear.Line.StartsWith("site unavailable: ", StringComparison.Ordinal))
            || (clear.Code is 4 && clear.Line is "timeout: cache"),
            clear.Code.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + clear.Line);
        // the next command runs in the same context: no restart line, the mark after the clear is 2
        Assert.Equal(0, next.Code);
        Assert.Equal("mark 2", next.Line);
        Assert.Equal("mark 1", other.Line);
        // h, other, and the fresh context of h, which the session kept: no fourth context from the next command
        Assert.Equal(3, contextsWhileDown);
        Assert.Equal(0, retry.Code);
        Assert.Equal(Cleared(lab), retry.Line);
        Assert.Equal(4, lab.Counting.OpenedContexts);
        // the fresh page is on the URL of the old one, and the login came along twice
        Assert.Equal(1, lab.Fixture.RequestedPaths.Count(path => path is "/__login/home"));
        Assert.Equal(0, signedIn.Code);
        Assert.Contains("signed in", signedIn.Line, StringComparison.Ordinal);
    }

    // The seam of the clear (#47): the step holds the clear once the session of the protocol is attached, before any
    // call of the clear goes out. The deadline is short but leaves the attach time to reach the step, and it must
    // expire: the step never ends. The step tells that it was reached, so the timeout is the one of the held clear.
    [Fact]
    public async Task Clear_DeadlineReachedWhileHeld_AnswersTimeoutClearsNothingAndTheSessionGoesOnAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Counting!.RecordsClears = true;
        await WarmAsync(lab, "to");
        int requestsBefore = BundleRequests(lab);
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lab.Probe = async (session, cancellationToken) => await CacheClear.RunAsync(
            session,
            lab.Counting,
            session.Context.Options.Profile!,
            blank: false,
            TimeSpan.FromSeconds(5),
            async token =>
            {
                _ = reached.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            cancellationToken);

        HostReply clear = await lab.AskAsync("to", "__probe");

        // the step was reached before the deadline expired: the timeout comes from the held clear, not the attach
        Assert.True(reached.Task.IsCompletedSuccessfully, "the clear answered without reaching the step");
        Assert.Equal(new HostReply("timeout: cache", 4), clear);
        await AssertUntouchedAndGoesOnAsync(lab, "to", requestsBefore);
    }

    // The seam of the clear (#47): the step tells that the clear holds there, then the token of the command is
    // cancelled. The deadline is long: only the cancel stops the clear.
    [Fact]
    public async Task Clear_CancelledWhileHeld_ThrowsOperationCanceledClearsNothingAndTheSessionGoesOnAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Counting!.RecordsClears = true;
        await WarmAsync(lab, "ca");
        int requestsBefore = BundleRequests(lab);
        Exception? thrown = null;
        lab.Probe = async (session, cancellationToken) =>
        {
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<Answer> held = CacheClear.RunAsync(
                session,
                lab.Counting,
                session.Context.Options.Profile!,
                blank: false,
                TimeSpan.FromMinutes(10),
                async token =>
                {
                    _ = reached.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                },
                stop.Token);

            // A clear that answers without reaching the step answers here, and the test fails on its line.
#pragma warning disable VSTHRD003 // the task of the step of this test, completed when the clear holds there
            if (await Task.WhenAny(reached.Task, held) == held)
#pragma warning restore VSTHRD003
            {
                return await held;
            }

            await stop.CancelAsync();
#pragma warning disable VSTHRD003 // the clear this probe started above
            thrown = await Record.ExceptionAsync(async () => await held);
#pragma warning restore VSTHRD003
            return new Answer("held and cancelled", ExitCode.Ok);
        };

        HostReply probe = await lab.AskAsync("ca", "__probe");

        Assert.Equal(new HostReply("held and cancelled", 0), probe);
        _ = Assert.IsType<OperationCanceledException>(thrown, exactMatch: false);
        await AssertUntouchedAndGoesOnAsync(lab, "ca", requestsBefore);
    }

    // After a clear stopped before its calls went out: nothing was cleared and no context was opened, the old page
    // answers, no mark was taken, an open works, a real clear works, and the host stops cleanly.
    private static async Task AssertUntouchedAndGoesOnAsync(LabHost lab, string session, int requestsBefore)
    {
        HostReply old = await lab.AskAsync(session, "cache");
        HostReply get = await lab.AskAsync(session, "get", "css:#desc");
        HostReply mark = await lab.AskAsync(session, "mark");
        HostReply open = await lab.AskAsync(session, Open, "/__login/home");
        HostReply signedIn = await lab.AskAsync(session, "get", "css:#signed-in");
        string[] clearedBefore = [.. lab.Counting!.ClearedOrigins];
        int contextsBefore = lab.Counting.OpenedContexts;
        int requestsAfterStop = BundleRequests(lab);

        HostReply retry = await lab.AskAsync(session, "cache", "clear");
        _ = await lab.AskAsync(session, Open, "/");
        HostReply after = await lab.AskAsync(session, "cache");

        // no call of the clear went out, and the old page still has its bundle from the cache
        Assert.Empty(clearedBefore);
        Assert.Matches(FromCache, old.Line);
        Assert.Equal(requestsBefore, requestsAfterStop);
        Assert.Equal(0, get.Code);
        Assert.DoesNotContain("restarted", get.Line, StringComparison.Ordinal);
        // the stopped clear took no mark and left the context of the session alone: no fresh one was opened
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(1, contextsBefore);
        Assert.Equal(0, open.Code);
        Assert.Equal(0, signedIn.Code);
        Assert.Contains("signed in", signedIn.Line, StringComparison.Ordinal);
        // a clear after it works as any clear: one fresh context, the bundle fetched again
        Assert.Equal(Cleared(lab), retry.Line);
        Assert.Equal([Origin(lab)], lab.Counting.ClearedOrigins);
        Assert.Equal(2, lab.Counting.OpenedContexts);
        Assert.Matches(Refetched, after.Line);

        // a context or a session of the protocol left behind would hold the stop (its wait is 30 s)
        await lab.StopAsync();
    }
}
