using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The check of a frame against pages whose own script lies about the documents of their frames, and the time a refusal
// takes, against the frames lab of the fixture, each test in a session of its own. The check asks the browser for the
// origin of each document, never the script of the page: a page that makes contentDocument of its iframes give its own
// document still has its sandboxed frame and its frame of another origin that emptied itself refused as cross-origin
// (exit 3); a page that replaces its list of frames, or gives a window of its frames a false frame element, never has
// the sandboxed document of its embed looked in (no frame, exit 1, and the list of the frames shows no id or name of the
// frame it holds); the tab stays at its top. The frames of the origin of such a page stay readable. A frame the tool may not
// read is refused without a wait for its document: a frame of another origin or a sandboxed one whose document never
// loads, an empty document with a fragment and a sandboxed frame without scripts answer well before the wait of an
// address (AddressResolver.ElementWait) is over.
public sealed class FrameReachLieTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // Half the wait of an address: a refusal quicker than that never waited the wait out.
    private static readonly TimeSpan _half = AddressResolver.ElementWait / 2;

    // The most tries of a refusal: the first and two more.
    private const int Tries = 3;

    private readonly LabHost _lab = fixture.Lab;

    private string Doc(string name) => Origin(_lab) + FixtureServer.FramesDocPath + name;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // A command and the time it took.
    private async Task<(HostReply Reply, TimeSpan Took)> TimedAsync(string session, params string[] command)
    {
        long began = TimeProvider.System.GetTimestamp();
        HostReply reply = await AskAsync(session, command);
        return (reply, TimeProvider.System.GetElapsedTime(began));
    }

    // Asserts that the frame command given answers its refusal, the line and exit code given, without waiting out the
    // wait of an address. The command is sent up to three times, each try giving the same refusal, until one try takes
    // less than half the wait: a burst of load on the machine slows one try, not every one. A refusal that waits the wait
    // out takes the whole wait on every try, so no try passes and the test fails with the time of each.
    private async Task AssertPromptAsync(string session, string[] command, string line, int code)
    {
        List<TimeSpan> took = [];
        for (int index = 0; index < Tries; index++)
        {
            (HostReply reply, TimeSpan time) = await TimedAsync(session, command);
            Assert.Equal((line, code), (reply.Line, reply.Code));
            took.Add(time);
            if (time < _half)
            {
                return;
            }
        }

        Assert.Fail($"no try under {_half}: {string.Join(", ", took.Select(time => $"{time}"))}");
    }

    // Opens the page at the path given and asks for the list of the frames until it holds every text given; the test
    // fails when it does not in time.
    private async Task OpenUntilAsync(string session, string path, params string[] texts)
    {
        Assert.Equal(0, (await AskAsync(session, "open", path)).Code);
        long began = TimeProvider.System.GetTimestamp();
        HostReply frames;
        while (true)
        {
            frames = await AskAsync(session, "frames");
            if (Holds(frames) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.True(Holds(frames), frames.Line);

        bool Holds(HostReply listed) => listed.Code is 0 && texts.All(text => listed.Line.Contains(text, StringComparison.Ordinal));
    }

    // The texts of the list of the frames once each lying page is ready: the frame #liar is there with the document the
    // lie is about, the frame of the embed holds its frame, and on the page of the false frame element the decoy loaded.
    private string[] Ready(string page)
    {
        return page switch
        {
            "liar" => ["3 frames: ", Doc("liar")],
            "liar-frames" => ["2 frames: ", Origin(_lab) + FixtureServer.FramesCspHolderPath, "depth=2 "],
            "liar-element" => ["3 frames: ", Origin(_lab) + FixtureServer.FramesCspHolderPath, "depth=2 ", Doc("decoy")],
            _ => ["1 frame: depth=1 id=p\"liar\" name=- about:blank"],
        };
    }

    // A sandboxed iframe whose holder makes contentDocument give its own document, and a frame of another origin that
    // emptied itself under the same lie: each is refused as cross-origin, exit 3, well before the wait is over, and the
    // tab stays at its top.
    [Theory]
    [InlineData("liar", FixtureServer.FramesLiarPath, "p\"liar\"")]
    [InlineData("liar-blank", FixtureServer.FramesLiarBlankPath, "p\"liar blank\"")]
    public async Task Frame_AFrameWhosePageLiesAboutItsDocument_IsRefusedAsCrossOriginAsync(string page, string path, string top)
    {
        string s = "frames-lie-" + page;
        await OpenUntilAsync(s, path, Ready(page));

        await AssertPromptAsync(s, ["frame", "#liar"], "frame #liar cross-origin", 3);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal((top, 0), (who.Line, who.Code));
    }

    // The sandboxed document of an embed, which lies about the document of its own frame, held by a page that replaces
    // its list of frames with one whose window names the embed, or that makes a window of its frames name the embed as
    // its frame element: the document of the embed is never looked in, so the frame it holds is no frame, exit 1, and
    // the list of the frames shows neither its id nor its name; the tab stays at its top.
    [Theory]
    [InlineData("liar-frames", FixtureServer.FramesLiarFramesPath, "p\"liar frames\"")]
    [InlineData("liar-element", FixtureServer.FramesLiarElementPath, "p\"liar element\"")]
    public async Task Frame_AFrameInAnEmbedWhosePageLiesAboutItsDocument_IsNoFrameAsync(string page, string path, string top)
    {
        string s = "frames-lie-" + page;
        await OpenUntilAsync(s, path, Ready(page));

        HostReply frames = await AskAsync(s, "frames");
        HostReply frame = await AskAsync(s, "frame", "#liar");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("no frame #liar", 1), (frame.Line, frame.Code));
        Assert.Equal((top, 0), (who.Line, who.Code));
        Assert.Equal(0, frames.Code);
        Assert.Contains("depth=1 id=p\"holder\" name=- " + Origin(_lab) + FixtureServer.FramesCspHolderPath, frames.Line, StringComparison.Ordinal);
        Assert.True(frames.Line.Contains("depth=2 id=- name=- p\"about:\"", StringComparison.Ordinal), frames.Line);
        Assert.DoesNotContain("\"liar\"", frames.Line, StringComparison.Ordinal);
    }

    // On the page that lies about contentDocument, a plain frame of the origin and a frame of its own text stay readable:
    // made current and read, exit 0.
    [Theory]
    [InlineData("truth", "p\"doc truth\"")]
    [InlineData("plainsrc", "p\"plain srcdoc\"")]
    public async Task Frame_AFrameOfTheOriginOnALyingPage_IsCurrentAndReadAsync(string id, string shown)
    {
        string s = "frames-lie-ok-" + id;
        await OpenUntilAsync(s, FixtureServer.FramesLiarPath, Ready("liar"));
        string url = id is "truth" ? Doc("truth") : "p\"about:\"";

        HostReply frame = await AskAsync(s, "frame", "#" + id);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #" + id + " " + url, 0), (frame.Line, frame.Code));
        Assert.Equal((shown, 0), (who.Line, who.Code));
    }

    // A frame the tool may not read is refused before its document loads: a frame of another origin and a sandboxed one
    // whose documents never load, and an empty document with a fragment, whose load the driver never tells. Each answers
    // its refusal, exit 3, well before the wait is over; the tab stays at its top.
    [Theory]
    [InlineData(FixtureServer.FramesUnloadedPath, "farhang", "cross-origin", "p\"unloaded\"")]
    [InlineData(FixtureServer.FramesUnloadedPath, "sbhang", "cross-origin", "p\"unloaded\"")]
    [InlineData(FixtureServer.FramesHashedPath, "hashed", "unreadable", "p\"hashed\"")]
    public async Task Frame_AFrameTheToolMayNotReadWhoseDocumentNeverLoads_IsRefusedAtOnceAsync(string path, string id, string refusal, string top)
    {
        string s = "frames-lie-unloaded-" + id;
        await OpenUntilAsync(s, path, "2 frames: ");

        await AssertPromptAsync(s, ["frame", "#" + id], "frame #" + id + " " + refusal, 3);
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal((top, 0), (who.Line, who.Code));
    }

    // A sandboxed frame without allow-scripts (its own text, a document of the origin, one inside a frame of the origin,
    // one that holds frames) and a document the server sandboxes: the browser answers the check in each, and each is
    // refused as cross-origin, exit 3, well before the wait is over, never with a timeout.
    [Theory]
    [InlineData("sbsrc")]
    [InlineData("sbsame")]
    [InlineData("sbnest")]
    [InlineData("sbinner")]
    [InlineData("csp")]
    public async Task Frame_ASandboxedFrame_IsRefusedAsCrossOriginAtOnceAsync(string id)
    {
        string s = "frames-lie-sandbox-" + id;
        await OpenUntilAsync(s, FixtureServer.FramesSandboxPath, "10 frames: ", FixtureServer.FramesDocPath + "plaininner", FixtureServer.FramesDocPath + "deep");

        await AssertPromptAsync(s, ["frame", "#" + id], "frame #" + id + " cross-origin", 3);
    }

    // A document of the origin whose own script makes window.origin and self say "null", as a document on an opaque
    // origin would: the engine of the check runs in the isolated world of the frame, where that script changes nothing,
    // so the frame stays readable, made current and read, exit 0. (Were the engine run in the world of the page, it
    // would read "null" and refuse the frame as cross-origin.)
    [Fact]
    public async Task Frame_ADocumentThatLiesAboutItsOwnOrigin_IsReadByTheBrowsersOriginAsync()
    {
        const string s = "frames-lie-self";
        await OpenUntilAsync(s, FixtureServer.FramesSelfLiePath, "1 frame: depth=1 id=p\"selfie\" name=- " + Origin(_lab) + FixtureServer.FramesSelfLiarPath);

        HostReply frame = await AskAsync(s, "frame", "#selfie");
        HostReply who = await AskAsync(s, "get", "css:#who");

        Assert.Equal(("frame #selfie " + Origin(_lab) + FixtureServer.FramesSelfLiarPath, 0), (frame.Line, frame.Code));
        Assert.Equal(("p\"self liar\"", 0), (who.Line, who.Code));
    }
}
