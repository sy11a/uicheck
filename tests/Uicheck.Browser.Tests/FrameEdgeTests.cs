using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The edges of the current frame against the frames lab of the fixture, each test in a session of its own: a step that
// wants its element absent never passes on a frame that went; a press without an address in a frame sends no key when
// the focus is not on an element of that frame; a read after a switch that raced a navigation of the page never reads
// the top document or the old frame as if it were current; the commands that address no frame answer their own lines after the current frame went.
// A step that wants its element absent never passes on the top of a new document the site loaded either; a press
// with an address in a frame reaches its element; a frame element removed while it is looked for is looked for again.
public sealed class FrameEdgeTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string OutsideIt =
        "no focus in frame: the focus is outside it, press with an address or focus an element of the frame first";

    private const string InsideIt =
        "no focus in frame: the focus is in a frame inside it, press with an address or switch to that frame";

    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Top => Origin(_lab) + FixtureServer.FramesPath;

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

    // Asks for the list of the frames until it is the line given; the test fails when it is not in time.
    private async Task FramesUntilAsync(string session, string line)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply frames;
        while (true)
        {
            frames = await AskAsync(session, "frames");
            if (frames.Line == line || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        Assert.Equal((line, 0), (frames.Line, frames.Code));
    }

    // The session on the top page of the frames lab, in iframe#x, whose frame element the document removes now.
    private async Task GoneAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(session, "frame #x " + Doc("x"), "frame", "#x");
        await ExpectAsync(session, "clicked css:#leave", "act", "css:#leave");
        await FramesUntilAsync(session, "0 frames, current frame gone");
    }

    // ---- a step that wants its element absent ----

    // A step of a plan that expects exit 1 (or a find of no match) in a frame that went fails as frame-gone, never a
    // pass; a switch to a frame that is not there meets its exit 1.
    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"exit\":1}}", "fail", "frame-gone", "frame gone: css:#who")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"css:#bump\",\"expect\":{\"exit\":1}}", "fail", "frame-gone", "frame gone: css:#bump")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"find\",\"value\":\"who\",\"expect\":{\"count\":0}}", "fail", "frame-gone", "frame gone: who")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"frame\",\"value\":\"#x\",\"expect\":{\"exit\":1}}", "pass", null, "no frame #x")]
    public async Task Plan_ANegativeStepInAFrameThatWent_FailsAsFrameGoneAsync(string step, string status, string? why, string answer)
    {
        string s = "frames-edge-plan-" + Guid.NewGuid().ToString("N")[..8];
        await GoneAsync(s);

        PlanRunResult result = await LabPlan.RunAsync(_lab, s, step, Ct).WaitAsync(3 * CommandBound, TimeProvider.System, Ct);

        StepRecord record = Assert.Single(result.Records);
        Assert.Equal((status, why, answer), (PlanRunner.Status(record.Status), record.Why, record.Answer));
    }

    // The session on the top page of the frames lab, in iframe#x, and the site has loaded a new document of the page
    // (the frame #x of the new document is not current; the current frame went with the old document).
    private async Task NewDocumentAsync(string session, string how)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(session, "frame #x " + Doc("x"), "frame", "#x");
        await ExpectAsync(session, "clicked css:#" + how, "act", "css:#" + how);
        await FramesUntilAsync(session, "1 frame, current frame gone: depth=1 id=p\"x\" name=p\"xn\" " + Doc("x"));
    }

    // ---- a step that wants its element absent, after a new document of the page ----

    // The site loaded a new document while the tab was in a frame; the frame stays current. A step that wants absent an
    // element the frame had and the top lacks fails as frame-gone, never a pass on the top of the new document.
    [Theory]
    [InlineData("reload", "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#next\",\"expect\":{\"exit\":1}}", "frame gone: css:#next")]
    [InlineData("go", "{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"css:#leave\",\"expect\":{\"exit\":1}}", "frame gone: css:#leave")]
    [InlineData("jump", "{\"id\":\"s1\",\"cmd\":\"find\",\"value\":\"Next\",\"expect\":{\"count\":0}}", "frame gone: Next")]
    [InlineData("reload", "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#next\",\"expect\":{\"exit\":1,\"within_s\":2}}", "frame gone: css:#next")]
    public async Task Plan_ANegativeStepAfterANewDocument_FailsAsFrameGoneAsync(string how, string step, string answer)
    {
        string s = "frames-edge-newdoc-" + Guid.NewGuid().ToString("N")[..8];
        await NewDocumentAsync(s, how);

        PlanRunResult result = await LabPlan.RunAsync(_lab, s, step, Ct).WaitAsync(3 * CommandBound, TimeProvider.System, Ct);

        StepRecord record = Assert.Single(result.Records);
        Assert.Equal(("fail", "frame-gone", answer), (PlanRunner.Status(record.Status), record.Why, record.Answer));
    }

    // The whole of it in one plan: a step in the frame, a step that makes the site reload the page, then a step that
    // waits (within_s) for an element of the frame to be absent. The frame went with the old document: the step ends as
    // frame-gone, never a pass on the top of the new document, which lacks the element.
    [Theory]
    [InlineData("{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"css:#next\",\"expect\":{\"exit\":1,\"within_s\":5}}", "frame gone: css:#next")]
    [InlineData("{\"id\":\"s4\",\"cmd\":\"find\",\"value\":\"Next\",\"expect\":{\"count\":0,\"within_s\":5}}", "frame gone: Next")]
    public async Task Plan_AReloadInThePlan_ThenANegativeStepThatWaits_FailsAsFrameGoneAsync(string step, string answer)
    {
        string s = "frames-edge-plan-reload-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesPath)).Code);
        string steps =
            "{\"id\":\"s1\",\"cmd\":\"frame\",\"value\":\"#x\"}," +
            "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"doc x\"}}," +
            "{\"id\":\"s3\",\"cmd\":\"act\",\"addr\":\"css:#reload\"}," + step;

        PlanRunResult result = await LabPlan.RunAsync(_lab, s, steps, Ct).WaitAsync(3 * CommandBound, TimeProvider.System, Ct);

        Assert.Equal(4, result.Records.Count);
        Assert.Equal(["pass", "pass", "pass"], result.Records.Take(3).Select(record => PlanRunner.Status(record.Status)), StringComparer.Ordinal);
        StepRecord last = result.Records[3];
        Assert.Equal(("fail", "frame-gone", answer), (PlanRunner.Status(last.Status), last.Why, last.Answer));
    }

    // ---- press without an address in a frame ----

    // The focus is on a field of the top page: the press in the frame is refused, exit 1, and no key reaches the page.
    [Fact]
    public async Task Press_FocusInTheTop_IsRefused_AndSendsNoKeyAsync()
    {
        const string s = "frames-edge-press-top";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(s, "clicked css:#name", "act", "css:#name");
        await ExpectAsync(s, "frame #x " + Doc("x"), "frame", "#x");

        HostReply press = await AskAsync(s, "press", "b");
        HostReply inFrame = await AskAsync(s, "get", "css:#last");
        await ExpectAsync(s, "frame top " + Top, "frame", "top");
        HostReply onTop = await AskAsync(s, "get", "css:#last");

        Assert.Equal((OutsideIt, 1), (press.Line, press.Code));
        Assert.Equal(("p\"none\"", 0), (inFrame.Line, inFrame.Code));
        Assert.Equal(("p\"none\"", 0), (onTop.Line, onTop.Code));
    }

    // The focus is on a field of a frame inside the current one: refused, exit 1, no key sent; in that frame the press
    // goes to the focused field.
    [Fact]
    public async Task Press_FocusInAFrameInsideIt_IsRefused_AndSendsNoKeyAsync()
    {
        const string s = "frames-edge-press-inner";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesNestPath)).Code);
        await ExpectAsync(s, "frame #inner " + Doc("deep"), "frame", "#inner");
        await ExpectAsync(s, "clicked css:#name", "act", "css:#name");
        await ExpectAsync(s, "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath, "frame", "#outer");

        HostReply press = await AskAsync(s, "press", "c");
        await ExpectAsync(s, "frame #inner " + Doc("deep"), "frame", "#inner");
        HostReply untouched = await AskAsync(s, "get", "css:#last");
        HostReply there = await AskAsync(s, "press", "d");
        HostReply reached = await AskAsync(s, "get", "css:#last");

        Assert.Equal((InsideIt, 1), (press.Line, press.Code));
        Assert.Equal(("p\"none\"", 0), (untouched.Line, untouched.Code));
        Assert.Equal(("pressed d on focused p\"textbox Doc name\"", 0), (there.Line, there.Code));
        Assert.Equal(("p\"d\"", 0), (reached.Line, reached.Code));
    }

    // The focus is on an object or an embed of the frame (each holds a document of its own): refused as a focus in a
    // frame inside it, exit 1, and no key reaches the frame.
    [Theory]
    [InlineData("object")]
    [InlineData("embed")]
    public async Task Press_FocusOnAnObjectOrAnEmbed_IsRefused_AndSendsNoKeyAsync(string holder)
    {
        string s = "frames-edge-press-" + holder;
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesHoldersPath)).Code);
        await ExpectAsync(s, "frame #h " + Origin(_lab) + FixtureServer.FramesHolderPath, "frame", "#h");
        await ExpectAsync(s, "clicked css:#focus-" + holder, "act", "css:#focus-" + holder);

        HostReply press = await AskAsync(s, "press", "b");
        HostReply last = await AskAsync(s, "get", "css:#last");

        Assert.Equal((InsideIt, 1), (press.Line, press.Code));
        Assert.Equal(("p\"none\"", 0), (last.Line, last.Code));
    }

    // ---- press with an address in a frame ----

    // A key and a chord pressed on an element of the frame reach that element (its document sees the keydown, the top
    // does not); after frame top a press on the top's element reaches the top.
    [Fact]
    public async Task Press_WithAnAddressInAFrame_ReachesItsElement_AndTheTopAfterFrameTopAsync()
    {
        const string s = "frames-edge-press-on";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(s, "frame #x " + Doc("x"), "frame", "#x");

        HostReply key = await AskAsync(s, "press", "a", "css:#name");
        HostReply afterKey = await AskAsync(s, "get", "css:#last");
        HostReply chord = await AskAsync(s, "press", "Shift+F", "css:#name");
        HostReply afterChord = await AskAsync(s, "get", "css:#last");
        await ExpectAsync(s, "frame top " + Top, "frame", "top");
        HostReply topUntouched = await AskAsync(s, "get", "css:#last");
        HostReply onTop = await AskAsync(s, "press", "Shift+G", "css:#name");
        HostReply topLast = await AskAsync(s, "get", "css:#last");

        Assert.Equal(("pressed a on css:#name", 0), (key.Line, key.Code));
        Assert.Equal(("p\"a\"", 0), (afterKey.Line, afterKey.Code));
        Assert.Equal(("pressed Shift+F on css:#name", 0), (chord.Line, chord.Code));
        Assert.Equal(("p\"F\"", 0), (afterChord.Line, afterChord.Code));
        Assert.Equal(("p\"none\"", 0), (topUntouched.Line, topUntouched.Code));
        Assert.Equal(("pressed Shift+G on css:#name", 0), (onTop.Line, onTop.Code));
        Assert.Equal(("p\"G\"", 0), (topLast.Line, topLast.Code));
    }

    // A block of the frame that cannot take the focus, while the focus is on a field of the top page: the document of the
    // frame does not get the focus, so the press is refused with "no focus: <addr>", exit 1, and no key reaches either
    // document (the key logs of both are unchanged, the field of the top holds no text).
    [Fact]
    public async Task Press_WithAnAddressInAFrame_OnABlockThatTakesNoFocus_IsRefused_AndSendsNoKeyAsync()
    {
        const string s = "frames-edge-press-nofocus";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesPath)).Code);
        await ExpectAsync(s, "clicked css:#name", "act", "css:#name");
        await ExpectAsync(s, "frame #x " + Doc("x"), "frame", "#x");

        HostReply press = await AskAsync(s, "press", "a", "css:#box");
        HostReply inFrame = await AskAsync(s, "get", "css:#last");
        await ExpectAsync(s, "frame top " + Top, "frame", "top");
        HostReply onTop = await AskAsync(s, "get", "css:#last");
        HostReply topName = await AskAsync(s, "get", "css:#name");

        Assert.Equal(("no focus: css:#box", 1), (press.Line, press.Code));
        Assert.Equal(("p\"none\"", 0), (inFrame.Line, inFrame.Code));
        Assert.Equal(("p\"none\"", 0), (onTop.Line, onTop.Code));
        Assert.Equal(("p\"\"", 0), (topName.Line, topName.Code));
    }

    // A frame whose document makes the read of its focus fail (its hasFocus throws), with the focus on its field: a press
    // without an address is refused as a focus outside the frame, and one with an address as an element that does not
    // hold the focus, each exit 1, and no key reaches the frame.
    [Fact]
    public async Task Press_InAFrameWhoseFocusReadFails_IsRefused_AndSendsNoKeyAsync()
    {
        const string s = "frames-edge-press-odd";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesOddPath)).Code);
        await ExpectAsync(s, "frame #o " + Origin(_lab) + FixtureServer.FramesOddDocPath, "frame", "#o");
        await ExpectAsync(s, "clicked css:#name", "act", "css:#name");

        HostReply press = await AskAsync(s, "press", "q");
        HostReply pressOn = await AskAsync(s, "press", "q", "css:#name");
        HostReply last = await AskAsync(s, "get", "css:#last");
        HostReply name = await AskAsync(s, "get", "css:#name");

        Assert.Equal((OutsideIt, 1), (press.Line, press.Code));
        Assert.Equal(("no focus: css:#name", 1), (pressOn.Line, pressOn.Code));
        Assert.Equal(("p\"none\"", 0), (last.Line, last.Code));
        Assert.Equal(("p\"\"", 0), (name.Line, name.Code));
    }

    // ---- a frame element removed while it is looked for ----

    // The frame found first (its document never loads) is removed while the switch waits for its document, and a new
    // frame element of the same id comes 1 s after: the switch takes the new frame, never the one that went.
    [Fact]
    public async Task Frame_RemountedWhileLookedFor_IsTheNewFrameAsync()
    {
        const string s = "frames-edge-remount";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesRemountPath)).Code);
        await ExpectAsync(s, "clicked css:#remount", "act", "css:#remount");

        HostReply frame = await AskAsync(s, "frame", "#x");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #x " + Doc("remounted"), 0), (frame.Line, frame.Code));
        Assert.Equal(("p\"doc remounted\"", 0), (who.Line, who.Code));
    }

    // The frame found first is removed while the switch waits for its document, and none comes in its place: no frame
    // once the wait is over (about 5 s), and the tab stays at its top.
    [Fact]
    public async Task Frame_RemovedWhileLookedFor_IsNoFrameAfterTheWaitAsync()
    {
        const string s = "frames-edge-drop";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesRemountPath)).Code);
        await ExpectAsync(s, "clicked css:#drop", "act", "css:#drop");

        long began = TimeProvider.System.GetTimestamp();
        HostReply frame = await AskAsync(s, "frame", "#x");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("no frame #x", 1), (frame.Line, frame.Code));
        Assert.InRange(took, TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(20));
        Assert.Equal(("p\"remount\"", 0), (who.Line, who.Code));
    }

    // ---- a switch right after a navigation of the page ----

    // The page is sent to another page that holds an iframe#x of its own (the server holds the new document back the
    // time given), and the switch comes right after. Whatever frame the switch took, a read in it is of the new
    // document's frame, or says that the frame went: never the text of the top document, never the old frame's.
    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    [InlineData(1000)]
    public async Task Switch_RightAfterANavigation_NeverReadsTheTopOrTheOldFrameAsync(int hold)
    {
        for (int round = 0; round < 3; round++)
        {
            string s = string.Create(CultureInfo.InvariantCulture, $"frames-edge-race-{hold}-{round}");
            Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesRacePath + "?s=" + hold.ToString(CultureInfo.InvariantCulture))).Code);
            await ExpectAsync(s, "clicked css:#go", "act", "css:#go");

            HostReply frame = await AskAsync(s, "frame", "#x");
            HostReply who = await AskAsync(s, "get", "css:#who");

            string seen = "round " + round.ToString(CultureInfo.InvariantCulture) + ": " + frame.Line + " | " + who.Line;
            if (frame.Code is 1)
            {
                Assert.True(frame.Line is "no frame #x", seen);
                continue;
            }

            Assert.True(frame.Code is 0, seen);
            bool newFrame = who.Code is 0 && who.Line is "p\"doc new\"";
            bool gone = who.Code is 1 && who.Line is "frame gone: css:#who";
            Assert.True(newFrame || gone, seen);
        }
    }

    // ---- the commands that address no frame ----

    // The current frame went: frames, mark, net, errors and cache answer their own lines, exit 0, never the frame gone of
    // an address; frames says in its head that the current frame went.
    [Fact]
    public async Task Unaddressed_AfterTheCurrentFrameWent_AnswerTheirOwnLinesAsync()
    {
        const string s = "frames-edge-unaddressed";
        await GoneAsync(s);

        HostReply frames = await AskAsync(s, "frames");
        HostReply mark = await AskAsync(s, "mark");
        HostReply net = await AskAsync(s, "net", "*");
        HostReply errors = await AskAsync(s, "errors");
        HostReply cache = await AskAsync(s, "cache");
        HostReply get = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("0 frames, current frame gone", 0), (frames.Line, frames.Code));
        Assert.Equal(0, mark.Code);
        Assert.DoesNotContain("frame gone", mark.Line, StringComparison.Ordinal);
        Assert.Equal(0, net.Code);
        Assert.StartsWith("0 matches", net.Line, StringComparison.Ordinal);
        Assert.Equal(("0 console, 0 page errors since mark 1", 0), (errors.Line, errors.Code));
        Assert.Equal(0, cache.Code);
        Assert.StartsWith("build=", cache.Line, StringComparison.Ordinal);
        Assert.Equal(("frame gone: css:#who", 1), (get.Line, get.Code));
    }
}
