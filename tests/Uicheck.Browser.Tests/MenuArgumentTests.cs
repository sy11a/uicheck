using Uicheck.Core.Host;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// menu without a page of the session: the words are checked before the browser comes up, and a path with no tab to walk
// answers as every command of the page does.
public sealed class MenuArgumentTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    // A path is one non-empty argument: none, an empty one, a blank one, and an unquoted path the shell split into words
    // are the usage answer, exit 2. The words of a row are split at '|'; "-" stands for no word at all, "<empty>" for an
    // empty one.
    [Theory]
    [InlineData("-")]
    [InlineData("<empty>")]
    [InlineData("   ")]
    [InlineData("File|>|Open")]
    [InlineData("File >|Open")]
    public async Task Menu_BadWords_AreRefusedBeforeThePageAsync(string words)
    {
        string[] args = words is "-"
            ? []
            : [.. words.Split('|').Select(word => word is "<empty>" ? string.Empty : word)];

        HostReply reply = await AskAsync(_lab, "menu-nopage", ["menu", .. args]);

        Assert.Equal(("menu needs a path", 2), (reply.Line, reply.Code));
    }

    // A path in a session that never opened a page: the host starts on an empty page, which shows no item, so the walk
    // stops at its first segment with none, exit 1 (the closed-browser answer, exit 3, is the answer of a browser that
    // went away; the usage check comes first in both).
    [Fact]
    public async Task Menu_InASessionThatNeverOpenedAPage_StopsAtTheFirstSegmentWithNoneAsync()
    {
        HostReply reply = await AskAsync(_lab, "menu-notab", "menu", "a > b");

        Assert.Equal(("menu stopped at \"a\" (0 of 2), items: none", 1), (Own(reply.Line), reply.Code));
    }
}
