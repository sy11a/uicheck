using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The checks of a frame around a read, against the frames lab of the fixture, each test in a session of its own. A
// command in a frame reads only from the document its checks before and after the read both saw: a frame that loads
// another document between them (one of another origin and back to the same URL, or the same URL again) answers frame
// cross-origin, exit 3, and gives nothing it read: find no matches, get no value, tree no references, shot no picture,
// press no key. A navigation before the first of those checks (while the element is waited for) is read as before. The
// current frame of the session is the real frame behind a proxy (HookedFrame) that runs a step of the test at a given
// ask of the check, so the order is fixed, never a race. The steps click in the frame of the trip page and wait until
// the frame shows that it loaded another document (#loads counts the documents it loaded), with the commands of the host
// run inside the command under test.
public sealed class FrameSealFlowTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private string Doc(string name) => Origin(_lab) + FixtureServer.FramesDocPath + name;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    private async Task ExpectAsync(string session, string line, params string[] command)
    {
        HostReply reply = await AskAsync(session, command);
        Assert.Equal((line, 0), (reply.Line, reply.Code));
    }

    // The session on the trip page, in iframe#t, whose first document is loaded (#loads shows 1).
    private async Task InTripAsync(string session)
    {
        Assert.Equal(0, (await AskAsync(session, "open", FixtureServer.FramesTripPath)).Code);
        await ExpectAsync(session, "frame #t " + Origin(_lab) + FixtureServer.FramesTripperPath, "frame", "#t");
        await ExpectAsync(session, "p\"1\"", "get", "css:#loads");
    }

    // The command of the name given, with the browser of the lab.
    private BrowserCommand Command(string name)
    {
        return name switch
        {
            "find" => new FindCommand(_lab.Browser),
            "get" => new GetCommand(_lab.Browser),
            "tree" => new TreeCommand(_lab.Browser),
            "shot" => new ShotCommand(_lab.Browser),
            "press" => new PressCommand(_lab.Browser),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such command"),
        };
    }

    // Runs a command of the session in its current frame behind the proxy, with the steps the test sets on the proxy; the
    // real frame is current again afterwards. The proxy goes to the box.
    private void Probe(string command, string[] args, Action<HostSession, HookedFrame> set, StrongBox<HookedFrame?> seen)
    {
        _lab.Probe = async (session, cancellationToken) =>
        {
            TabList tabs = ((SessionBrowser)session.Browser!).Tabs;
            Tab tab = tabs.Current!;
            IFrame real = tabs.FrameOf(tab) ?? throw new InvalidOperationException("no current frame");
            (IFrame frame, HookedFrame hooks) = HookedFrame.Wrap(real);
            set(session, hooks);
            seen.Value = hooks;
            Assert.True(tabs.SetFrame(tab, frame));
            try
            {
                return await Command(command).RunAsync(session, args, cancellationToken);
            }
            finally
            {
                _ = tabs.SetFrame(tab, real);
            }
        };
    }

    // Clicks the button of the frame given (#trip: to the other origin and back; #again: the same URL again) and waits
    // until the frame shows the document it loaded then: the second the frame loaded.
    private async Task MoveAsync(HostSession session, string button, CancellationToken cancellationToken)
    {
        Answer clicked = await new ActCommand(_lab.Browser).RunAsync(session, ["css:#" + button], cancellationToken);
        Assert.Equal(("clicked css:#" + button, ExitCode.Ok), (clicked.Line, clicked.Code));
        GetCommand get = new(_lab.Browser);
        long began = TimeProvider.System.GetTimestamp();
        Answer loads;
        while (true)
        {
            loads = await get.RunAsync(session, ["css:#loads"], cancellationToken);
            if (loads.Line is "p\"2\"" || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, cancellationToken);
        }

        Assert.Equal(("p\"2\"", ExitCode.Ok), (loads.Line, loads.Code));
    }

    private static int Pictures(string directory) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory, "*.png", SearchOption.AllDirectories).Length : 0;

    // The ask of the check after which the frame loads another document: the first check of the command's own seal
    // around its read (find resolves no address before it; get, tree and shot resolve their address first, with a seal
    // of its own).
    private static int MarkBeforeTheRead(string command) => command is "find" ? 1 : 2;

    // The frame loads another document (to the other origin and back to its URL, or its URL again) between the check
    // before the read and the read: frame cross-origin, exit 3; no value, no matches, no references, no picture. The
    // frame is read by the next command.
    [Theory]
    [InlineData("find", "Again", "trip")]
    [InlineData("get", "css:#who", "trip")]
    [InlineData("tree", "css:#who", "trip")]
    [InlineData("shot", "css:#who", "trip")]
    [InlineData("find", "Again", "again")]
    [InlineData("get", "css:#who", "again")]
    [InlineData("tree", "css:#who", "again")]
    [InlineData("shot", "css:#who", "again")]
    public async Task Read_TheFrameLoadsAnotherDocumentAfterTheCheckBeforeTheRead_AnswersCrossOriginAsync(
        string command,
        string address,
        string move)
    {
        string s = "seal-" + command + "-" + move;
        await InTripAsync(s);
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        StrongBox<HookedFrame?> seen = new();
        Probe(
            command,
            [address],
            (session, hooks) => hooks.After(
                "mark",
                MarkBeforeTheRead(command),
                async () => await MoveAsync(session, move, TestContext.Current.CancellationToken)),
            seen);

        HostReply reply = await AskAsync(s, "__probe");
        HostReply after = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame cross-origin: " + address, 3), (reply.Line, reply.Code));
        Assert.Equal(1, seen.Value!.Ran);
        Assert.Equal(0, Pictures(pictures));
        Assert.Equal(("p\"tripper\"", 0), (after.Line, after.Code));
    }

    // The same commands in a frame that keeps its document: read, exit 0.
    [Theory]
    [InlineData("find", "Again")]
    [InlineData("get", "css:#who")]
    [InlineData("tree", "css:#who")]
    [InlineData("shot", "css:#who")]
    public async Task Read_AFrameThatKeepsItsDocument_IsReadAsync(string command, string address)
    {
        string s = "seal-kept-" + command;
        await InTripAsync(s);
        StrongBox<HookedFrame?> seen = new();
        Probe(command, [address], (_, _) => { }, seen);

        HostReply reply = await AskAsync(s, "__probe");

        Assert.True(reply.Code is 0, reply.Line);
        Assert.NotEmpty(seen.Value!.Words);
    }

    // The frame goes to the document "next" of the origin while get waits for an element only that document has: after
    // the address was resolved and before the check before the read. The element of the new document is read, exit 0.
    [Fact]
    public async Task Get_ANavigationWhileTheElementIsWaitedFor_IsReadAsBeforeAsync()
    {
        const string s = "seal-wait-get";
        await InTripAsync(s);
        StrongBox<HookedFrame?> seen = new();
        Probe(
            "get",
            ["css:#who:has-text(\"doc next\")"],
            (session, hooks) => hooks.After(
                "held",
                1,
                async () =>
                {
                    Answer clicked = await new ActCommand(_lab.Browser).RunAsync(session, ["css:#later"], TestContext.Current.CancellationToken);
                    Assert.Equal(("clicked css:#later", ExitCode.Ok), (clicked.Line, clicked.Code));
                }),
            seen);

        HostReply reply = await AskAsync(s, "__probe");

        Assert.Equal(("p\"doc next\"", 0), (reply.Line, reply.Code));
        Assert.Equal(1, seen.Value!.Ran);
    }

    // press without an address: the frame loads its URL again after the focus was read and before the check after it.
    // Frame cross-origin, exit 3, and no key goes anywhere: neither the frame nor the top page saw a keydown.
    [Fact]
    public async Task Press_AFrameReloadedAfterTheFocusWasRead_SendsNoKeyAsync()
    {
        const string s = "seal-press";
        await InTripAsync(s);
        await ExpectAsync(s, "clicked css:#name", "act", "css:#name");
        StrongBox<HookedFrame?> seen = new();
        Probe(
            "press",
            ["b"],
            (session, hooks) => hooks.Before("held", 1, async () => await MoveAsync(session, "again", TestContext.Current.CancellationToken)),
            seen);

        HostReply reply = await AskAsync(s, "__probe");
        HostReply frameLast = await AskAsync(s, "get", "css:#last");

        Assert.Equal(("frame cross-origin: press", 3), (reply.Line, reply.Code));
        Assert.Equal(1, seen.Value!.Ran);
        Assert.Equal(("p\"none\"", 0), (frameLast.Line, frameLast.Code));
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesTripPath, "frame", "top");
        await ExpectAsync(s, "p\"trip\"", "get", "css:#who");
    }

    // The frame of a shot loads another document after the picture, from the hook at the end of the work of the shot:
    // frame cross-origin, exit 3, and no picture is written.
    [Theory]
    [InlineData("trip")]
    [InlineData("again")]
    public async Task Shot_TheFrameLoadsAnotherDocumentAfterThePicture_WritesNoPictureAsync(string move)
    {
        string s = "seal-shot-done-" + move;
        await InTripAsync(s);
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        string[] who = ["css:#who"];
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await MoveAsync(session, move, token));
            return await shot.RunAsync(session, who, cancellationToken);
        };

        HostReply reply = await AskAsync(s, "__probe");

        Assert.Equal(("frame cross-origin: css:#who", 3), (reply.Line, reply.Code));
        Assert.Equal(0, Pictures(pictures));
    }

    // Names that say fence on the page and in the frame (an element with the id fence, a frame named fence) leave the
    // check alone: the frame, and the frame named fence inside it, are read.
    [Fact]
    public async Task Frame_ThePageAndTheFrameNameAFence_IsStillReadAsync()
    {
        const string s = "seal-fence-names";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesFencePath)).Code);

        await ExpectAsync(s, "frame #fx " + Origin(_lab) + FixtureServer.FramesFenceDocPath, "frame", "#fx");
        await ExpectAsync(s, "p\"fence doc\"", "get", "css:#who");
        await ExpectAsync(s, "frame #inner " + Doc("fenceinner"), "frame", "#inner");
        await ExpectAsync(s, "p\"doc fenceinner\"", "get", "css:#who");
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesFencePath, "frame", "top");
        await ExpectAsync(s, "frame #fencing " + Doc("fenceling"), "frame", "#fencing");
        await ExpectAsync(s, "p\"doc fenceling\"", "get", "css:#who");
    }

    // The browser of the lab loads no document in a fenced frame a page makes: a config of its own is refused, and the
    // list of the frames shows the plain frame of the page alone. A fenced frame never reaches the tool as a frame.
    [Fact]
    public async Task Frames_AFencedFrameOfThePage_IsNoFrameAsync()
    {
        const string s = "seal-fenced";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.FramesFencedPath)).Code);
        await ExpectAsync(s, "frame #plain " + Doc("plain"), "frame", "#plain");
        await ExpectAsync(s, "frame top " + Origin(_lab) + FixtureServer.FramesFencedPath, "frame", "top");
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        HostReply tried = await AskAsync(s, "get", "css:#tried");
        HostReply frames = await AskAsync(s, "frames");

        Assert.StartsWith("p\"ctor refused", tried.Line, StringComparison.Ordinal);
        Assert.Equal(("1 frame: depth=1 id=p\"plain\" name=- " + Doc("plain"), 0), (frames.Line, frames.Code));
    }
}
