using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A dead page costs only its own session: its next command gets a new context in the browser that is there, and the
// other sessions of the host see nothing of it. Only a browser that is gone is launched again, once for all the
// sessions (decision 0002 B1, B14). The members of Playwright are banned in this tier, and Chromium does not let a
// script close the page of a session (window.close() of a window the script did not open is refused): the page is
// gone through the test command __page-gone (MarkDead, where the close and the crash of a page end), and the browser
// is gone through the seam of the host browser, whose next restart closes the old browser for real and launches a
// new one.
public sealed class DeadPageTests
{
    private const string Open = "open";
    private const string Home = "/__login/home";

    // The longest a pair of commands may take: two reopens of 30 s at most each, and some room.
    private static readonly TimeSpan _bound = TimeSpan.FromSeconds(80);

    // The wait for a turn of a lab whose commands queue behind a restart of another session: a restart under load
    // takes longer than the default of 5 s, and the busy answer would then be right. It stays below the bound.
    private static readonly TimeSpan _turnWait = TimeSpan.FromSeconds(60);

    private static string Restarted(LabHost lab, string what, string path) =>
        what + " restarted: reopened " + lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority) + path + ", marks lost; ";

    private static int Requests(LabHost lab, string path) => lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // Two sessions of one host: a on its first page with a mark, b on the root with a mark and a request in its table
    // of the net.
    private static async Task<HostReply> TwoSessionsAsync(LabHost lab, string aPath)
    {
        Assert.Equal(0, (await lab.AskAsync("a", Open, aPath)).Code);
        Assert.Equal("mark 1", (await lab.AskAsync("a", "mark")).Line);
        Assert.Equal(0, (await lab.AskAsync("b", Open, "/")).Code);
        Assert.Equal("mark 1", (await lab.AskAsync("b", "mark")).Line);
        Assert.Equal(0, (await lab.AskAsync("b", "act", "css:#btn-save")).Code);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        HostReply net = await lab.AskAsync("b", "net", "*api/save*");
        Assert.StartsWith("1 match", net.Line, StringComparison.Ordinal);
        Assert.Equal(2, lab.Counting!.OpenedContexts);
        return net;
    }

    // The page of a is gone, the way its close or its crash tells the session.
    private static async Task PageOfAGoneAsync(LabHost lab) =>
        Assert.Equal("page gone", (await lab.AskAsync("a", "__page-gone")).Line);

    [Fact]
    public async Task DeadPage_ItsSessionGetsPageRestarted_TheOtherSessionAndTheBrowserUntouchedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply netBefore = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;
        int rootBefore = Requests(lab, "/");

        await PageOfAGoneAsync(lab);
        HostReply a = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply aNext = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply aMark = await lab.AskAsync("a", "mark");
        HostReply netAfter = await lab.AskAsync("b", "net", "*api/save*");
        HostReply b = await lab.AskAsync("b", "get", "css:#desc");
        HostReply bMark = await lab.AskAsync("b", "mark");

        // a: a new context on the same URL, logged in, its marks gone; once only
        Assert.Equal(0, a.Code);
        Assert.StartsWith(Restarted(lab, "page", Home), a.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", a.Line, StringComparison.Ordinal);
        Assert.Equal(0, aNext.Code);
        Assert.DoesNotContain("restarted", aNext.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", aMark.Line);

        // b: no restart line, its table of the net and its marks as they were, its page not loaded again
        Assert.Equal(netBefore.Line, netAfter.Line);
        Assert.Equal(0, b.Code);
        Assert.DoesNotContain("restarted", b.Line, StringComparison.Ordinal);
        Assert.Equal("mark 2", bMark.Line);
        Assert.Equal(rootBefore, Requests(lab, "/"));

        // the browser of the host was not launched again: one new context, for a
        Assert.Equal(generation, lab.Counting.Generation);
        Assert.Equal(0, lab.Counting.Restarts);
        Assert.True(lab.Counting.IsAlive);
        Assert.Equal(3, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task BrowserGone_FirstSessionRestartsIt_SecondSessionTakesAContextInTheSameNewBrowserAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;

        lab.Counting.Gone();
        HostReply a = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply b = await lab.AskAsync("b", "get", "css:#desc");
        HostReply bNext = await lab.AskAsync("b", "get", "css:#desc");
        HostReply bMark = await lab.AskAsync("b", "mark");

        Assert.Equal(0, a.Code);
        Assert.StartsWith(Restarted(lab, "browser", Home), a.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", a.Line, StringComparison.Ordinal);

        // b lost its context with the old browser: it says browser restarted (the browser did restart since its
        // context was made), and its new context is in the browser that a brought up
        Assert.Equal(0, b.Code);
        Assert.StartsWith(Restarted(lab, "browser", "/"), b.Line, StringComparison.Ordinal);
        Assert.Equal(0, bNext.Code);
        Assert.DoesNotContain("restarted", bNext.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", bMark.Line);

        // exactly one launch for both sessions
        Assert.Equal(generation + 1, lab.Counting.Generation);
        Assert.Equal(1, lab.Counting.Restarts);
        Assert.Equal(4, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task BrowserGone_BothSessionsAskAtOnce_OneLaunchAndBothAnswerAsync()
    {
        // the command that comes second waits for its turn behind the launch the first one runs
        await using LabHost lab = await LabHost.StartAsync(login: true, busyWait: _turnWait);
        _ = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;

        lab.Counting.Gone();
        HostReply[] replies = await Task
            .WhenAll(
                Task.Run(async () => await lab.AskAsync("a", "get", "css:#signed-in"), TestContext.Current.CancellationToken),
                Task.Run(async () => await lab.AskAsync("b", "get", "css:#desc"), TestContext.Current.CancellationToken))
            .WaitAsync(_bound, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.All(replies, reply => Assert.Equal(0, reply.Code));
        Assert.StartsWith(Restarted(lab, "browser", Home), replies[0].Line, StringComparison.Ordinal);
        Assert.StartsWith(Restarted(lab, "browser", "/"), replies[1].Line, StringComparison.Ordinal);
        Assert.Equal(generation + 1, lab.Counting.Generation);
        Assert.Equal(1, lab.Counting.Restarts);
    }

    [Fact]
    public async Task BrowserGone_RestartFailsOnce_TheCommandAnswersItAndTheNextOneRestartsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;

        lab.Counting.Gone();
        lab.Counting.FailNextRestarts(1);
        HostReply failed = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply retried = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply b = await lab.AskAsync("b", "get", "css:#desc");

        Assert.Equal(3, failed.Code);
        Assert.Equal("browser not started", failed.Line);
        Assert.Equal(0, retried.Code);
        Assert.StartsWith(Restarted(lab, "browser", Home), retried.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", retried.Line, StringComparison.Ordinal);
        Assert.Equal(0, b.Code);
        Assert.StartsWith(Restarted(lab, "browser", "/"), b.Line, StringComparison.Ordinal);
        Assert.Equal(generation + 1, lab.Counting.Generation);
        Assert.Equal(2, lab.Counting.Restarts);
    }

    [Fact]
    public async Task BrowserReplaced_ItsLateDisconnectDoesNotKillTheNewOneAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;

        // The old browser closes and a new one comes up; the event of the old one comes on a thread of Playwright,
        // at whatever time it comes. Whether it came before or after the new browser was set cannot be steered here.
        Assert.True(await lab.Browser.RestartAsync(TestContext.Current.CancellationToken));
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        Assert.True(lab.Counting.IsAlive);
        HostReply a = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply b = await lab.AskAsync("b", "get", "css:#desc");

        Assert.StartsWith(Restarted(lab, "browser", Home), a.Line, StringComparison.Ordinal);
        Assert.StartsWith(Restarted(lab, "browser", "/"), b.Line, StringComparison.Ordinal);
        // the replacement was the only launch: no session found the new browser dead
        Assert.Equal(generation + 1, lab.Counting.Generation);
        Assert.Equal(1, lab.Counting.Restarts);
        Assert.True(lab.Counting.IsAlive);
    }

    [Fact]
    public async Task DeadPage_TheCloseOfItsOldContextNeverEnds_TheQueueWaitsAboutThreeSecondsAndTheCommandAnswersAsync()
    {
        // The open of b queues behind the whole restart of a (the close, a new context, the reopen and the probe),
        // which under load takes longer than the default wait of 5 s: its wait for a turn is long.
        await using LabHost lab = await LabHost.StartAsync(login: true, busyWait: TimeSpan.FromSeconds(30));
        CountingBrowser counting = lab.Counting!;

        // the context of a closes without end; the context b opens after it is a plain one
        counting.HangCloses = true;
        Assert.Equal(0, (await lab.AskAsync("a", Open, Home)).Code);
        counting.HangCloses = false;
        await PageOfAGoneAsync(lab);

        Task<HostReply> b = Task.Run(async () => await lab.AskAsync("b", Open, "/"), TestContext.Current.CancellationToken);
        long start = TimeProvider.System.GetTimestamp();
        HostReply a = await lab.AskAsync("a", "get", "css:#signed-in");
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        HostReply bReply = await b.WaitAsync(_bound, TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply aNext = await lab.AskAsync("a", "get", "css:#signed-in");

        Assert.Equal(0, a.Code);
        Assert.StartsWith(Restarted(lab, "page", Home), a.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", a.Line, StringComparison.Ordinal);
        // the close held the command its deadline of 3 s, not forever, and the queue went on behind it
        Assert.InRange(took, TimeSpan.FromSeconds(2.9), TimeSpan.FromSeconds(30));
        Assert.Equal(0, bReply.Code);
        Assert.Equal(0, aNext.Code);
        Assert.DoesNotContain("restarted", aNext.Line, StringComparison.Ordinal);
        Assert.Equal(0, counting.Restarts);
    }

    [Fact]
    public async Task DeadPage_TheCloseOfItsOldContextNeverEnds_ACommandOfAnotherSessionWithTheDefaultBusyWaitAnswersAsync()
    {
        // The default wait for a turn (5 s). What the deadline of the close decides is timed alone, from the moment the
        // close is asked for to the moment the restart of a goes on and asks for its new context: about 3 s, below the
        // busy wait. b queues 2.5 s into the hanging close, behind it: the close still holds the queue for a moment,
        // and the rest of the restart of a (a new context, the reopen and the probe) gets the remaining 4.5 s of the
        // wait of b, so a slow machine is no reason for a busy answer. A close that hung without a deadline would
        // still make b answer busy.
        await using LabHost lab = await LabHost.StartAsync(login: true);
        CountingBrowser counting = lab.Counting!;
        TaskCompletionSource<long> heldClose = new(TaskCreationOptions.RunContinuationsAsynchronously);
        counting.TellCloseHeld(heldClose);
        counting.HangCloses = true;
        Assert.Equal(0, (await lab.AskAsync("a", Open, Home)).Code);
        counting.HangCloses = false;
        Assert.Equal(0, (await lab.AskAsync("b", Open, "/")).Code);
        await PageOfAGoneAsync(lab);

        Task<HostReply> a = Task.Run(async () => await lab.AskAsync("a", "get", "css:#signed-in"), TestContext.Current.CancellationToken);
        long closeAsked = await heldClose.Task.WaitAsync(_bound, TimeProvider.System, TestContext.Current.CancellationToken);
        TimeSpan intoTheClose = TimeSpan.FromSeconds(2.5) - TimeProvider.System.GetElapsedTime(closeAsked);
        if (intoTheClose > TimeSpan.Zero)
        {
            await Task.Delay(intoTheClose, TimeProvider.System, TestContext.Current.CancellationToken);
        }

        long bAsked = TimeProvider.System.GetTimestamp();
        HostReply b = await lab.AskAsync("b", "get", "css:#desc");
        HostReply aReply = await a.WaitAsync(_bound, TimeProvider.System, TestContext.Current.CancellationToken);

        // the new context of a is the last one asked for: b's get asks none
        long contextAsked = counting.LastAskedAt;
        TimeSpan closeHeld = TimeProvider.System.GetElapsedTime(closeAsked, contextAsked);

        // the close held the queue its deadline, below the default busy wait, and b asked while it held it
        Assert.InRange(closeHeld, TimeSpan.FromSeconds(2.9), TimeSpan.FromSeconds(4.9));
        Assert.True(bAsked < contextAsked, "b asked after the close gave up");

        // b answered once the close gave up, not busy
        Assert.True(b.Code is 0, b.Line);
        Assert.DoesNotContain("busy", b.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("restarted", b.Line, StringComparison.Ordinal);
        Assert.Equal(0, aReply.Code);
        Assert.StartsWith(Restarted(lab, "page", Home), aReply.Line, StringComparison.Ordinal);
        Assert.Equal(0, counting.Restarts);
    }

    [Fact]
    public async Task BrowserRestarted_ReopenFailsWhileTheSiteIsDown_TheNextGoodAnswerSaysBrowserRestartedOnceAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("a", Open, Home)).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;

        counting.Gone();
        await lab.SiteDownAsync();
        HostReply failed = await lab.AskAsync("a", "get", "css:#signed-in");
        int generationWhileDown = counting.Generation;
        await lab.SiteBackAsync();
        HostReply back = await lab.AskAsync("a", "get", "css:#signed-in");
        HostReply after = await lab.AskAsync("a", "get", "css:#signed-in");

        // the browser restarted, the page could not come back to its URL
        Assert.Equal(3, failed.Code);
        Assert.Equal("browser closed: run the command again", failed.Line);
        Assert.Equal(generation + 1, generationWhileDown);

        // the next good answer says what restarted: the browser, not the page; once
        Assert.Equal(0, back.Code);
        Assert.StartsWith(Restarted(lab, "browser", Home), back.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", back.Line, StringComparison.Ordinal);
        Assert.Equal(0, after.Code);
        Assert.DoesNotContain("restarted", after.Line, StringComparison.Ordinal);
        Assert.Equal(1, counting.Restarts);
        Assert.Equal(generation + 1, counting.Generation);
    }

    [Fact]
    public async Task SessionThatNeverHadAPage_MarkedDead_GetsNoRestartLineAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        string path = lab.Paths.StorageStatePath;
        byte[] original = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

        // the first command of n is refused before a page comes: n has a browser of generation 0, without a page
        File.Delete(path);
        HostReply refused = await lab.AskAsync("n", Open, "/");
        HostReply gone = await lab.AskAsync("n", "__page-gone");
        await File.WriteAllBytesAsync(path, original, TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        HostReply open = await lab.AskAsync("n", Open, "/");
        HostReply mark = await lab.AskAsync("n", "mark");

        Assert.NotEqual(0, refused.Code);
        Assert.Equal("page gone", gone.Line);
        Assert.Equal(0, open.Code);
        Assert.DoesNotContain("restarted", open.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(0, lab.Counting!.Restarts);
        Assert.Equal(1, lab.Counting.OpenedContexts);
    }

    [Fact]
    public async Task DeadPage_WhileTheOtherSessionsCommandIsQueued_BothAnswerAsync()
    {
        // the commands of b wait for their turn behind the reopen of the page of a
        await using LabHost lab = await LabHost.StartAsync(login: true, busyWait: _turnWait);
        _ = await TwoSessionsAsync(lab, Home);
        int generation = lab.Counting!.Generation;

        // a restarts its page while the commands of b wait in the queue of the host behind it
        await PageOfAGoneAsync(lab);
        Task<HostReply> a = Task.Run(async () => await lab.AskAsync("a", "get", "css:#signed-in"), TestContext.Current.CancellationToken);
        await Task.Delay(30, TestContext.Current.CancellationToken);
        HostReply[] replies = await Task
            .WhenAll(
                a,
                Task.Run(async () => await lab.AskAsync("b", "get", "css:#desc"), TestContext.Current.CancellationToken),
                Task.Run(async () => await lab.AskAsync("b", "net", "*api/save*"), TestContext.Current.CancellationToken))
            .WaitAsync(_bound, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(0, replies[0].Code);
        Assert.StartsWith(Restarted(lab, "page", Home), replies[0].Line, StringComparison.Ordinal);
        Assert.All(replies[1..], reply => Assert.Equal(0, reply.Code));
        Assert.All(replies[1..], reply => Assert.DoesNotContain("restarted", reply.Line, StringComparison.Ordinal));
        Assert.StartsWith("1 match", replies[2].Line, StringComparison.Ordinal);
        Assert.Equal(generation, lab.Counting.Generation);
        Assert.Equal(0, lab.Counting.Restarts);
    }
}
