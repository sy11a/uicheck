using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The current frame of a tab against the frames lab of the fixture, each test in a session of its own. frame #<id>
// makes the frame of that frame element current and names its URL; the addresses of get, set, act, press, tree, shot
// and find then resolve in it, and nothing of the top page is read in its place (the top page and every document of a
// frame hold #who, #count, #last, #name and #box of their own). frame top goes back. A frame that went answers
// "frame gone", one on another origin "frame cross-origin". A new document the site loads keeps the frame current (it
// answers "frame gone" until frame top or frame <name>); an open starts the tab at its top.
// Without the frames, the host knows no frame or frames command, and every read answers from the top page.
public sealed partial class FrameFlowTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Refused = "frame takes top, #<id> or a frame name";

    private readonly LabHost _lab = fixture.Lab;

    private string Top => Origin(_lab) + FixtureServer.FramesPath;

    // The other origin of the lab as an answer shows it: the same server under the name localhost, quoted.
    private string Far => "p\"http://localhost:" + _lab.Fixture.BaseAddress.Port.ToString(CultureInfo.InvariantCulture) + "\"";

    [GeneratedRegex(@"^\S+\.png (?<w>\d+)x(?<h>\d+) tokens=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    private string Doc(string name) => Origin(_lab) + FixtureServer.FramesDocPath + name;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // The session on a fresh page of the lab whose #who shows the text given.
    private async Task OpenAsync(string session, string path, string who)
    {
        HostReply open = await AskAsync(session, "open", path);
        Assert.True(open.Code is 0, open.Line);
        Assert.Equal("p\"" + who + "\"", await ReadAsync(session, "who"));
    }

    // The text of an element of the current frame, as get answers it.
    private async Task<string> ReadAsync(string session, string id)
    {
        HostReply reply = await AskAsync(session, "get", "css:#" + id);
        Assert.True(reply.Code is 0, reply.Line);
        return Own(reply.Line);
    }

    // A switch that answers exit 0 with the line given.
    private async Task SwitchAsync(string session, string name, string line)
    {
        HostReply frame = await AskAsync(session, "frame", name);
        Assert.Equal((line, 0), (frame.Line, frame.Code));
    }

    // Asks for the list of the frames until it holds the text given (whole: until it is that text); the test fails when
    // it does not in time.
    private async Task<string> FramesUntilAsync(string session, string text, bool whole = false)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply frames;
        while (true)
        {
            frames = await AskAsync(session, "frames");
            if (Holds(frames.Line, text, whole) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.True(frames.Code is 0 && Holds(frames.Line, text, whole), frames.Line);
        return frames.Line;
    }

    private static bool Holds(string line, string text, bool whole) =>
        whole ? string.Equals(line, text, StringComparison.Ordinal) : line.Contains(text, StringComparison.Ordinal);

    // ---- the switch ----

    // frame #x names the frame and its URL; the reads after it are the frame's; frame top goes back to the page.
    [Fact]
    public async Task Frame_AnId_SwitchesIntoItsFrame_AndTopGoesBackAsync()
    {
        const string s = "frames-id";
        await OpenAsync(s, FixtureServer.FramesPath, "top");

        HostReply into = await AskAsync(s, "frame", "#x");
        string inside = await ReadAsync(s, "who");
        HostReply back = await AskAsync(s, "frame", "top");
        string outside = await ReadAsync(s, "who");

        Assert.Equal(("frame #x " + Doc("x"), 0), (into.Line, into.Code));
        Assert.Equal("p\"doc x\"", inside);
        Assert.Equal(("frame top " + Top, 0), (back.Line, back.Code));
        Assert.Equal("p\"top\"", outside);
    }

    // The usage line, exit 2, before any page: no words, two words, a bare #, a space, a quote, an upper-case name.
    [Theory]
    [InlineData("")]
    [InlineData("#x|#y")]
    [InlineData("#")]
    [InlineData("# x")]
    [InlineData("#x\"")]
    [InlineData("Top")]
    [InlineData("iframe[name=x]")]
    public async Task Frame_BadWords_AreUsageBeforeThePageAsync(string words)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        HostReply reply = await AskAsync("frames-usage-nopage", ["frame", .. args]);

        Assert.Equal((Refused, 2), (reply.Line, reply.Code));
    }

    // An id no frame element has is waited for the time an element may take (about 5 s), then answers no frame, exit 1;
    // the current frame stays the top.
    [Fact]
    public async Task Frame_AnIdNoFrameHas_IsWaitedFor_ThenNoFrameAsync()
    {
        const string s = "frames-none";
        await OpenAsync(s, FixtureServer.FramesPath, "top");

        long began = TimeProvider.System.GetTimestamp();
        HostReply none = await AskAsync(s, "frame", "#nothing");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);

        Assert.Equal(("no frame #nothing", 1), (none.Line, none.Code));
        Assert.InRange(took, TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(20));
        Assert.Equal("p\"top\"", await ReadAsync(s, "who"));
    }

    // A frame name without a layer that knows it answers at once: there is nothing to wait for.
    [Fact]
    public async Task Frame_ANameWithoutALayer_IsNoFrameAtOnceAsync()
    {
        const string s = "frames-name-nolayer";
        await OpenAsync(s, FixtureServer.FramesPath, "top");

        long began = TimeProvider.System.GetTimestamp();
        HostReply none = await AskAsync(s, "frame", "main");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);

        Assert.Equal(("no frame main", 1), (none.Line, none.Code));
        Assert.True(took < TimeSpan.FromSeconds(3), took.ToString());
    }

    // A frame element the page puts in 1.5 s after it loaded is waited for.
    [Fact]
    public async Task Frame_ThatComesLate_IsWaitedForAsync()
    {
        const string s = "frames-late";
        await OpenAsync(s, FixtureServer.FramesLatePath, "late");

        HostReply late = await AskAsync(s, "frame", "#late");

        Assert.Equal(("frame #late " + Doc("late"), 0), (late.Line, late.Code));
        Assert.Equal("p\"doc late\"", await ReadAsync(s, "who"));
    }

    // A frame whose document does not load in the wait is current all the same, and the answer says loading.
    [Fact]
    public async Task Frame_WhoseDocumentDoesNotLoad_IsCurrent_AndSaysLoadingAsync()
    {
        const string s = "frames-slow";
        await OpenAsync(s, FixtureServer.FramesSlowPath, "slow");

        HostReply slow = await AskAsync(s, "frame", "#slow");

        Assert.Equal(("frame #slow " + Origin(_lab) + FixtureServer.FramesHangPath + " loading", 0), (slow.Line, slow.Code));
        Assert.Equal("p\"hang\"", await ReadAsync(s, "who"));
    }

    // Of several frame elements with the id, the frame attached last is taken, wherever it stands in the page; a frame
    // element replaced by another of the same id gives the new frame.
    [Fact]
    public async Task Frame_AnIdTwice_TakesTheFrameAttachedLastAsync()
    {
        const string s = "frames-twice";
        await OpenAsync(s, FixtureServer.FramesTwicePath, "twice");

        HostReply first = await AskAsync(s, "frame", "#dup");
        await SwitchAsync(s, "top", "frame top " + Origin(_lab) + FixtureServer.FramesTwicePath);
        Assert.Equal("clicked css:#add", (await AskAsync(s, "act", "css:#add")).Line);
        _ = await FramesUntilAsync(s, "/doc/third");
        HostReply third = await AskAsync(s, "frame", "#dup");

        Assert.Equal(("frame #dup " + Doc("second"), 0), (first.Line, first.Code));
        Assert.Equal(("frame #dup " + Doc("third"), 0), (third.Line, third.Code));
        Assert.Equal("p\"doc third\"", await ReadAsync(s, "who"));
    }

    [Fact]
    public async Task Frame_AReplacedFrameElement_GivesTheNewFrameAsync()
    {
        const string s = "frames-swap";
        await OpenAsync(s, FixtureServer.FramesPath, "top");

        Assert.Equal("clicked css:#swap", (await AskAsync(s, "act", "css:#swap")).Line);
        _ = await FramesUntilAsync(s, "/doc/swapped");
        HostReply swapped = await AskAsync(s, "frame", "#x");

        Assert.Equal(("frame #x " + Doc("swapped"), 0), (swapped.Line, swapped.Code));
        Assert.Equal("p\"doc swapped\"", await ReadAsync(s, "who"));
    }

    // A name is looked for in every frame of the page: an id inside a frame is found from the top and from inside the
    // frame that holds it; the frame that holds it is current again with its own id.
    [Fact]
    public async Task Frame_Nested_IsFoundFromAnyFrameAsync()
    {
        const string s = "frames-nest";
        await OpenAsync(s, FixtureServer.FramesNestPath, "nest");

        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));
        string deep = await ReadAsync(s, "who");
        await SwitchAsync(s, "#outer", "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath);
        string outer = await ReadAsync(s, "who");
        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));

        Assert.Equal("p\"doc deep\"", deep);
        Assert.Equal("p\"outer\"", outer);
        Assert.Equal("p\"doc deep\"", await ReadAsync(s, "who"));
    }

    // A frame of another origin is not taken: frame cross-origin, exit 3, and the current frame stays.
    [Fact]
    public async Task Frame_OfAnotherOrigin_IsRefused_AndTheCurrentFrameStaysAsync()
    {
        const string s = "frames-far";
        await OpenAsync(s, FixtureServer.FramesFarPath, "far");
        await SwitchAsync(s, "#near", "frame #near " + Doc("near"));

        HostReply far = await AskAsync(s, "frame", "#far");

        Assert.Equal(("frame #far cross-origin", 3), (far.Line, far.Code));
        Assert.Equal("p\"doc near\"", await ReadAsync(s, "who"));
    }

    // ---- reads and writes inside a frame ----

    // find, get, set, act, press (with and without an address), tree and shot work in the current frame; the top page is
    // untouched by them, and a find on the top never sees the content of a frame.
    [Fact]
    public async Task Commands_InAFrame_ReadAndWriteThatFrameOnlyAsync()
    {
        const string s = "frames-commands";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        HostReply onTop = await AskAsync(s, "find", "Doc bump");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        HostReply find = await AskAsync(s, "find", "bump");
        HostReply act = await AskAsync(s, "act", "ref:e1");
        HostReply set = await AskAsync(s, "set", "css:#name", "hello");
        HostReply pressOn = await AskAsync(s, "press", "a", "css:#name");
        string lastOn = await ReadAsync(s, "last");
        HostReply focus = await AskAsync(s, "act", "css:#name");
        HostReply pressFocused = await AskAsync(s, "press", "b");
        string lastFocused = await ReadAsync(s, "last");
        HostReply tree = await AskAsync(s, "tree", "css:body");
        HostReply shot = await AskAsync(s, "shot", "css:#box");

        Assert.Equal(("0 matches: \"Doc bump\"", 1), (onTop.Line, onTop.Code));
        Assert.Equal(("1 match: button p\"Doc bump\" e1", 0), (find.Line, find.Code));
        Assert.Equal(("clicked ref:e1", 0), (act.Line, act.Code));
        Assert.Equal("p\"1\"", await ReadAsync(s, "count"));
        Assert.Equal(("set css:#name=\"hello\"", 0), (set.Line, set.Code));
        Assert.Equal(("pressed a on css:#name", 0), (pressOn.Line, pressOn.Code));
        Assert.Equal("p\"a\"", lastOn);
        Assert.Equal(("clicked css:#name", 0), (focus.Line, focus.Code));
        Assert.Equal(("pressed b on focused p\"textbox Doc name\"", 0), (pressFocused.Line, pressFocused.Code));
        Assert.Equal("p\"b\"", lastFocused);
        Assert.Equal(0, tree.Code);
        Assert.Contains("Doc bump", tree.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("Top bump", tree.Line, StringComparison.Ordinal);
        Assert.Equal(0, shot.Code);
        Match size = ShotLine.Match(shot.Line);
        Assert.True(size.Success, shot.Line);
        Assert.Equal("123x45", size.Groups["w"].Value + "x" + size.Groups["h"].Value);

        // The top page saw none of it.
        await SwitchAsync(s, "top", "frame top " + Top);
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
        Assert.Equal("p\"none\"", await ReadAsync(s, "last"));
        HostReply topFind = await AskAsync(s, "find", "bump");
        Assert.Equal(0, topFind.Code);
        Assert.Matches("^1 match: button p\"Top bump\" e[0-9]+$", topFind.Line);
    }

    // The references of a find name elements of the frame they came from: a switch clears them.
    [Fact]
    public async Task Switch_ClearsTheReferencesAsync()
    {
        const string s = "frames-refs";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        Assert.Equal("1 match: button p\"Top bump\" e1", (await AskAsync(s, "find", "Top bump")).Line);
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (act.Line, act.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
        Assert.Equal("1 match: button p\"Doc bump\" e2", (await AskAsync(s, "find", "Doc bump")).Line);
    }

    // A frame that navigates to another document of the origin stays current: the reads are of the new document.
    [Fact]
    public async Task Frame_ThatNavigatesOnTheOrigin_StaysCurrentAsync()
    {
        const string s = "frames-next";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        Assert.Equal("clicked css:#next", (await AskAsync(s, "act", "css:#next")).Line);
        _ = await FramesUntilAsync(s, "/doc/next current");

        Assert.Equal("p\"doc next\"", await ReadAsync(s, "who"));
    }

    // ---- a frame that went ----

    // The frame element of the current frame is removed: every address in it answers frame gone (exit 1), the frame
    // stays current (no read of the top in its place) until frame top.
    [Fact]
    public async Task Gone_TheCurrentFrame_AnswersFrameGoneUntilFrameTopAsync()
    {
        const string s = "frames-gone";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));
        Assert.Equal("clicked css:#leave", (await AskAsync(s, "act", "css:#leave")).Line);
        _ = await FramesUntilAsync(s, "0 frames, current frame gone", whole: true);

        HostReply get = await AskAsync(s, "get", "css:#who");
        HostReply find = await AskAsync(s, "find", "who");
        HostReply act = await AskAsync(s, "act", "css:#bump");
        HostReply set = await AskAsync(s, "set", "css:#name", "v");
        HostReply pressOn = await AskAsync(s, "press", "a", "css:#name");
        HostReply press = await AskAsync(s, "press", "a");
        HostReply tree = await AskAsync(s, "tree", "css:body");
        HostReply shot = await AskAsync(s, "shot", "css:#box");
        HostReply again = await AskAsync(s, "get", "css:#who");
        HostReply top = await AskAsync(s, "frame", "top");

        Assert.Equal(("frame gone: css:#who", 1), (get.Line, get.Code));
        Assert.Equal(("frame gone: who", 1), (find.Line, find.Code));
        Assert.Equal(("frame gone: css:#bump", 1), (act.Line, act.Code));
        Assert.Equal(("frame gone: css:#name", 1), (set.Line, set.Code));
        Assert.Equal(("frame gone: css:#name", 1), (pressOn.Line, pressOn.Code));
        Assert.Equal(("frame gone: press", 1), (press.Line, press.Code));
        Assert.Equal(("frame gone: css:body", 1), (tree.Line, tree.Code));
        Assert.Equal(("frame gone: css:#box", 1), (shot.Line, shot.Code));
        Assert.Equal(("frame gone: css:#who", 1), (again.Line, again.Code));
        Assert.Equal(("frame top " + Top, 0), (top.Line, top.Code));
        Assert.Equal("p\"top\"", await ReadAsync(s, "who"));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
    }

    // Another frame made current recovers too.
    [Fact]
    public async Task Gone_AnotherFrame_RecoversAsync()
    {
        const string s = "frames-gone-other";
        await OpenAsync(s, FixtureServer.FramesNestPath, "nest");
        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));
        Assert.Equal("clicked css:#leave", (await AskAsync(s, "act", "css:#leave")).Line);
        _ = await FramesUntilAsync(s, "2 frames, current frame gone: ");
        HostReply gone = await AskAsync(s, "get", "css:#who");

        await SwitchAsync(s, "#outer", "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath);

        Assert.Equal(("frame gone: css:#who", 1), (gone.Line, gone.Code));
        Assert.Equal("p\"outer\"", await ReadAsync(s, "who"));
    }

    // The frame element goes while a command waits for its element: the command answers frame gone and its name.
    [Fact]
    public async Task Gone_DuringACommand_AnswersFrameGoneAndTheCommandAsync()
    {
        const string s = "frames-gone-during";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));
        Assert.Equal("clicked css:#leave", (await AskAsync(s, "act", "css:#leave")).Line);

        HostReply get = await AskAsync(s, "get", "css:#never");
        HostReply after = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame gone: get", 1), (get.Line, get.Code));
        Assert.Equal(("frame gone: css:#who", 1), (after.Line, after.Code));
    }

    // ---- a frame of another origin ----

    // The current frame navigates to another origin: every address in it answers frame cross-origin, exit 3, until frame
    // top; the list names its origin.
    [Fact]
    public async Task CrossOrigin_TheCurrentFrameMovedAway_AnswersExitThreeAsync()
    {
        const string s = "frames-away";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));
        Assert.Equal("clicked css:#away", (await AskAsync(s, "act", "css:#away")).Line);
        string frames = await FramesUntilAsync(s, "localhost");

        HostReply get = await AskAsync(s, "get", "css:#who");
        HostReply find = await AskAsync(s, "find", "who");
        HostReply press = await AskAsync(s, "press", "a");
        HostReply act = await AskAsync(s, "act", "css:#bump");

        Assert.Equal("1 frame: depth=1 id=p\"x\" name=p\"xn\" " + Far + FixtureServer.FramesDocPath + "away current", frames);
        Assert.Equal(("frame cross-origin: css:#who", 3), (get.Line, get.Code));
        Assert.Equal(("frame cross-origin: who", 3), (find.Line, find.Code));
        Assert.Equal(("frame cross-origin: press", 3), (press.Line, press.Code));
        Assert.Equal(("frame cross-origin: css:#bump", 3), (act.Line, act.Code));
        await SwitchAsync(s, "top", "frame top " + Top);
        Assert.Equal("p\"top\"", await ReadAsync(s, "who"));
    }

    // ---- a new document of the page ----

    // The line of the frames of the top page of the lab once its new document came: the frame #x of that document, not
    // current.
    private string NewFrames => "1 frame: depth=1 id=p\"x\" name=p\"xn\" " + Doc("x");

    // The same line while the tab is still in the frame that went with the old document: the head says so.
    private string NewFramesCurrentGone => "1 frame, current frame gone: depth=1 id=p\"x\" name=p\"xn\" " + Doc("x");

    // A new document the site loads (a reload, a redirect, a navigation by the page) keeps the frame current: an address
    // in it answers frame gone, again and again, never the top of the new document; frame top reads the new top, and
    // frame #x finds the frame of that name in the new document. A shown URL holds no query, so the jump shows the top
    // page's URL too.
    [Theory]
    [InlineData("reload")]
    [InlineData("go")]
    [InlineData("jump")]
    public async Task SiteNewDocument_KeepsTheFrame_AnAddressAnswersFrameGoneUntilASwitchAsync(string how)
    {
        string s = "frames-site-" + how;
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        Assert.Equal("clicked css:#" + how, (await AskAsync(s, "act", "css:#" + how)).Line);
        _ = await FramesUntilAsync(s, NewFramesCurrentGone, whole: true);
        HostReply get = await AskAsync(s, "get", "css:#who");
        HostReply again = await AskAsync(s, "get", "css:#who");
        HostReply find = await AskAsync(s, "find", "Top bump");
        await SwitchAsync(s, "top", "frame top " + Top);
        HostReply atTop = await AskAsync(s, "frames");
        string top = await ReadAsync(s, "who");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));
        string inside = await ReadAsync(s, "who");

        Assert.Equal(("frame gone: css:#who", 1), (get.Line, get.Code));
        Assert.Equal(("frame gone: css:#who", 1), (again.Line, again.Code));
        Assert.Equal(("frame gone: Top bump", 1), (find.Line, find.Code));
        Assert.Equal((NewFrames, 0), (atTop.Line, atTop.Code));
        Assert.Equal("p\"top\"", top);
        Assert.Equal("p\"doc x\"", inside);
    }

    // An open in a frame starts the tab at its top, and the references read in the frame go with it.
    [Fact]
    public async Task Open_InAFrame_StartsAtTheTop_AndClearsTheReferencesAsync()
    {
        const string s = "frames-open-in-frame";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));
        Assert.Equal("1 match: button p\"Doc bump\" e1", (await AskAsync(s, "find", "Doc bump")).Line);

        HostReply open = await AskAsync(s, "open", FixtureServer.FramesPath);
        string who = await ReadAsync(s, "who");
        HostReply frames = await AskAsync(s, "frames");
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.True(open.Code is 0, open.Line);
        Assert.Equal("p\"top\"", who);
        Assert.Equal((NewFrames, 0), (frames.Line, frames.Code));
        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (act.Line, act.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
    }

    // An open at the top loads a new document: the references of the old one go with it.
    [Fact]
    public async Task Open_AtTheTop_ClearsTheReferencesAsync()
    {
        const string s = "frames-open-at-top";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        Assert.Equal("1 match: button p\"Top bump\" e1", (await AskAsync(s, "find", "Top bump")).Line);

        HostReply open = await AskAsync(s, "open", FixtureServer.FramesPath);
        HostReply act = await AskAsync(s, "act", "ref:e1");

        Assert.True(open.Code is 0, open.Line);
        Assert.Equal(("unknown ref: e1 (run find or tree)", 2), (act.Line, act.Code));
        Assert.Equal("p\"0\"", await ReadAsync(s, "count"));
    }

    // An open refused before the page goes (no target, a target that is no http or https URL) leaves the frame current.
    [Theory]
    [InlineData("", "open needs a URL")]
    [InlineData("ftp://h.example/x", "open needs an http or https URL")]
    public async Task Open_Refused_KeepsTheFrameAsync(string target, string line)
    {
        string s = "frames-open-refused-" + (target.Length is 0 ? "none" : "ftp");
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        HostReply open = target.Length is 0 ? await AskAsync(s, "open") : await AskAsync(s, "open", target);

        Assert.Equal((line, 2), (open.Line, open.Code));
        Assert.Equal("p\"doc x\"", await ReadAsync(s, "who"));
    }

    // A pushState keeps the document: the frame stays current and reads as before.
    [Fact]
    public async Task PushState_KeepsTheFrameAsync()
    {
        const string s = "frames-push";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        Assert.Equal("clicked css:#push", (await AskAsync(s, "act", "css:#push")).Line);
        HostReply tabs = await AskAsync(s, "tabs");

        Assert.Equal("1 tab, current t1: t1 " + Origin(_lab) + FixtureServer.FramesPushedPath, tabs.Line);
        Assert.Equal("p\"doc x\"", await ReadAsync(s, "who"));
    }

    // ---- per tab ----

    // Each tab has its own current frame: t1 keeps its frame across a switch to t2 and back, and a new tab starts at its
    // top.
    [Fact]
    public async Task Tabs_EachKeepsItsOwnFrameAsync()
    {
        const string s = "frames-tabs";
        await OpenAsync(s, FixtureServer.FramesPath, "top");
        await SwitchAsync(s, "#x", "frame #x " + Doc("x"));

        HostReply opened = await AskAsync(s, "tab", "new", FixtureServer.FramesNestPath);
        Assert.True(opened.Code is 0, opened.Line);
        string fresh = await ReadAsync(s, "who");
        await SwitchAsync(s, "#outer", "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath);
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        string one = await ReadAsync(s, "who");
        HostReply framesOne = await AskAsync(s, "frames");
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        string two = await ReadAsync(s, "who");

        Assert.Equal("p\"nest\"", fresh);
        Assert.Equal("p\"doc x\"", one);
        Assert.Equal(("1 frame: depth=1 id=p\"x\" name=p\"xn\" " + Doc("x") + " current", 0), (framesOne.Line, framesOne.Code));
        Assert.Equal("p\"outer\"", two);
    }

    // ---- the list of the frames ----

    // Every frame below the top, in tree order, each after the frame that holds it; the id and the name attributes of its
    // frame element, - for none (a frame element with an id and no name shows name=-); the current one marked.
    [Fact]
    public async Task Frames_ListsTheFramesInTreeOrder_AndMarksTheCurrentOneAsync()
    {
        const string s = "frames-list";
        await OpenAsync(s, FixtureServer.FramesNestPath, "nest");
        string deep = "depth=2 id=p\"inner\" name=p\"deep\" " + Doc("deep");
        string outer = "depth=1 id=p\"outer\" name=- " + Origin(_lab) + FixtureServer.FramesOuterPath;
        string anon = "depth=1 id=- name=- " + Doc("anon");

        HostReply atTop = await AskAsync(s, "frames");
        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));
        HostReply inside = await AskAsync(s, "frames");

        Assert.Equal(("3 frames: " + outer + "; " + deep + "; " + anon, 0), (atTop.Line, atTop.Code));
        Assert.Equal(("3 frames: " + outer + "; " + deep + " current; " + anon, 0), (inside.Line, inside.Code));
    }

    // The current frame went while other frames stay: the head says so after the count, the frames left are listed, none
    // marked current, exit 0; frame top takes the words away.
    [Fact]
    public async Task Frames_TheCurrentFrameWent_SaysSoInTheHead_UntilFrameTopAsync()
    {
        const string s = "frames-list-current-gone";
        await OpenAsync(s, FixtureServer.FramesNestPath, "nest");
        string outer = "depth=1 id=p\"outer\" name=- " + Origin(_lab) + FixtureServer.FramesOuterPath;
        string anon = "depth=1 id=- name=- " + Doc("anon");
        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));
        Assert.Equal("clicked css:#leave", (await AskAsync(s, "act", "css:#leave")).Line);

        string gone = await FramesUntilAsync(s, "2 frames, current frame gone: " + outer + "; " + anon, whole: true);
        await SwitchAsync(s, "top", "frame top " + Origin(_lab) + FixtureServer.FramesNestPath);
        HostReply atTop = await AskAsync(s, "frames");

        Assert.Equal("2 frames, current frame gone: " + outer + "; " + anon, gone);
        Assert.Equal(("2 frames: " + outer + "; " + anon, 0), (atTop.Line, atTop.Code));
    }

    // Another frame went while the current frame lives: the head has no words of a frame that went, and the current frame
    // is marked.
    [Fact]
    public async Task Frames_AnotherFrameWent_TheCurrentOneLives_HeadSaysNothingOfItAsync()
    {
        const string s = "frames-list-other-gone";
        await OpenAsync(s, FixtureServer.FramesNestPath, "nest");
        string outer = "depth=1 id=p\"outer\" name=- " + Origin(_lab) + FixtureServer.FramesOuterPath;
        string anon = "depth=1 id=- name=- " + Doc("anon");
        await SwitchAsync(s, "#inner", "frame #inner " + Doc("deep"));

        // #leave removes the frame element of #inner 2 s after the click; the tab is in #outer by then.
        Assert.Equal("clicked css:#leave", (await AskAsync(s, "act", "css:#leave")).Line);
        await SwitchAsync(s, "#outer", "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath);
        // The first list with two frames, then the settled one: neither says the current frame went.
        string frames = await FramesUntilAsync(s, "2 frames");
        string settled = await FramesUntilAsync(s, "2 frames: " + outer + " current; " + anon, whole: true);

        Assert.StartsWith("2 frames: ", frames, StringComparison.Ordinal);
        Assert.Equal("2 frames: " + outer + " current; " + anon, settled);
        Assert.Equal("p\"outer\"", await ReadAsync(s, "who"));
    }

    // A frame of another origin is listed with its origin quoted.
    [Fact]
    public async Task Frames_AFrameOfAnotherOrigin_IsListedWithItsOriginAsync()
    {
        const string s = "frames-list-far";
        await OpenAsync(s, FixtureServer.FramesFarPath, "far");

        HostReply frames = await AskAsync(s, "frames");

        Assert.Equal(
            ("2 frames: depth=1 id=p\"near\" name=- " + Doc("near") + "; depth=1 id=p\"far\" name=- " + Far + FixtureServer.FramesDocPath + "far", 0),
            (frames.Line, frames.Code));
    }

    // A page without frames: 0 frames, exit 0; a frame element removed leaves the list; words are refused.
    [Fact]
    public async Task Frames_NoneAndWords_AnswerAsContractedAsync()
    {
        const string s = "frames-list-none";
        await OpenAsync(s, FixtureServer.FramesPath, "top");

        HostReply one = await AskAsync(s, "frames");
        Assert.Equal("clicked css:#remove", (await AskAsync(s, "act", "css:#remove")).Line);
        string none = await FramesUntilAsync(s, "0 frames", whole: true);
        HostReply words = await AskAsync(s, "frames", "x");

        Assert.Equal(("1 frame: depth=1 id=p\"x\" name=p\"xn\" " + Doc("x"), 0), (one.Line, one.Code));
        Assert.Equal("0 frames", none);
        Assert.Equal(("frames takes no arguments", 2), (words.Line, words.Code));
    }
}
