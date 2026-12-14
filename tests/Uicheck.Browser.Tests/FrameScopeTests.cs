using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The origin of a frame against the frames lab of the fixture, each test in a session of its own. A frame is on the
// origin of the page only when it and every frame that holds it are: a frame inside a frame of another origin is never
// looked in, so frame #<id> never matches it (no frame, exit 1), even when it is the frame attached last, and the list
// of the frames shows no id or name for it. A blob of the page takes the origin of the page: it is made current and read;
// an empty document with a fragment does not: it is refused as unreadable, and never read. A current frame that moves to
// another origin while a command waits for its element, or after a shot took its picture, answers frame cross-origin
// (exit 3) and gives nothing it read there: a shot leaves no picture. The shot judges the frame it took its picture in,
// never the frame current when it answers: another current frame changes nothing in its answer.
public sealed partial class FrameScopeTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // The words of the commands the shot probe runs.
    private static readonly string[] _who = ["css:#who"];
    private static readonly string[] _later = ["css:#later"];
    private static readonly string[] _none = [];
    private static readonly string[] _inner = ["#inner"];
    private static readonly string[] _away = ["css:#away"];
    private static readonly string[] _top = ["top"];

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<path>\S+) (?<w>\d+)x(?<h>\d+) tokens=(?<t>\d+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    // The other origin of the lab as an answer shows it: the same server under the name localhost, quoted.
    private string Far => "p\"http://localhost:" + _lab.Fixture.BaseAddress.Port.ToString(CultureInfo.InvariantCulture) + "\"";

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

    // A step that sets a test up and answers exit 0 with the line given. A step that answers a timeout (exit 4) is asked
    // again until the settle time is over: a frame lookup or a click that waited out its wait on a loaded machine changed
    // nothing, and the step is not what the test checks. Any other answer fails the test at once.
    private async Task SetUpAsync(string session, string line, params string[] command)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply reply;
        while (true)
        {
            reply = await AskAsync(session, command);
            if (reply.Code is not 4 || !reply.Line.StartsWith("timeout: ", StringComparison.Ordinal)
                || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.Equal((line, 0), (reply.Line, reply.Code));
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
            bool holds = whole ? frames.Line == text : frames.Line.Contains(text, StringComparison.Ordinal);
            if (holds || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.True(frames.Code is 0 && (whole ? frames.Line == text : frames.Line.Contains(text, StringComparison.Ordinal)), frames.Line);
        return frames.Line;
    }

    // ---- frames inside a frame of another origin ----

    // The list of the scope page once every frame of iframe#walled is there.
    private string ScopeFrames
    {
        get
        {
            return "6 frames: depth=1 id=p\"dup\" name=- " + Doc("mine")
                + "; depth=1 id=p\"walled\" name=- " + Far + FixtureServer.FramesWalledPath
                + "; depth=2 id=- name=- " + Far + FixtureServer.FramesDocPath + "theirs"
                + "; depth=2 id=- name=- " + Far + FixtureServer.FramesDocPath + "only"
                + "; depth=2 id=- name=- p\"about:\""
                + "; depth=2 id=- name=- about:blank";
        }
    }

    // The session on the scope page with every frame of iframe#walled attached.
    private async Task ScopeAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesScopePath)).Code);
        _ = await FramesUntilAsync(session, ScopeFrames, whole: true);
    }

    // The frames of a frame of another origin are listed after it with neither id nor name: those are text of its
    // document. The frames of the page show their id attribute and no name.
    [Fact]
    public async Task Frames_TheFramesOfAFrameOfAnotherOrigin_ShowNoIdAndNoNameAsync()
    {
        const string s = "frames-scope-list";

        await ScopeAsync(s);
        HostReply frames = await AskAsync(s, "frames");

        Assert.Equal((ScopeFrames, 0), (frames.Line, frames.Code));
    }

    // Two frame elements have the id: one of the page, and one inside the frame of another origin, attached last. The one
    // of the page is taken.
    [Fact]
    public async Task Frame_AnIdTwice_OneInsideAFrameOfAnotherOrigin_TakesTheOneOfThePageAsync()
    {
        const string s = "frames-scope-dup";
        await ScopeAsync(s);

        HostReply dup = await AskAsync(s, "frame", "#dup");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #dup " + Doc("mine"), 0), (dup.Line, dup.Code));
        Assert.Equal(("p\"doc mine\"", 0), (who.Line, who.Code));
    }

    // A frame element only a frame of another origin holds is never matched, whatever its document (one of the origin of
    // the page, its own text, none): no frame once the wait is over, and the tab stays at its top.
    [Theory]
    [InlineData("only")]
    [InlineData("inblank")]
    [InlineData("inempty")]
    public async Task Frame_AnIdOnlyInsideAFrameOfAnotherOrigin_IsNoFrameAsync(string id)
    {
        string s = "frames-scope-" + id;
        await ScopeAsync(s);

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("no frame #" + id, 1), (frame.Line, frame.Code));
        Assert.Equal(("p\"scope\"", 0), (who.Line, who.Code));
    }

    // ---- the name of a frame ----

    // The name shown is the name attribute of the frame element, never the name the frame's document gives itself: both
    // documents set window.name to "self" and navigate on; the element with a name attribute shows it, the one without
    // shows name=-.
    [Fact]
    public async Task Frames_ADocumentThatNamesItself_ShowsTheNameAttributeOfItsElementAsync()
    {
        const string s = "frames-list-named";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesNamedPath)).Code);
        string line = "2 frames: depth=1 id=p\"r\" name=p\"rn\" " + Doc("renamed") + "; depth=1 id=p\"r2\" name=- " + Doc("renamed");

        string frames = await FramesUntilAsync(s, line, whole: true);
        await ExpectAsync(s, "frame #r " + Doc("renamed"), "frame", "#r");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(line, frames);
        Assert.Equal(("p\"doc renamed\"", 0), (who.Line, who.Code));
    }

    // ---- documents that take the origin of the page ----

    // A frame of a blob the page made is on the origin of the page: it is made current and read.
    [Theory]
    [InlineData(FixtureServer.FramesInheritPath, "blob", "p\"blob\"")]
    public async Task Frame_ADocumentThatTakesTheOriginOfThePage_IsCurrentAndReadAsync(string path, string id, string shown)
    {
        string s = "frames-inherit-" + id;
        Assert.Equal(0, (await AskAsync(s, "open", path)).Code);
        _ = await FramesUntilAsync(s, "1 frame: ");

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await ReadUntilAsync(s, "css:#who", shown);

        Assert.True(frame.Code is 0, frame.Line);
        Assert.StartsWith("frame #" + id + " ", frame.Line, StringComparison.Ordinal);
        Assert.Equal((shown, 0), (who.Line, who.Code));
    }

    // The session on the hashed page with both frames attached. Nothing of these tests is ever read inside iframe#hashed:
    // the driver gets no script context for its document, and a read there never ends.
    private async Task HashedAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesHashedPath)).Code);
        _ = await FramesUntilAsync(session, "2 frames: ");
    }

    // A frame of about:blank with a fragment is refused as a frame the tool cannot read, exit 3, and the tab stays at its
    // top.
    [Fact]
    public async Task Frame_AnEmptyDocumentWithAFragment_IsRefusedAsUnreadableAsync()
    {
        const string s = "frames-hashed-refused";
        await HashedAsync(s);

        HostReply frame = await AskAsync(s, "frame", "#hashed");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #hashed unreadable", 3), (frame.Line, frame.Code));
        Assert.Equal(("p\"hashed\"", 0), (who.Line, who.Code));
    }

    // A page that also holds that frame: the lookup of another frame never waits on it, and answers at once, exit 0.
    [Fact]
    public async Task Frame_NextToAnEmptyDocumentWithAFragment_IsFoundAtOnceAsync()
    {
        const string s = "frames-hashed-plain";
        await HashedAsync(s);

        // The control, in this run and under this load: an id that is nowhere is looked for the whole element wait, with
        // the same unreadable frame on the page. A lookup that is found at once takes under half of it; one that waited
        // on the frame takes as long as the control and fails.
        long controlBegan = TimeProvider.System.GetTimestamp();
        HostReply nowhere = await AskAsync(s, "frame", "#nowhere");
        TimeSpan control = TimeProvider.System.GetElapsedTime(controlBegan);
        Assert.True(nowhere.Code is 1 or 4 && control >= AddressResolver.ElementWait - TimeSpan.FromMilliseconds(500),
            $"the control frame #nowhere took {control}, exit {nowhere.Code.ToString(CultureInfo.InvariantCulture)}: {nowhere.Line}");

        long began = TimeProvider.System.GetTimestamp();
        HostReply frame = await AskAsync(s, "frame", "#plain");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #plain " + Doc("plain"), 0), (frame.Line, frame.Code));
        Assert.True(took < control / 2, $"frame #plain took {took}, not under half of the control {control}");
        Assert.Equal(("p\"doc plain\"", 0), (who.Line, who.Code));
    }

    // Asks get of an address until it answers the text given, or the settle time is over: the page writes the document of
    // about:blank#x once it loaded.
    private async Task<HostReply> ReadUntilAsync(string session, string address, string text)
    {
        long began = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply reply = await AskAsync(session, "get", address);
            if (reply.Line == text || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                return reply;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }

    // ---- a frame that moves to another origin during a command ----

    // The session on the move page, in iframe#m, whose document moves to another origin 1 s after the click on #later.
    private async Task MovingAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesMovePath)).Code);
        await SetUpAsync(session, "frame #m " + Origin(_lab) + FixtureServer.FramesMoverPath, "frame", "#m");
        await SetUpAsync(session, "clicked css:#later", "act", "css:#later");
    }

    // A command waits for an element only the document of the other origin has: the frame moves meanwhile, and the
    // command answers frame cross-origin, exit 3: a read gives nothing of what it found there, a write never acts.
    [Theory]
    [InlineData("get")]
    [InlineData("tree")]
    [InlineData("shot")]
    [InlineData("act")]
    public async Task CrossOrigin_TheFrameMovesWhileTheCommandWaits_AnswersExitThreeAsync(string command)
    {
        string s = "frames-move-" + command;
        await MovingAsync(s);

        HostReply reply = await AskAsync(s, command, "css:#there");
        string frames = await FramesUntilAsync(s, FixtureServer.FramesElsewherePath);
        HostReply again = await AskAsync(s, "get", "css:#who");
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesMovePath, "frame", "top");
        HostReply top = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame cross-origin: css:#there", 3), (reply.Line, reply.Code));
        Assert.Equal("1 frame: depth=1 id=p\"m\" name=p\"mn\" " + Far + FixtureServer.FramesElsewherePath + " current", frames);
        Assert.Equal(("frame cross-origin: css:#who", 3), (again.Line, again.Code));
        Assert.Equal(("p\"move\"", 0), (top.Line, top.Code));
    }

    // A shot refused that way writes no picture to the out folder of the session; a shot of the frame before it does.
    [Fact]
    public async Task CrossOrigin_AShotWhileTheFrameMoves_WritesNoPictureAsync()
    {
        const string s = "frames-move-shot-file";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesMovePath)).Code);
        await SetUpAsync(s, "frame #m " + Origin(_lab) + FixtureServer.FramesMoverPath, "frame", "#m");
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        HostReply first = await AskAsync(s, "shot", "css:#who");
        int before = Pictures(pictures);
        await SetUpAsync(s, "clicked css:#later", "act", "css:#later");

        HostReply shot = await AskAsync(s, "shot", "css:#there");

        Assert.Equal(0, first.Code);
        Assert.Equal(1, before);
        Assert.Equal(("frame cross-origin: css:#there", 3), (shot.Line, shot.Code));
        Assert.Equal(1, Pictures(pictures));
    }

    // The frame moves to another origin after the shot took its picture, before the shot answers: the answer is frame
    // cross-origin, exit 3, and the picture is never written to the out folder of the session.
    [Fact]
    public async Task CrossOrigin_TheFrameMovesAfterThePicture_WritesNoPictureAsync()
    {
        const string s = "frames-move-shot-late";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesMovePath)).Code);
        await SetUpAsync(s, "frame #m " + Origin(_lab) + FixtureServer.FramesMoverPath, "frame", "#m");
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await MoveAsync(session, token));
            return await shot.RunAsync(session, _who, cancellationToken);
        };

        HostReply reply = await AskAsync(s, "__probe");

        Assert.Equal(("frame cross-origin: css:#who", 3), (reply.Line, reply.Code));
        Assert.Equal(0, Pictures(pictures));
    }

    // Clicks #later in the current frame of the session and waits until the list of the frames shows it on the other
    // origin, with the commands of the host run inside the shot.
    private async Task MoveAsync(HostSession session, CancellationToken cancellationToken)
    {
        Answer clicked = await new ActCommand(_lab.Browser).RunAsync(session, _later, cancellationToken);
        Assert.Equal(("clicked css:#later", ExitCode.Ok), (clicked.Line, clicked.Code));
        await ListUntilAsync(session, FixtureServer.FramesElsewherePath, cancellationToken);
    }

    // Asks for the list of the frames, with the commands of the host run inside the shot, until it holds the text given;
    // the test fails when it does not in time.
    private async Task ListUntilAsync(HostSession session, string text, CancellationToken cancellationToken)
    {
        FramesCommand frames = new(_lab.Browser);
        long began = TimeProvider.System.GetTimestamp();
        Answer list;
        while (true)
        {
            list = await frames.RunAsync(session, _none, cancellationToken);
            if (list.Line.Contains(text, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, cancellationToken);
        }

        Assert.Contains(text, list.Line, StringComparison.Ordinal);
    }

    // The current frame of the session is no longer the frame of the shot when the shot answers: iframe#inner is made
    // current and moves to another origin after the picture of #who was taken in iframe#outer. The frame of the picture
    // is still on the origin of the page: the shot answers its picture, exit 0, and writes it once to the out folder of
    // the session.
    [Fact]
    public async Task CrossOrigin_AnotherFrameCurrentAndMovedAfterThePicture_WritesThePictureAsync()
    {
        const string s = "frames-shot-other-current";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesNestPath)).Code);
        await SetUpAsync(s, "frame #outer " + Origin(_lab) + FixtureServer.FramesOuterPath, "frame", "#outer");
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await InnerAwayAsync(session, token));
            return await shot.RunAsync(session, _who, cancellationToken);
        };

        HostReply reply = await AskAsync(s, "__probe");

        Assert.True(reply.Code is 0, reply.Line);
        Match match = ShotLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        Assert.StartsWith(pictures, match.Groups["path"].Value, StringComparison.Ordinal);
        Assert.True(File.Exists(match.Groups["path"].Value), reply.Line);
        Assert.Equal(1, Pictures(pictures));
    }

    // Makes iframe#inner current and sends it to the document "away" on the other origin, with the commands of the host
    // run inside the shot, and waits until the list of the frames shows it there.
    private async Task InnerAwayAsync(HostSession session, CancellationToken cancellationToken)
    {
        Answer inner = await new FrameCommand(_lab.Browser).RunAsync(session, _inner, cancellationToken);
        Assert.Equal(("frame #inner " + Doc("deep"), ExitCode.Ok), (inner.Line, inner.Code));
        Answer clicked = await new ActCommand(_lab.Browser).RunAsync(session, _away, cancellationToken);
        Assert.Equal(("clicked css:#away", ExitCode.Ok), (clicked.Line, clicked.Code));
        await ListUntilAsync(session, FixtureServer.FramesDocPath + "away", cancellationToken);
    }

    // The frame of the shot moves to another origin after the picture was taken, and the current frame of the session
    // goes back to the top of the page before the shot answers: the frame of the picture decides, so the answer is frame
    // cross-origin, exit 3, and the picture is never written to the out folder of the session.
    [Fact]
    public async Task CrossOrigin_TheFrameMovesAndTheTopIsCurrentAfterThePicture_WritesNoPictureAsync()
    {
        const string s = "frames-move-shot-top";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesMovePath)).Code);
        await SetUpAsync(s, "frame #m " + Origin(_lab) + FixtureServer.FramesMoverPath, "frame", "#m");
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await MoveAndTopAsync(session, token));
            return await shot.RunAsync(session, _who, cancellationToken);
        };

        HostReply reply = await AskAsync(s, "__probe");

        Assert.Equal(("frame cross-origin: css:#who", 3), (reply.Line, reply.Code));
        Assert.Equal(0, Pictures(pictures));
    }

    // Moves the current frame to the other origin (MoveAsync), then makes the top of the page current, with the commands
    // of the host run inside the shot.
    private async Task MoveAndTopAsync(HostSession session, CancellationToken cancellationToken)
    {
        await MoveAsync(session, cancellationToken);
        Answer top = await new FrameCommand(_lab.Browser).RunAsync(session, _top, cancellationToken);
        Assert.True(top.Code is ExitCode.Ok && top.Line.StartsWith("frame top ", StringComparison.Ordinal), top.Line);
    }

    private static int Pictures(string directory) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory, "*.png", SearchOption.AllDirectories).Length : 0;

    // ---- a frame whose document keeps the page busy ----

    // The session on the busy page, in iframe#b, whose document now starts to keep the main thread busy (300 ms after
    // the click on the button given).
    private async Task BusyAsync(string session, string button)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesBusyPath)).Code);
        _ = await FramesUntilAsync(session, "/doc/inb");
        await SetUpAsync(session, "frame #b " + Origin(_lab) + FixtureServer.FramesBusyDocPath, "frame", "#b");
        await ExpectAsync(session, "clicked css:#" + button, "act", "css:#" + button);
    }

    // The frames are busy for 3 s, within the wait of the lookup: a frame inside the busy one is found once they answer,
    // exit 0.
    [Fact]
    public async Task Frame_InsideAFrameBusyForAWhile_IsFoundOnceItAnswersAsync()
    {
        const string s = "frames-busy-found";
        await BusyAsync(s, "block");

        HostReply frame = await AskAsync(s, "frame", "#inb");

        Assert.Equal(("frame #inb " + Doc("inb"), 0), (frame.Line, frame.Code));
        Assert.Equal(("p\"doc inb\"", 0), Reply(await AskAsync(s, "get", "css:#who")));
    }

    // The frames are busy for 3 s, within the wait: an id that is nowhere answers no frame from a pass that read every
    // frame, once they answer.
    [Fact]
    public async Task Frame_AnIdThatIsNowhere_WhileTheFramesAreBusyForAWhile_IsNoFrameAsync()
    {
        const string s = "frames-busy-none";
        await BusyAsync(s, "block");

        HostReply frame = await AskAsync(s, "frame", "#nowhere");

        Assert.Equal(("no frame #nowhere", 1), (frame.Line, frame.Code));
    }

    // The frames are busy for 8 s, past the wait: no pass reads every frame, so the lookup cannot say there is none; it
    // answers its timeout, exit 4, never no frame.
    [Fact]
    public async Task Frame_AnIdThatIsNowhere_WhileTheFramesAreBusyPastTheWait_IsATimeoutAsync()
    {
        const string s = "frames-busy-frozen";
        await BusyAsync(s, "freeze");

        HostReply frame = await AskAsync(s, "frame", "#nowhere");

        Assert.Equal(("timeout: frame", 4), (frame.Line, frame.Code));
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);
}
