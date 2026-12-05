using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The frames the page may not reach though their URLs are on its origin, against the frames lab of the fixture, each
// test in a session of its own. The browser gives the page no document of a sandboxed frame (srcdoc or a document of the
// origin, with or without scripts), of a document the server sandboxes, of a frame a sandboxed frame holds, nor of an
// empty document a frame of another origin made: each is refused as cross-origin (exit 3), the tab stays where it was,
// and the list of the frames shows no id or name of the frames such a frame holds. A sandbox that keeps the origin, a
// frame of the origin held by one, an object and an embed stay readable. A current frame that turns unreachable answers
// frame cross-origin to every command after it, and gives nothing of its document: a shot leaves no picture, a press
// sends no key.
public sealed class FrameReachTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private string Doc(string name) => Origin(_lab) + FixtureServer.FramesDocPath + name;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // A command that answers exit 0 with the line given.
    private async Task ExpectAsync(string session, string line, params string[] command)
    {
        HostReply reply = await AskAsync(session, command);
        Assert.Equal((line, 0), (reply.Line, reply.Code));
    }

    // Asks for the list of the frames until it holds the text given; the test fails when it does not in time.
    private async Task<string> FramesUntilAsync(string session, string text)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply frames;
        while (true)
        {
            frames = await AskAsync(session, "frames");
            if (frames.Line.Contains(text, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.True(frames.Code is 0 && frames.Line.Contains(text, StringComparison.Ordinal), frames.Line);
        return frames.Line;
    }

    // ---- sandboxed frames and documents the server sandboxes ----

    // The session on the sandbox page with every frame attached and loaded.
    private async Task SandboxAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesSandboxPath)).Code);
        _ = await FramesUntilAsync(session, "10 frames: ");
        _ = await FramesUntilAsync(session, FixtureServer.FramesDocPath + "plaininner");
        _ = await FramesUntilAsync(session, FixtureServer.FramesDocPath + "deep");
    }

    // A sandboxed frame without allow-same-origin (its own text, a document of the origin, one that may run scripts), a
    // document the server sends with a sandbox, a sandboxed frame inside a frame of the origin and a sandboxed frame that
    // holds frames: each is on the origin by its URL, and the page may not reach its document. Refused as cross-origin,
    // exit 3; the tab stays at its top.
    [Theory]
    [InlineData("sbsrc")]
    [InlineData("sbsame")]
    [InlineData("sbscript")]
    [InlineData("csp")]
    [InlineData("sbinner")]
    [InlineData("sbnest")]
    public async Task Frame_ADocumentThePageMayNotReach_IsRefusedAsCrossOriginAsync(string id)
    {
        string s = "frames-reach-" + id;
        await SandboxAsync(s);

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #" + id + " cross-origin", 3), (frame.Line, frame.Code));
        Assert.Equal(("p\"sandbox\"", 0), (who.Line, who.Code));
    }

    // A frame inside a sandboxed frame is never looked in: its element is in a document the page may not reach, so the
    // lookup matches no frame.
    [Fact]
    public async Task Frame_AnIdOnlyInsideASandboxedFrame_IsNoFrameAsync()
    {
        const string s = "frames-reach-inner";
        await SandboxAsync(s);

        HostReply frame = await AskAsync(s, "frame", "#inner");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("no frame #inner", 1), (frame.Line, frame.Code));
        Assert.Equal(("p\"sandbox\"", 0), (who.Line, who.Code));
    }

    // A sandbox that keeps the origin of the document, a plain frame of the origin and a plain frame it holds stay
    // readable: made current and read, exit 0.
    [Theory]
    [InlineData("sballow", "sballow", "p\"doc sballow\"")]
    [InlineData("holder", "", "p\"sandbox holder\"")]
    [InlineData("plaininner", "plaininner", "p\"doc plaininner\"")]
    public async Task Frame_ADocumentThePageMayReach_IsCurrentAndReadAsync(string id, string doc, string shown)
    {
        string s = "frames-reach-ok-" + id;
        await SandboxAsync(s);
        string url = doc.Length > 0 ? Doc(doc) : Origin(_lab) + FixtureServer.FramesSandboxHolderPath;

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #" + id + " " + url, 0), (frame.Line, frame.Code));
        Assert.Equal((shown, 0), (who.Line, who.Code));
    }

    // An object and an embed of the page hold documents of the origin, and the page reaches them: the frame each of those
    // documents holds is listed with its id and its name.
    [Fact]
    public async Task Frames_TheFramesOfAnObjectAndAnEmbedOfTheOrigin_ShowTheirIdAndNameAsync()
    {
        const string s = "frames-reach-embeds";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesEmbedsPath)).Code);
        string outer = Origin(_lab) + FixtureServer.FramesOuterPath;
        string inner = "depth=2 id=p\"inner\" name=p\"deep\" " + Doc("deep");
        string whole = "4 frames: depth=1 id=p\"hobj\" name=- " + outer + "; " + inner + "; depth=1 id=p\"hemb\" name=- " + outer + "; " + inner;

        string frames = await FramesUntilAsync(s, whole);

        Assert.Equal(whole, frames);
    }

    // The frames a sandboxed frame holds are listed with neither id nor name: those are text of a document the page may
    // not reach. The frames a frame of the origin holds show theirs.
    [Fact]
    public async Task Frames_TheFramesOfASandboxedFrame_ShowNoIdAndNoNameAsync()
    {
        const string s = "frames-reach-list";
        await SandboxAsync(s);

        HostReply frames = await AskAsync(s, "frames");

        Assert.Equal(0, frames.Code);
        Assert.Contains("depth=2 id=- name=- " + Doc("deep"), frames.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("\"inner\"", frames.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("\"deep\"", frames.Line, StringComparison.Ordinal);
        Assert.Contains("depth=2 id=p\"plaininner\" name=- " + Doc("plaininner"), frames.Line, StringComparison.Ordinal);
        Assert.Contains("depth=1 id=p\"sbnest\" name=- " + Origin(_lab) + FixtureServer.FramesOuterPath, frames.Line, StringComparison.Ordinal);
    }

    // ---- an empty document a frame of another origin made ----

    // The frame of another origin navigated itself to about:blank: its URL now names no origin, its document stays on the
    // other one. Refused as cross-origin, exit 3; the tab stays at its top.
    [Fact]
    public async Task Frame_AnEmptyDocumentAFrameOfAnotherOriginMade_IsRefusedAsCrossOriginAsync()
    {
        const string s = "frames-reach-gone2blank";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesBlankedPath)).Code);
        _ = await FramesUntilAsync(s, "1 frame: depth=1 id=p\"gone2blank\" name=- about:blank");

        HostReply frame = await AskAsync(s, "frame", "#gone2blank");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #gone2blank cross-origin", 3), (frame.Line, frame.Code));
        Assert.Equal(("p\"blanked\"", 0), (who.Line, who.Code));
    }

    // ---- an object and an embed whose documents another origin made empty ----

    // The session on the blank holders page once the object and the embed show about:blank and the writer of their
    // origin put a frame into each: five frames.
    private async Task<string> BlankHoldersAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesBlankHoldersPath)).Code);
        return await FramesUntilAsync(session, "5 frames: ");
    }

    // The object and the embed read about:blank, their documents are on the other origin: the frames inside them are
    // listed with neither id nor name, and nothing read from inside.
    [Fact]
    public async Task Frames_TheFramesOfAnObjectAndAnEmbedOfAnotherOriginMadeEmpty_ShowNoIdAndNoNameAsync()
    {
        const string s = "frames-reach-blank-holders";

        string frames = await BlankHoldersAsync(s);

        Assert.True(frames.Contains("depth=1 id=p\"bobj\" name=- about:blank", StringComparison.Ordinal), frames);
        Assert.True(frames.Contains("depth=1 id=p\"bemb\" name=- about:blank", StringComparison.Ordinal), frames);
        Assert.True(frames.Split("depth=2 id=- name=- about:blank").Length is 3, frames);
        Assert.DoesNotContain("\"inobj\"", frames, StringComparison.Ordinal);
        Assert.DoesNotContain("\"inemb\"", frames, StringComparison.Ordinal);
        Assert.DoesNotContain("\"innobj\"", frames, StringComparison.Ordinal);
        Assert.DoesNotContain("\"innemb\"", frames, StringComparison.Ordinal);
    }

    // A frame element only the empty document of an object or an embed holds is never matched: that document is on
    // the other origin. No frame, exit 1, and the tab stays at its top.
    [Theory]
    [InlineData("inobj")]
    [InlineData("inemb")]
    public async Task Frame_AnIdInsideAnObjectOrAnEmbedOfAnotherOriginMadeEmpty_IsNoFrameAsync(string id)
    {
        string s = "frames-reach-blank-" + id;
        _ = await BlankHoldersAsync(s);

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("no frame #" + id, 1), (frame.Line, frame.Code));
        Assert.Equal(("p\"blank holders\"", 0), (who.Line, who.Code));
    }

    // ---- a current frame that turns unreachable ----

    // The session on the turn page, in iframe#t, after a click on the button given (seal: the frame is sandboxed and loads
    // the document "sealed"; fade: it moves to another origin, which empties itself), once the list of the frames shows
    // the frame there.
    private async Task TurnedAsync(string session, string button, bool focus = false)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesTurnPath)).Code);
        await ExpectAsync(session, "frame #t " + Origin(_lab) + FixtureServer.FramesTurnerPath, "frame", "#t");
        Assert.Equal(("p\"turner\"", 0), Reply(await AskAsync(session, "get", "css:#who")));
        if (focus)
        {
            await ExpectAsync(session, "clicked css:#name", "act", "css:#name");
        }

        await ExpectAsync(session, "clicked css:#" + button, "act", "css:#" + button);
        string there = button is "seal" ? Doc("sealed") + " current" : "name=p\"tn\" about:blank current";
        _ = await FramesUntilAsync(session, there);
    }

    // Every command in the frame after it turned unreachable answers frame cross-origin, exit 3, with nothing of its
    // document, and a write never acts; frame top reads the top again.
    [Theory]
    [InlineData("seal", "get", "css:#who")]
    [InlineData("seal", "find", "doc")]
    [InlineData("seal", "tree", "css:body")]
    [InlineData("seal", "shot", "css:#who")]
    [InlineData("seal", "act", "css:#bump")]
    [InlineData("fade", "get", "css:#who")]
    [InlineData("fade", "find", "doc")]
    [InlineData("fade", "tree", "css:body")]
    [InlineData("fade", "shot", "css:#who")]
    public async Task CrossOrigin_ACurrentFrameThatTurnedUnreachable_AnswersExitThreeAsync(string button, string command, string what)
    {
        string s = "frames-reach-" + button + "-" + command;
        await TurnedAsync(s, button);
        string pictures = Path.Combine(_lab.StatePath, "out", s);

        HostReply reply = await AskAsync(s, command, what);
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesTurnPath, "frame", "top");
        HostReply top = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame cross-origin: " + what, 3), (reply.Line, reply.Code));
        Assert.Equal(0, Pictures(pictures));
        Assert.Equal(("p\"turn\"", 0), (top.Line, top.Code));
    }

    // A press without an address in the frame after it turned unreachable answers its refusal, exit 3, and names no
    // element of its document; frame top reads the top again.
    [Theory]
    [InlineData("seal")]
    [InlineData("fade")]
    public async Task CrossOrigin_APressInACurrentFrameThatTurnedUnreachable_AnswersExitThreeAsync(string button)
    {
        string s = "frames-reach-press-" + button;
        await TurnedAsync(s, button, focus: true);

        HostReply press = await AskAsync(s, "press", "a");
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesTurnPath, "frame", "top");
        HostReply top = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame cross-origin: press", 3), (press.Line, press.Code));
        Assert.Equal(("p\"turn\"", 0), (top.Line, top.Code));
    }

    // A command waits for an element only the sealed document has: the frame is sealed meanwhile, and the command
    // answers frame cross-origin, exit 3, never the value it found there.
    [Theory]
    [InlineData("get")]
    [InlineData("tree")]
    [InlineData("shot")]
    public async Task CrossOrigin_TheFrameIsSealedWhileTheCommandWaits_AnswersExitThreeAsync(string command)
    {
        string s = "frames-reach-sealing-" + command;
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesTurnPath)).Code);
        await ExpectAsync(s, "frame #t " + Origin(_lab) + FixtureServer.FramesTurnerPath, "frame", "#t");
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        await ExpectAsync(s, "clicked css:#seal", "act", "css:#seal");

        HostReply reply = await AskAsync(s, command, "css:#count");

        Assert.Equal(("frame cross-origin: css:#count", 3), (reply.Line, reply.Code));
        Assert.Equal(0, Pictures(pictures));
    }

    private static int Pictures(string directory) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory, "*.png", SearchOption.AllDirectories).Length : 0;

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);
}
