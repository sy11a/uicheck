using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A press that holds a modifier and comes back without an answer may leave the modifier down in the browser: the page
// of the session is marked dead, so the next command runs on a fresh page and says so, and no later key carries the
// modifier. A press of a plain key that fails leaves the page as it is. And a page that changes what the description
// of the focus reads gets the fixed word "element", never its text. A lab of its own: the keyboard lab hangs its page.
public sealed class PressGuardTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // The longest one command of these tests may take: a stuck host fails the test well within a minute.
    private static readonly TimeSpan _commandBound = TimeSpan.FromSeconds(40);

    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(_commandBound, TimeProvider.System, Ct);
        return reply;
    }

    private async Task OpenAsync(string session, string path)
    {
        HostReply open = await AskAsync(session, "open", path);
        Assert.True(open.Code is 0, open.Line);
    }

    // The press did not come back: a timeout (exit 4) or a page that closed under it (exit 3).
    private static void AssertNoAnswer(HostReply press)
    {
        Assert.True(press.Code is 4 or 3, press.Line);
        Assert.True(press.Code is 3 || press.Line is "timeout: press", press.Line);
    }

    // Fails without the guard: Control+b hangs the page past the press timeout, and with the page left as it was the
    // next command reads the same hung page (no "page restarted" prefix; it waits on the page until it times out or the
    // hang ends) instead of a fresh page. With the guard the next command reopens the lab on a new page, whose key log
    // starts at zero, and a later key arrives with no modifier flag.
    [Fact]
    public async Task Press_AChordThatTimesOut_RestartsThePage_AndNoLaterKeyHoldsTheModifierAsync()
    {
        const string s = "guard-chord";
        await OpenAsync(s, FixtureServer.KeysPath);

        HostReply press = await AskAsync(s, "press", "Control+b");
        HostReply count = await AskAsync(s, "get", "css:#count");
        HostReply key = await AskAsync(s, "press", "x", "css:#name");
        HostReply last = await AskAsync(s, "get", "css:#last");

        AssertNoAnswer(press);
        string origin = _lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);
        Assert.Equal(("page restarted: reopened " + origin + FixtureServer.KeysPath + ", marks lost; p\"0\"", 0), (count.Line, count.Code));
        Assert.Equal(("pressed x on css:#name", 0), (key.Line, key.Code));
        Assert.Equal(("p\"key=x ctrl=0 shift=0 alt=0 meta=0 target=name\"", 0), (last.Line, last.Code));
    }

    // A plain n hangs the page past the press timeout too, but it holds no modifier: the page stays, and the next
    // command reads it (the key log saw the n) once the hang is over, without the restart prefix.
    [Fact]
    public async Task Press_APlainKeyThatTimesOut_LeavesThePageAsync()
    {
        const string s = "guard-plain";
        await OpenAsync(s, FixtureServer.KeysPath);

        HostReply press = await AskAsync(s, "press", "n");
        HostReply count = await AskAsync(s, "get", "css:#count");
        HostReply last = await AskAsync(s, "get", "css:#last");

        AssertNoAnswer(press);
        Assert.Equal(("p\"1\"", 0), (count.Line, count.Code));
        Assert.Equal(("p\"key=n ctrl=0 shift=0 alt=0 meta=0 target=name\"", 0), (last.Line, last.Code));
    }

    // Fails without the bound on the description: the page makes the describe script return more than it can make (its
    // slice(0, 100) adds 300 characters), and the answer names the focus with the fixed word "element", unquoted; the
    // key still reaches the field.
    [Fact]
    public async Task Press_WithoutAnAddress_ADescriptionLongerThanTheScriptMakes_IsTheWordElementAsync()
    {
        const string s = "guard-odd";
        await OpenAsync(s, FixtureServer.KeysOddPath);

        HostReply press = await AskAsync(s, "press", "a");
        HostReply name = await AskAsync(s, "get", "css:#name");

        Assert.Equal(("pressed a on focused element", 0), (press.Line, press.Code));
        Assert.Equal(("p\"a\"", 0), (name.Line, name.Code));
    }
}
