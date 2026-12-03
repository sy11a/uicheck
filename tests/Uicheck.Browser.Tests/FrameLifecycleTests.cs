using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The current frame across the life of a session and with a layer, each test in a lab of its own: a restart of the page
// and a clear of the cache come back on the top of the page; a frame name of the layer is the frame of the selector the
// layer gives, looked for in every frame, and a name the layer does not know answers at once; after a new document the
// site loaded, the name finds the frame of the new document.
public sealed class FrameLifecycleTests
{
    private static string Doc(LabHost lab, string name) => Origin(lab) + FixtureServer.FramesDocPath + name;

    // The session on the top page of the frames lab, switched into iframe#x.
    private static async Task IntoFrameAsync(LabHost lab, string session)
    {
        Assert.Equal(0, (await AskAsync(lab, session, "open", FixtureServer.FramesPath)).Code);
        HostReply frame = await AskAsync(lab, session, "frame", "#x");
        Assert.Equal(("frame #x " + Doc(lab, "x"), 0), (frame.Line, frame.Code));
        Assert.Equal("p\"doc x\"", Own((await AskAsync(lab, session, "get", "css:#who")).Line));
    }

    [Fact]
    public async Task PageRestart_ComesBackOnTheTopAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        const string s = "frames-page-restart";
        await IntoFrameAsync(lab, s);

        Assert.Equal("page gone", (await AskAsync(lab, s, "__page-gone")).Line);
        HostReply get = await AskAsync(lab, s, "get", "css:#who");
        HostReply frames = await AskAsync(lab, s, "frames");

        Assert.Equal(("page restarted: reopened " + Origin(lab) + FixtureServer.FramesPath + ", marks lost; p\"top\"", 0), (get.Line, get.Code));
        Assert.Equal("1 frame: depth=1 id=p\"x\" name=p\"xn\" " + Doc(lab, "x"), frames.Line);
    }

    [Fact]
    public async Task CacheClear_ComesBackOnTheTopAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        const string s = "frames-cache-clear";
        await IntoFrameAsync(lab, s);

        HostReply clear = await AskAsync(lab, s, "cache", "clear");
        HostReply get = await AskAsync(lab, s, "get", "css:#who");

        Assert.Equal(("cache cleared origin=" + Origin(lab) + " context=new", 0), (clear.Line, clear.Code));
        Assert.Equal(("p\"top\"", 0), (get.Line, get.Code));
    }

    // A name of the layer switches into the frame of its selector, in any frame of the page; a name the layer does not
    // know answers no frame at once, without a wait; an id is never asked of the layer.
    [Fact]
    public async Task LayerName_IsTheFrameOfItsSelector_AnUnknownNameAnswersAtOnceAsync()
    {
        FrameNameLayer layer = new();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));
        const string s = "frames-layer";
        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.FramesPath)).Code);

        HostReply main = await AskAsync(lab, s, "frame", "main");
        HostReply inMain = await AskAsync(lab, s, "get", "css:#who");
        long began = TimeProvider.System.GetTimestamp();
        HostReply other = await AskAsync(lab, s, "frame", "other");
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);
        HostReply stays = await AskAsync(lab, s, "get", "css:#who");
        HostReply byId = await AskAsync(lab, s, "frame", "#x");
        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.FramesNestPath)).Code);
        HostReply deep = await AskAsync(lab, s, "frame", "deep");
        HostReply inDeep = await AskAsync(lab, s, "get", "css:#who");

        Assert.Equal(("frame main " + Doc(lab, "x"), 0), (main.Line, main.Code));
        Assert.Equal("p\"doc x\"", inMain.Line);
        Assert.Equal(("no frame other", 1), (other.Line, other.Code));
        Assert.True(took < TimeSpan.FromSeconds(3), took.ToString());
        Assert.Equal("p\"doc x\"", stays.Line);
        Assert.Equal(("frame #x " + Doc(lab, "x"), 0), (byId.Line, byId.Code));
        Assert.Equal(("frame deep " + Doc(lab, "deep"), 0), (deep.Line, deep.Code));
        Assert.Equal("p\"doc deep\"", inDeep.Line);
        Assert.Equal(["main", "other", "deep"], layer.Asked);
    }

    // The site reloads the page while the tab is in the frame of a layer name: the frame went with the old document and
    // answers frame gone; the name switches into the frame of the new document.
    [Fact]
    public async Task LayerName_AfterTheSiteReloadedThePage_FindsTheFrameOfTheNewDocumentAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: new FrameNameLayer()));
        const string s = "frames-layer-reload";
        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.FramesPath)).Code);
        Assert.Equal(("frame main " + Doc(lab, "x"), 0), Reply(await AskAsync(lab, s, "frame", "main")));

        Assert.Equal("clicked css:#reload", (await AskAsync(lab, s, "act", "css:#reload")).Line);
        HostReply frames = await FramesUntilAsync(lab, s, "1 frame, current frame gone: depth=1 id=p\"x\" name=p\"xn\" " + Doc(lab, "x"));
        HostReply gone = await AskAsync(lab, s, "get", "css:#who");
        HostReply main = await AskAsync(lab, s, "frame", "main");
        HostReply inMain = await AskAsync(lab, s, "get", "css:#who");

        Assert.Equal(0, frames.Code);
        Assert.Equal(("frame gone: css:#who", 1), Reply(gone));
        Assert.Equal(("frame main " + Doc(lab, "x"), 0), Reply(main));
        Assert.Equal(("p\"doc x\"", 0), Reply(inMain));
    }

    // The selector of a name of the layer matches a frame element only a frame of another origin holds: that frame is
    // never looked in, and the name answers no frame once the wait is over; the tab stays at its top.
    [Fact]
    public async Task LayerName_OfAFrameInsideAFrameOfAnotherOrigin_IsNoFrameAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: new FrameNameLayer()));
        const string s = "frames-layer-walled";
        Assert.Equal(0, (await AskAsync(lab, s, "open", FixtureServer.FramesScopePath)).Code);
        string only = "depth=2 id=- name=- p\"http://localhost:" + lab.Fixture.BaseAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "\"" + FixtureServer.FramesDocPath + "only";
        _ = await FramesHoldingAsync(lab, s, only);

        HostReply hidden = await AskAsync(lab, s, "frame", "hidden");
        HostReply who = await AskAsync(lab, s, "get", "css:#who");

        Assert.Equal(("no frame hidden", 1), Reply(hidden));
        Assert.Equal(("p\"scope\"", 0), Reply(who));
    }

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    // Asks for the list of the frames until it holds the text given, or the settle time is over.
    private static async Task<HostReply> FramesHoldingAsync(LabHost lab, string session, string text)
    {
        long began = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply frames = await AskAsync(lab, session, "frames");
            if (frames.Line.Contains(text, StringComparison.Ordinal) || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                Assert.Contains(text, frames.Line, StringComparison.Ordinal);
                return frames;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }

    // Asks for the list of the frames until it is the line given, or the settle time is over.
    private static async Task<HostReply> FramesUntilAsync(LabHost lab, string session, string line)
    {
        long began = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply frames = await AskAsync(lab, session, "frames");
            if (frames.Line == line || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                Assert.Equal(line, frames.Line);
                return frames;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }
}
