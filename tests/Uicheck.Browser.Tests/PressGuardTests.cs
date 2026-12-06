using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A press that comes back without an answer once its key was sent may leave its key or a modifier down in the browser:
// the page of the session is marked dead, so the next command runs on a fresh page and says so, and no later key carries
// the modifier or comes as a repeat. A press that ends before its key leaves the page as it is. And a page that changes
// what the description of the focus reads gets the fixed word "element", never its text. A lab of its own: the keyboard
// lab hangs its page.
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

    // Fails without the guard on a plain key: a plain n hangs the page past the press timeout too, and the browser may
    // still hold its key down, so the next command reopens the lab on a new page (its key log starts at zero), and a later
    // n arrives as a fresh key, not as a repeat (on #calm, where no key hangs the page).
    [Fact]
    public async Task Press_APlainKeyThatTimesOut_RestartsThePage_AndTheKeyComesAgainFreshAsync()
    {
        const string s = "guard-plain";
        await OpenAsync(s, FixtureServer.KeysPath);

        HostReply press = await AskAsync(s, "press", "n");
        HostReply count = await AskAsync(s, "get", "css:#count");
        HostReply again = await AskAsync(s, "press", "n", "css:#calm");
        HostReply calm = await AskAsync(s, "get", "css:#calm-log");
        HostReply after = await AskAsync(s, "get", "css:#count");

        Assert.Equal(("timeout: press", 4), (press.Line, press.Code));
        string origin = _lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);
        Assert.Equal(("page restarted: reopened " + origin + FixtureServer.KeysPath + ", marks lost; p\"0\"", 0), (count.Line, count.Code));
        Assert.Equal(("pressed n on css:#calm", 0), (again.Line, again.Code));
        Assert.Equal(("p\"key=n repeat=0\"", 0), (calm.Line, calm.Code));
        Assert.Equal(("p\"1\"", 0), (after.Line, after.Code));
    }

    // A press that ends before its key is sent leaves the page as it is, a chord too: an address that misses, a key the
    // grammar refuses and an element that cannot take the focus. The next command reads the same page (no restart
    // prefix), and no key reached it. The words of a row are split at '|'.
    [Theory]
    [InlineData("Control+x|css:#nope", "not found: css:#nope", 1)]
    [InlineData("ctrl+x|css:#name", "bad key: \"ctrl+x\"", 2)]
    [InlineData("Control+x|css:#inert", "no focus: css:#inert", 1)]
    [InlineData("n|css:#inert", "no focus: css:#inert", 1)]
    public async Task Press_ThatEndsBeforeItsKey_LeavesThePageAsync(string words, string answer, int code)
    {
        const string s = "guard-before";
        await OpenAsync(s, FixtureServer.KeysPath);

        HostReply press = await AskAsync(s, ["press", .. words.Split('|')]);
        HostReply count = await AskAsync(s, "get", "css:#count");

        Assert.Equal((answer, code), (press.Line, press.Code));
        Assert.Equal(("p\"0\"", 0), (count.Line, count.Code));
    }

    // Fails when the guard restarts the page on any press without an answer, or counts the key as sent before the focus:
    // the focus of #slowfocus holds the main thread 12 s, so the focus step runs out of the 10 s of the press before
    // any key is sent. The press answers the timeout, and the next command reads the same page (no restart prefix, the
    // key log still at zero). The hang is a fixed 12 s from the moment the renderer runs the focus, while the press
    // counts its 10 s from the moment the host sends the call, so how long the page stays busy after the timeout
    // depends on how late the renderer starts: about 2 s on an idle machine, more on a loaded one. A read of the busy
    // page answers its own timeout and leaves the page as it is, so the count is read again while it answers
    // "timeout: get", a bounded number of times; the first other answer must be the count of the same page.
    [Fact]
    public async Task Press_WhoseFocusTimesOutBeforeItsKey_LeavesThePageAsync()
    {
        const string s = "guard-slowfocus";
        await OpenAsync(s, FixtureServer.KeysPath);

        HostReply press = await AskAsync(s, "press", "n", "css:#slowfocus");

        // Each read waits 5 s for its element: six of them give the page about 30 s after the timeout, more than twice
        // the whole 12 s hang. A read is no action on the page: it is polled until it answers other than its timeout.
        HostReply count = await AskAsync(s, "get", "css:#count");
        for (int read = 1; read < 6; read++)
        {
            if (count is not { Code: 4, Line: "timeout: get" })
            {
                break;
            }

            count = await AskAsync(s, "get", "css:#count");
        }

        HostReply last = await AskAsync(s, "get", "css:#last");

        Assert.Equal(("timeout: press", 4), (press.Line, press.Code));
        Assert.Equal(("p\"0\"", 0), (count.Line, count.Code));
        Assert.Equal(("p\"none\"", 0), (last.Line, last.Code));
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
