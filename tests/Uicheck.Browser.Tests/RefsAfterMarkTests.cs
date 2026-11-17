using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #141: the refs come from the last find (or tree); a mark before an act must not lose them, and a new find
// still replaces them.
public sealed class RefsAfterMarkTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", _lab.Url("/").AbsoluteUri);
        Assert.Equal(0, open.Code);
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
    public async Task FindMarkFind_TheNewFindReplacesTheRefsAsync()
    {
        await OpenAsync("r-replace");

        HostReply first = await _lab.AskAsync("r-replace", "find", "Description");
        _ = await _lab.AskAsync("r-replace", "mark");
        HostReply second = await _lab.AskAsync("r-replace", "find", "Vendor ID");
        HostReply stale = await _lab.AskAsync("r-replace", "get", "ref:e1");
        HostReply fresh = await _lab.AskAsync("r-replace", "get", "ref:e2");

        Assert.EndsWith(" e1", first.Line, StringComparison.Ordinal);
        Assert.EndsWith(" e2", second.Line, StringComparison.Ordinal);
        Assert.Equal(2, stale.Code);
        Assert.Equal("unknown ref: e1 (run find or tree)", stale.Line);
        Assert.Equal(0, fresh.Code);
        Assert.Equal("p\"V-00871\"", fresh.Line);
    }
}
