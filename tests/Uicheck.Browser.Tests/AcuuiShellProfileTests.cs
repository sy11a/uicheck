using Uicheck.Core.Host;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// A profile with openShell: true asks for the shell on every open without the flag, and cache expect resolves its target
// to the same URL the open opened. A target that is no URL of the shell keeps its page.
public sealed class AcuuiShellProfileTests(ShellMainProfileLab fixture) : IClassFixture<ShellMainProfileLab>
{
    private const string Note = " (in frame main)";

    private const string Typed = "Main?ScreenId=SO301000";

    private const string FreshVerdict =
        "^build=p\"(?<build>[0-9a-f]{8})\" page=p\"\\k<build>\" stale=no from_cache=\\S+ transfer=\\d+ delivery=\\S+";

    private readonly LabHost _lab = fixture.Lab;

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    [Fact]
    public async Task Open_OnAProfileThatAsksForTheShell_OpensTheShellWithoutTheFlagAsync()
    {
        const string s = "profile-open";

        HostReply open = await AskAsync(_lab, s, "open", Typed);
        HostReply rows = await AskAsync(_lab, s, "get", "Details");

        Assert.Equal(0, open.Code);
        Assert.Matches("^opened Main build=p\"[0-9a-f]{8}\"; opened the shell, screen in frame main$", open.Line);
        Assert.Equal(("25 rows" + Note, 0), Reply(rows));
    }

    // cache expect of the same target on the page the open opened is the verdict of the screen in its frame, not a page left.
    [Fact]
    public async Task CacheExpect_OnAProfileThatAsksForTheShell_ResolvesTheUrlTheShellOpenOpenedAsync()
    {
        const string s = "profile-expect";
        Assert.Equal(0, (await AskAsync(_lab, s, "open", Typed)).Code);

        HostReply expect = await AskAsync(_lab, s, "cache", "expect", Typed);

        Assert.Equal(0, expect.Code);
        Assert.Matches(FreshVerdict + " \\(in frame main\\)$", expect.Line);
    }

    // The key changes the URL of a shell target alone: a bare screen id still opens the screen page, with no frame taken.
    [Fact]
    public async Task Open_OfABareScreenIdOnAProfileThatAsksForTheShell_StillOpensTheScreenPageAsync()
    {
        const string s = "profile-bare";

        HostReply open = await AskAsync(_lab, s, "open", "SO301000");
        HostReply rows = await AskAsync(_lab, s, "get", "Details");

        Assert.Matches("^opened SO301000 build=p\"[0-9a-f]{8}\"$", open.Line);
        Assert.Equal(("25 rows", 0), Reply(rows));
    }
}
