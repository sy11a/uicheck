using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #138: a selector the browser refuses to parse is the address of the agent, exit 2 "bad selector: <addr>",
// never exit 3 (the site, the login or the browser) and never a failure that asks the driver. A css: list takes one
// prefix for the whole list; a prefix per item gets a hint.
public sealed class SelectorErrorTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Hint = " (one css: prefix for the whole selector list)";

    private readonly LabHost _lab = fixture.Lab;

    private async Task<string> OpenAsync(string session)
    {
        HostReply reply = await _lab.AskAsync(session, "open", "/");
        Assert.Equal(0, reply.Code);
        return session;
    }

    private static string[] Command(string command, string address) =>
        command is "set" ? [command, address, "x"] : [command, address];

    // The case of the issue: the toolbar of the lab page by a list with one prefix.
    [Theory]
    [InlineData("tree")]
    [InlineData("get")]
    public async Task CssList_OnePrefixForTheWholeList_WorksAsync(string command)
    {
        string s = await OpenAsync("list-one-" + command);

        HostReply reply = await _lab.AskAsync(s, command, "css:.toolbar, [role=toolbar]");

        Assert.Equal(0, reply.Code);
        Assert.DoesNotContain("bad selector", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CssList_OnePrefix_GetReadsTheFirstOfTheListAsync()
    {
        string s = await OpenAsync("list-one-get");

        HostReply reply = await _lab.AskAsync(s, "get", "css:#status, #desc");

        Assert.Equal(0, reply.Code);
        Assert.EndsWith("(1 of 2)", reply.Line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tree", "css:.toolbar, css:[role=toolbar]")]
    [InlineData("get", "css:#desc, css:#status")]
    [InlineData("act", "css:#btn-save, css:#btn-cancel")]
    [InlineData("set", "css:#desc, css:#f4")]
    public async Task CssList_APrefixPerItem_IsBadSelectorExit2WithTheHintAsync(string command, string address)
    {
        string s = await OpenAsync("list-two-" + command);
        int checks = _lab.Counting!.DriverChecks;

        HostReply reply = await _lab.AskAsync(s, Command(command, address));

        Assert.Equal(2, reply.Code);
        Assert.Equal("bad selector: " + address + Hint, reply.Line);
        Assert.Equal(checks, _lab.Counting.DriverChecks);
    }

    [Theory]
    [InlineData("tree", "css:div[")]
    [InlineData("tree", "css:)")]
    [InlineData("get", "css:div[")]
    [InlineData("get", "css:)")]
    [InlineData("act", "css:div[")]
    [InlineData("act", "css:)")]
    [InlineData("set", "css:div[")]
    [InlineData("set", "css:)")]
    public async Task MalformedSelector_IsBadSelectorExit2_NoHint_NoDriverCheck_ThePageStaysAsync(string command, string address)
    {
        string s = await OpenAsync("bad-" + command + "-" + (address.Length > 5 ? "bracket" : "paren"));
        int checks = _lab.Counting!.DriverChecks;
        int contexts = _lab.Counting.OpenedContexts;

        HostReply reply = await _lab.AskAsync(s, Command(command, address));
        HostReply next = await _lab.AskAsync(s, "get", "css:#status");

        Assert.Equal(2, reply.Code);
        Assert.Equal("bad selector: " + address, reply.Line);
        Assert.DoesNotContain("Playwright", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("parsing", reply.Line, StringComparison.Ordinal);
        Assert.Equal(checks, _lab.Counting.DriverChecks);
        Assert.Equal(0, next.Code);
        Assert.Equal("p\"Open\"", next.Line);
        Assert.Equal(contexts, _lab.Counting.OpenedContexts);
    }

    // find takes a text, not a selector: a text that looks like a broken selector is never exit 3.
    [Theory]
    [InlineData("css:div[")]
    [InlineData("css:)")]
    [InlineData("css:.toolbar, css:[role=toolbar]")]
    public async Task Find_ATextLikeABrokenSelector_IsNeverExit3Async(string text)
    {
        string s = await OpenAsync("bad-find");
        int checks = _lab.Counting!.DriverChecks;

        HostReply reply = await _lab.AskAsync(s, "find", text);

        Assert.NotEqual(3, reply.Code);
        Assert.Equal(checks, _lab.Counting.DriverChecks);
    }

    // A dead driver is not asked about a refused selector: the answer is exit 2, no check, no restart.
    [Theory]
    [InlineData("tree", "css:div[")]
    [InlineData("get", "css:.toolbar, css:[role=toolbar]")]
    [InlineData("act", "css:)")]
    public async Task BadSelector_WithADeadDriver_IsNotCountedAsADeadDriverAsync(string command, string address)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        Assert.Equal(0, (await lab.AskAsync("d", "open", "/")).Code);
        CountingBrowser counting = lab.Counting!;
        int generation = counting.Generation;
        counting.DriverDead(dead: true);

        HostReply reply = await lab.AskAsync("d", Command(command, address));
        counting.DriverDead(dead: false);
        HostReply next = await lab.AskAsync("d", "get", "css:#status");

        Assert.Equal(2, reply.Code);
        Assert.StartsWith("bad selector: " + address, reply.Line, StringComparison.Ordinal);
        Assert.Equal(0, counting.DriverChecks);
        Assert.Equal(0, counting.Restarts);
        Assert.Equal(generation, counting.Generation);
        Assert.Equal(0, next.Code);
        Assert.DoesNotContain("restarted", next.Line, StringComparison.Ordinal);
    }
}
