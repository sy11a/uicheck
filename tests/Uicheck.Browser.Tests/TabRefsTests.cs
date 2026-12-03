using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The references of a find name elements of the tab they came from: a tab command that leaves the current tab (a switch
// to another tab, a new tab, the close of the current tab) lets them go, and a ref then answers as an unknown ref does;
// a switch to the current tab, a new tab whose open failed and the close of another tab keep them. Each test opens the
// tabs lab afresh in its own session; e1 is the Bump button of the tab it was found in.
public sealed class TabRefsTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Unknown = "unknown ref: e1 (run find or tree)";

    private readonly LabHost _lab = fixture.Lab;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // The session on a fresh tabs lab, with the ref e1 of the Bump button of the current tab.
    private async Task FoundAsync(string session)
    {
        HostReply open = await AskAsync(session, "open", FixtureServer.TabsPath);
        Assert.True(open.Code is 0, open.Line);
        await FindAsync(session);
    }

    private async Task FindAsync(string session)
    {
        HostReply find = await AskAsync(session, "find", "Bump");
        Assert.Equal(("1 match: button p\"Bump\" e1", 0), (Own(find.Line), find.Code));
    }

    // The count of the current tab, as get answers it.
    private async Task<string> CountAsync(string session)
    {
        HostReply reply = await AskAsync(session, "get", "css:#count");
        Assert.True(reply.Code is 0, reply.Line);
        return Own(reply.Line);
    }

    // A second tab of the same screen, opened by the page; the current tab stays.
    private async Task SecondAsync(string session)
    {
        HostReply act = await AskAsync(session, "act", "css:#open");
        Assert.True(act.Code is 0, act.Line);
        _ = await TabsUntilAsync(_lab, session, "2 tabs,");
    }

    // ---- the refs go ----

    // A switch to another tab: the ref of the first tab is unknown there, and in the first tab again; nothing is clicked.
    [Fact]
    public async Task Switch_ToAnotherTab_LetsTheRefsGoAsync()
    {
        const string s = "tab-refs-switch";
        await FoundAsync(s);
        await SecondAsync(s);

        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        HostReply there = await AskAsync(s, "act", "ref:e1");
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        HostReply back = await AskAsync(s, "act", "ref:e1");

        Assert.Equal((Unknown, 2), (Own(there.Line), there.Code));
        Assert.Equal((Unknown, 2), (Own(back.Line), back.Code));
        Assert.Equal("p\"0\"", await CountAsync(s));
    }

    // A new tab of the same screen: the ref of the first tab names nothing in it.
    [Fact]
    public async Task TabNew_LetsTheRefsGoAsync()
    {
        const string s = "tab-refs-new";
        await FoundAsync(s);

        HostReply opened = await AskAsync(s, "tab", "new", FixtureServer.TabsPath);
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(0, opened.Code);
        Assert.Equal((Unknown, 2), (Own(act.Line), act.Code));
        Assert.Equal("p\"0\"", await CountAsync(s));
    }

    // The ref of the current tab (a new tab of the same screen), which closes: once another tab is current, the ref is unknown and clicks nothing there.
    [Fact]
    public async Task Close_TheCurrentTab_LetsTheRefsGoAsync()
    {
        const string s = "tab-refs-close-current";
        HostReply open = await AskAsync(s, "open", FixtureServer.TabsPath);
        Assert.True(open.Code is 0, open.Line);
        HostReply opened = await AskAsync(s, "tab", "new", FixtureServer.TabsPath);
        Assert.True(opened.Code is 0, opened.Line);
        await FindAsync(s);

        HostReply close = await AskAsync(s, "tab", "close", "t2");
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(0, close.Code);
        Assert.Equal((Unknown, 2), (Own(act.Line), act.Code));
        Assert.Equal("p\"0\"", await CountAsync(s));
    }

    // ---- the refs stay ----

    // A switch to the tab that is current already keeps the refs: the ref clicks its button.
    [Fact]
    public async Task Switch_ToTheCurrentTab_KeepsTheRefsAsync()
    {
        const string s = "tab-refs-same";
        await FoundAsync(s);
        await SecondAsync(s);

        HostReply same = await AskAsync(s, "tab", "t1");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(0, same.Code);
        Assert.Equal(("clicked ref:e1", 0), (Own(act.Line), act.Code));
        Assert.Equal("p\"1\"", await CountAsync(s));
    }

    // A new tab whose open failed leaves no tab and the current one current: the refs stay.
    [Fact]
    public async Task TabNew_ThatFailed_KeepsTheRefsAsync()
    {
        const string s = "tab-refs-new-failed";
        await FoundAsync(s);

        HostReply failed = await AskAsync(s, "tab", "new", "/__drop");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.NotEqual(0, failed.Code);
        Assert.Equal(("clicked ref:e1", 0), (Own(act.Line), act.Code));
        Assert.Equal("p\"1\"", await CountAsync(s));
    }

    // The close of a tab that is not current keeps the refs of the current one.
    [Fact]
    public async Task Close_AnotherTab_KeepsTheRefsAsync()
    {
        const string s = "tab-refs-close-other";
        await FoundAsync(s);
        await SecondAsync(s);

        HostReply close = await AskAsync(s, "tab", "close", "t2");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(("closed tab t2; current t1", 0), (close.Line, close.Code));
        Assert.Equal(("clicked ref:e1", 0), (Own(act.Line), act.Code));
        Assert.Equal("p\"1\"", await CountAsync(s));
    }
}
