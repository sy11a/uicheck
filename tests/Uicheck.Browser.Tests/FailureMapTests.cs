using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Fix #33: the words of a failure never say that the page is closed or that the site is not there. The state of the
// browser of the session says it is closed, and only the go-to of an open says that the site is not there. A failure
// whose text holds "closed" or "net::ERR_" is a plain failure of the command: the page of the session stays, and the
// driver is asked once whether it still answers. The failures come from the test command __throw of the lab, a command
// of the browser like any other, and from a script of the page itself (/__trap of the fixture).
public sealed class FailureMapTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task<string> OpenAsync(string session)
    {
        HostReply reply = await _lab.AskAsync(session, "open", "/");
        Assert.Equal(0, reply.Code);
        return session;
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("net-error")]
    public async Task Failure_NotOfPlaywrightWithTheWordsOfAClosedPageOrANavigation_IsACommandFailureAndThePageStaysAsync(string kind)
    {
        string s = await OpenAsync("not-playwright-" + kind);
        int contexts = _lab.Counting!.OpenedContexts;
        int checks = _lab.Counting.DriverChecks;

        HostReply failed = await _lab.AskAsync(s, "__throw", kind);
        HostReply next = await _lab.AskAsync(s, "get", "css:#desc");

        Assert.Equal(3, failed.Code);
        Assert.Equal("command failed: __throw", failed.Line);
        // the failure explained nothing: the driver was asked once, and it answered
        Assert.Equal(checks + 1, _lab.Counting.DriverChecks);
        // the page was not marked dead: the next command runs on it, no restart, no new context
        Assert.Equal(0, next.Code);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
        Assert.Equal(contexts, _lab.Counting.OpenedContexts);
    }

    // A failure of Playwright whose text the page wrote: on /__trap the tag of the element is read by a getter of the
    // page that throws an Error with these words, so the evaluate of get fails with them. The words never decide: the
    // page stays, the browser is not restarted, and the site is not called unavailable.
    [Theory]
    [InlineData("closed")]
    [InlineData("target")]
    [InlineData("crashed")]
    [InlineData("neterr")]
    public async Task Failure_OfAPageScriptWithTheWordsOfAClosedPageOrANavigation_IsACommandFailureAndThePageStaysAsync(string id)
    {
        string s = "trap-" + id;
        HostReply open = await _lab.AskAsync(s, "open", "/__trap");
        Assert.Equal(0, open.Code);
        int contexts = _lab.Counting!.OpenedContexts;
        int checks = _lab.Counting.DriverChecks;

        HostReply failed = await _lab.AskAsync(s, "get", "css:#" + id);
        HostReply next = await _lab.AskAsync(s, "get", "css:#plain");

        Assert.Equal(3, failed.Code);
        Assert.Equal("command failed: get", failed.Line);
        // the failure explained nothing: the driver was asked once, and it answered
        Assert.Equal(checks + 1, _lab.Counting.DriverChecks);
        // the page was not marked dead: the next command runs on it, no restart, no new context
        Assert.Equal(0, next.Code);
        Assert.Contains("plain", next.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
        Assert.Equal(contexts, _lab.Counting.OpenedContexts);
    }

    // The other side: the open of a site that is not there is a navigation failure at the go-to itself.
    [Fact]
    public async Task Open_OfASiteThatIsNotThere_AnswersSiteUnavailableWithItsOriginAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        string origin = lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);
        Assert.Equal(0, (await lab.AskAsync("down", "open", "/")).Code);
        await lab.SiteDownAsync();

        // a page the browser never had (no-store): the shell of / may come from its cache
        HostReply down = await lab.AskAsync("down", "open", "/__netpage");
        // the lab disposes its site once: it comes back before the end
        await lab.SiteBackAsync();

        Assert.True(down.Code is 3, down.Line);
        Assert.Equal("site unavailable: " + origin, down.Line);
    }
}
