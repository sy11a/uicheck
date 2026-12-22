using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The refs of the finds and trees of the page stay: a mark before an act must not lose them, and a new find adds
// to them without replacing any.
public sealed class RefsAfterMarkTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", _lab.Url("/").AbsoluteUri);
        Assert.Equal(0, open.Code);
    }

    // The read of the page the form sends to, asked again until the page is there.
    private async Task<HostReply> ArrivedAsync(string session)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply reply;
        while (true)
        {
            reply = await _lab.AskAsync(session, "get", "css:#arrived");
            if (reply.Code is 0 || TimeProvider.System.GetElapsedTime(began) > TimeSpan.FromSeconds(10))
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        return reply;
    }

    [Fact]
    public async Task FindMarkGetRef_TheRefOfTheFindStillWorksAfterTheMarkAsync()
    {
        await OpenAsync("r-mark");
        _ = await _lab.AskAsync("r-mark", "set", "css:#desc", "kept ref");

        HostReply find = await _lab.AskAsync("r-mark", "find", "Description");
        HostReply mark = await _lab.AskAsync("r-mark", "mark");
        HostReply get = await _lab.AskAsync("r-mark", "get", "ref:e1");

        Assert.EndsWith(" e1", find.Line, StringComparison.Ordinal);
        Assert.StartsWith("mark ", mark.Line, StringComparison.Ordinal);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"kept ref\"", get.Line);
    }

    [Fact]
    public async Task FindMarkFind_TheNewFindAddsToTheRefsAsync()
    {
        await OpenAsync("r-add");
        _ = await _lab.AskAsync("r-add", "set", "css:#desc", "first ref");

        HostReply first = await _lab.AskAsync("r-add", "find", "Description");
        _ = await _lab.AskAsync("r-add", "mark");
        HostReply second = await _lab.AskAsync("r-add", "find", "Vendor ID");
        HostReply kept = await _lab.AskAsync("r-add", "get", "ref:e1");
        HostReply added = await _lab.AskAsync("r-add", "get", "ref:e2");

        Assert.EndsWith(" e1", first.Line, StringComparison.Ordinal);
        Assert.EndsWith(" e2", second.Line, StringComparison.Ordinal);
        Assert.Equal(("p\"first ref\"", 0), (kept.Line, kept.Code));
        Assert.Equal(("p\"V-00871\"", 0), (added.Line, added.Code));
    }

    // An element listed again, by another find or after a tree, keeps the ref of its first listing.
    [Fact]
    public async Task FindAgain_TheElementKeepsItsFirstRefAsync()
    {
        await OpenAsync("r-again");
        _ = await _lab.AskAsync("r-again", "set", "css:#desc", "same element");

        HostReply first = await _lab.AskAsync("r-again", "find", "Description");
        HostReply other = await _lab.AskAsync("r-again", "find", "Vendor ID");
        HostReply tree = await _lab.AskAsync("r-again", "tree", "css:body");
        HostReply again = await _lab.AskAsync("r-again", "find", "Description");
        HostReply get = await _lab.AskAsync("r-again", "get", "ref:e1");

        Assert.EndsWith(" e1", first.Line, StringComparison.Ordinal);
        Assert.EndsWith(" e2", other.Line, StringComparison.Ordinal);
        Assert.Equal(0, tree.Code);
        Assert.Equal((first.Line, 0), (again.Line, again.Code));
        Assert.Equal(("p\"same element\"", 0), (get.Line, get.Code));
    }

    [Fact]
    public async Task Ref_NeverGiven_IsUnknownAsync()
    {
        await OpenAsync("r-never");
        _ = await _lab.AskAsync("r-never", "find", "Description");

        HostReply reply = await _lab.AskAsync("r-never", "get", "ref:e9");

        Assert.Equal(("unknown ref: e9 (run find or tree)", 2), (reply.Line, reply.Code));
    }

    // An open loads a new document: the refs of the old one go, and the numbers do not start over.
    [Fact]
    public async Task Open_DropsTheRefs_AndANewFindTakesTheNextNumberAsync()
    {
        await OpenAsync("r-open");
        _ = await _lab.AskAsync("r-open", "find", "Description");

        await OpenAsync("r-open");
        HostReply stale = await _lab.AskAsync("r-open", "get", "ref:e1");
        HostReply find = await _lab.AskAsync("r-open", "find", "Description");
        HostReply fresh = await _lab.AskAsync("r-open", "get", "ref:e2");

        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (stale.Line, stale.Code));
        Assert.EndsWith(" e2", find.Line, StringComparison.Ordinal);
        Assert.Equal(0, fresh.Code);
    }

    // A navigation the page makes itself (a submitted form) drops the refs as an open does.
    [Fact]
    public async Task NavigationByThePage_DropsTheRefsAsync()
    {
        HostReply open = await _lab.AskAsync("r-page", "open", _lab.Url(FixtureServer.KeysPath).AbsoluteUri);
        Assert.Equal(0, open.Code);
        _ = await _lab.AskAsync("r-page", "find", "Search text");

        HostReply submit = await _lab.AskAsync("r-page", "act", "css:#submit");
        HostReply arrived = await ArrivedAsync("r-page");
        HostReply stale = await _lab.AskAsync("r-page", "get", "ref:e1");

        Assert.Equal(0, submit.Code);
        Assert.Equal(("p\"sent\"", 0), (arrived.Line, arrived.Code));
        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (stale.Line, stale.Code));
    }
}
