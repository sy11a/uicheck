using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A clear whose fresh page did not come back where the old one was (the site is down): the next command that reads the
// page says so in front of its answer, once, with the origin and the path the restart line shows (cache with no
// arguments reads the page). A command that does not read the page neither says it nor clears it; any open (a failed
// one included), a successful clear, a restart that brings the page back, or a page that reached the URL by itself
// clears it.
public sealed class NotReopenedTests
{
    private const string Open = "open";
    private const string Home = "/__login/home";
    private const string Said = "page not reopened";

    private static string Origin(LabHost lab) => lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);

    private static string Prefix(LabHost lab) => Said + ": " + Origin(lab) + Home + "; ";

    private static int Count(string line) =>
        (line.Length - line.Replace(Said, string.Empty, StringComparison.Ordinal).Length) / Said.Length;

    // h on the page of the login; the site goes away and the clear of h does not bring its fresh page back. The site
    // stays down.
    private static async Task MissedClearAsync(LabHost lab)
    {
        Assert.Equal(0, (await lab.AskAsync("h", Open, Home)).Code);
        await lab.SiteDownAsync();
        HostReply clear = await lab.AskAsync("h", "cache", "clear");
        Assert.NotEqual(0, clear.Code);
        Assert.DoesNotContain(Said, clear.Line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get", "css:#desc")]
    [InlineData("find", "Description")]
    [InlineData("tree", "css:#desc")]
    [InlineData("net", "*api/save*")]
    [InlineData("errors")]
    [InlineData("shot", "css:#desc")]
    public async Task MissedClear_TheNextCommandThatReadsThePageSaysItOnce_MarkNeitherSaysNorClearsItAsync(params string[] command)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);
        await lab.SiteBackAsync();

        HostReply mark = await lab.AskAsync("h", "mark");
        HostReply first = await lab.AskAsync("h", command);
        HostReply second = await lab.AskAsync("h", command);

        // the clear took the mark 1
        Assert.Equal("mark 2", mark.Line);
        Assert.StartsWith(Prefix(lab), first.Line, StringComparison.Ordinal);
        Assert.Equal(1, Count(first.Line));
        Assert.DoesNotContain(Said, second.Line, StringComparison.Ordinal);
    }

    // cache with no arguments reads the page (its build): it says the mark once, and the next read says nothing
    [Fact]
    public async Task MissedClear_CacheWithoutArgumentsSaysItOnceAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);
        await lab.SiteBackAsync();

        HostReply cache = await lab.AskAsync("h", "cache");
        HostReply read = await lab.AskAsync("h", "get", "css:#desc");

        Assert.StartsWith(Prefix(lab), cache.Line, StringComparison.Ordinal);
        Assert.Equal(1, Count(cache.Line));
        Assert.DoesNotContain(Said, read.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissedClear_AFailedOpenClearsIt_TheNextReadSaysNothingAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);

        // the site is still down: the open fails, and its own answer tells where the page is
        HostReply failed = await lab.AskAsync("h", Open, "/");
        await lab.SiteBackAsync();
        HostReply read = await lab.AskAsync("h", "get", "css:#desc");

        Assert.Equal("site unavailable: " + Origin(lab), failed.Line);
        Assert.DoesNotContain(Said, read.Line, StringComparison.Ordinal);
    }

    // A fixed defect: after a navigation that failed while the site was down, Chromium committed its error page
    // a moment later and interrupted the next open ("command failed: open").
    [Fact]
    public async Task PlainOpen_FailedWhileTheSiteWasDown_TheOpenOfTheRootOnceItIsBackAnswersOpenedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("h", Open, Home)).Code);
        await lab.SiteDownAsync();

        HostReply failed = await lab.AskAsync("h", Open, "/");
        await lab.SiteBackAsync();
        HostReply open = await lab.AskAsync("h", Open, "/");
        HostReply read = await lab.AskAsync("h", "get", "css:#desc");

        Assert.Equal("site unavailable: " + Origin(lab), failed.Line);
        Assert.True(open.Code is 0, open.Line);
        Assert.StartsWith("opened " + Origin(lab) + "/", open.Line, StringComparison.Ordinal);
        Assert.Equal(0, read.Code);
    }

    [Fact]
    public async Task MissedClear_AFailedOpen_TheOpenOfTheRootOnceTheSiteIsBackAnswersOpenedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);

        HostReply failed = await lab.AskAsync("h", Open, "/");
        await lab.SiteBackAsync();
        HostReply open = await lab.AskAsync("h", Open, "/");
        HostReply read = await lab.AskAsync("h", "get", "css:#desc");

        Assert.Equal("site unavailable: " + Origin(lab), failed.Line);
        Assert.True(open.Code is 0, open.Line);
        Assert.StartsWith("opened " + Origin(lab) + "/", open.Line, StringComparison.Ordinal);
        Assert.Equal(0, read.Code);
        Assert.DoesNotContain(Said, read.Line, StringComparison.Ordinal);
    }

    // A navigation the browser aborts (a 204: net::ERR_ABORTED) commits no error page, so the open does not wait the 2 s
    // for one. Three such opens take at least 6 s with the wait; without it each takes a fraction of a second.
    [Fact]
    public async Task Open_ANavigationTheBrowserAborts_DoesNotWaitForAnErrorPageAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("h", Open, "/")).Code);

        long start = TimeProvider.System.GetTimestamp();
        HostReply[] aborted =
        [
            await lab.AskAsync("h", Open, "/__no-content"),
            await lab.AskAsync("h", Open, "/__no-content"),
            await lab.AskAsync("h", Open, "/__no-content"),
        ];
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);

        Assert.All(aborted, reply => Assert.Equal("open aborted: net::ERR_ABORTED; page at " + Origin(lab) + "/", reply.Line));
        Assert.True(took < TimeSpan.FromSeconds(6), took.ToString());
    }

    // Not covered here: a page that reaches the missed URL by itself (a late load). The fixture cannot hold a response
    // past the 30 s of the reload, the error page of the headless browser has no reload button to click, and the members
    // of Playwright that would navigate the page are banned in this tier.

    [Fact]
    public async Task MissedClear_ASuccessfulOpenClearsItAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);
        await lab.SiteBackAsync();

        // the open from the error page the missed reload left (the fixed defect made it "command failed: open")
        HostReply open = await lab.AskAsync("h", Open, Home);
        HostReply after = await lab.AskAsync("h", "get", "css:#signed-in");

        Assert.True(open.Code is 0, open.Line);
        Assert.DoesNotContain(Said, open.Line, StringComparison.Ordinal);
        Assert.Equal(0, after.Code);
        Assert.Contains("signed in", after.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(Said, after.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissedClear_ASuccessfulClearClearsItAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);
        await lab.SiteBackAsync();

        HostReply clear = await lab.AskAsync("h", "cache", "clear");
        HostReply after = await lab.AskAsync("h", "get", "css:#signed-in");

        Assert.Equal("cache cleared origin=" + Origin(lab) + " context=new", clear.Line);
        Assert.Equal(0, after.Code);
        Assert.Contains("signed in", after.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(Said, after.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissedClear_ARestartThatBringsThePageBackClearsItAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await MissedClearAsync(lab);
        await lab.SiteBackAsync();

        Assert.Equal("page gone", (await lab.AskAsync("h", "__page-gone")).Line);
        HostReply restarted = await lab.AskAsync("h", "get", "css:#signed-in");
        HostReply after = await lab.AskAsync("h", "get", "css:#signed-in");

        // the restart line alone, on the URL the clear meant to go back to
        Assert.Equal(0, restarted.Code);
        Assert.StartsWith("page restarted: reopened " + Origin(lab) + Home + ", marks lost; ", restarted.Line, StringComparison.Ordinal);
        Assert.Contains("signed in", restarted.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(Said, restarted.Line, StringComparison.Ordinal);
        Assert.Equal(0, after.Code);
        Assert.DoesNotContain(Said, after.Line, StringComparison.Ordinal);
    }
}
