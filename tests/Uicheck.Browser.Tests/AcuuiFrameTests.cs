using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The acuui layer follows the current frame of the tab, on the shell of the fixture that shows a screen in iframe#main:
// after frame main the layer reads the screen of the frame (its readiness, its build, its wrapper, its addresses) and
// its one-line answers end with " (in frame main)"; on the top of the page every answer keeps its words. A value read
// from an element is an answer of the core and says no frame.
public sealed class AcuuiFrameTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Note = " (in frame main)";

    private const string FreshVerdict =
        "^build=p\"(?<build>[0-9a-f]{8})\" page=p\"\\k<build>\" stale=no from_cache=\\S+ transfer=\\d+ delivery=\\S+";

    private readonly LabHost _lab = fixture.Lab;

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    private string ScreenUrl(string id) => Origin(_lab) + "/Scripts/Screens/" + id + ".html";

    private string ShellUrl(string id) => Origin(_lab) + FixtureServer.FramesShellPath + id;

    private async Task OpenShellAsync(string session, string screen)
    {
        HostReply open = await AskAsync(_lab, session, "open", FixtureServer.FramesShellPath + screen);
        Assert.True(open.Code is 0, open.Line);
    }

    private async Task IntoMainAsync(string session, string screen) =>
        Assert.Equal(("frame main " + ScreenUrl(screen), 0), Reply(await AskAsync(_lab, session, "frame", "main")));

    private async Task BackToTopAsync(string session, string screen) =>
        Assert.Equal(("frame top " + ShellUrl(screen), 0), Reply(await AskAsync(_lab, session, "frame", "top")));

    // The lines of the layer on the screen opened as the page itself carry no note; the same reads in the frame are the
    // same lines with the note, and a value read is the same line.
    [Fact]
    public async Task LayerAnswers_InTheFrame_AreTheAnswersOfTheScreenWithTheNoteAsync()
    {
        const string s = "frame-lines";
        Assert.Equal(0, (await AskAsync(_lab, s, "open", "SO301000")).Code);
        HostReply topValue = await AskAsync(_lab, s, "get", "Order.Status");
        HostReply topUnknown = await AskAsync(_lab, s, "get", "Order.Nope");
        HostReply topRows = await AskAsync(_lab, s, "get", "Details");

        await OpenShellAsync(s, "SO301000");
        await IntoMainAsync(s, "SO301000");
        HostReply value = await AskAsync(_lab, s, "get", "Order.Status");
        HostReply field = await AskAsync(_lab, s, "get", "Order.CustomerName");
        HostReply unknown = await AskAsync(_lab, s, "get", "Order.Nope");
        HostReply rows = await AskAsync(_lab, s, "get", "Details");
        HostReply cell = await AskAsync(_lab, s, "get", "Details[3].Quantity");

        Assert.Equal(("p\"Open\"", 0), Reply(topValue));
        Assert.Equal(("unknown field: Order.Nope", 1), Reply(topUnknown));
        Assert.Equal(("25 rows", 0), Reply(topRows));
        Assert.Equal(("p\"Open\"", 0), Reply(value));
        Assert.Equal(("p\"Northwind Components\"", 0), Reply(field));
        Assert.Equal(("unknown field: Order.Nope" + Note, 1), Reply(unknown));
        Assert.Equal(("25 rows" + Note, 0), Reply(rows));
        Assert.Equal(("p\"37.50\"", 0), Reply(cell));
    }

    // The cache verdict is the one of the screen of the frame; frame top gives back the answer the shell gave before.
    [Fact]
    public async Task Cache_InTheFrame_IsTheVerdictOfTheScreenWithTheNote_TopIsTheShellAgainAsync()
    {
        const string s = "frame-cache";
        await OpenShellAsync(s, "SO301000");
        HostReply before = await AskAsync(_lab, s, "cache");
        await IntoMainAsync(s, "SO301000");
        HostReply inMain = await AskAsync(_lab, s, "cache");
        await BackToTopAsync(s, "SO301000");
        HostReply after = await AskAsync(_lab, s, "cache");

        Assert.Equal(0, inMain.Code);
        Assert.Matches(FreshVerdict + " \\(in frame main\\)$", inMain.Line);
        // The shell is no screen, and the lab of the class names no build: the answer of the core.
        Assert.Equal(("no build settings for site lab", 2), Reply(before));
        Assert.Equal(Reply(before), Reply(after));

        Assert.Equal(0, (await AskAsync(_lab, s, "open", "SO301000")).Code);
        HostReply direct = await AskAsync(_lab, s, "cache");
        Assert.Matches(FreshVerdict + "$", direct.Line);
    }

    // An address of the layer and a css address name the elements of the current frame alone.
    [Fact]
    public async Task Addresses_NameTheElementsOfTheCurrentFrameAloneAsync()
    {
        const string s = "frame-scope";
        await OpenShellAsync(s, "SO301000");
        HostReply topChrome = await AskAsync(_lab, s, "get", "css:#shell-menu");
        HostReply topField = await AskAsync(_lab, s, "get", "Order.CustomerName");
        HostReply topCss = await AskAsync(_lab, s, "get", "css:#edOrder-CustomerName");

        await IntoMainAsync(s, "SO301000");
        HostReply mainChrome = await AskAsync(_lab, s, "get", "css:#shell-menu");
        HostReply mainField = await AskAsync(_lab, s, "get", "Order.CustomerName");
        HostReply mainFind = await AskAsync(_lab, s, "find", "Shell menu");

        await BackToTopAsync(s, "SO301000");
        HostReply againChrome = await AskAsync(_lab, s, "get", "css:#shell-menu");
        HostReply againField = await AskAsync(_lab, s, "get", "Order.CustomerName");
        HostReply againCss = await AskAsync(_lab, s, "get", "css:#edOrder-CustomerName");

        Assert.Equal(("p\"Shell menu\"", 0), Reply(topChrome));
        Assert.Equal(("0 matches: \"Order.CustomerName\"", 1), Reply(topField));
        Assert.Equal(("not found: css:#edOrder-CustomerName", 1), Reply(topCss));
        Assert.Equal(("not found: css:#shell-menu", 1), Reply(mainChrome));
        Assert.Equal(("p\"Northwind Components\"", 0), Reply(mainField));
        Assert.Equal(("0 matches: \"Shell menu\"", 1), Reply(mainFind));
        Assert.Equal(Reply(topChrome), Reply(againChrome));
        Assert.Equal(Reply(topField), Reply(againField));
        Assert.Equal(Reply(topCss), Reply(againCss));
    }

    // The hidden matches and the labeled fields are read in the document of the frame; they are lines of the core and
    // say no frame.
    [Theory]
    [InlineData("TS301000", "Ship Via", "0 visible; 1 hidden: p\"Ship Via\" on tab p\"Shipping\" (act Shipping)", 1)]
    [InlineData("FV301000", "Ship Via", "1 match: field p\"Ship Via\" CurrentDocument.ShipVia", 0)]
    public async Task Find_InTheFrame_AsksTheLayerOfTheScreenThereAsync(string screen, string text, string line, int code)
    {
        string s = "frame-find-" + screen;
        await OpenShellAsync(s, screen);
        await IntoMainAsync(s, screen);

        HostReply find = await AskAsync(_lab, s, "find", text);

        Assert.Equal((line, code), Reply(find));
    }

    // The ready wait watches the screen of the frame: a screen that builds itself late is waited for.
    [Fact]
    public async Task Get_InTheFrameOfAScreenStillBuilding_WaitsForItAsync()
    {
        const string s = "frame-delayed";
        await OpenShellAsync(s, "LD301000");
        await IntoMainAsync(s, "LD301000");

        HostReply get = await AskAsync(_lab, s, "get", "Order.CustomerName");

        Assert.Equal(("p\"Northwind Components\"", 0), Reply(get));
    }

    // A screen of the frame that never builds itself: the answer of the wait names the frame; the shell on the top is no
    // screen and waits for nothing.
    [Fact]
    public async Task Get_InTheFrameOfAScreenThatNeverBuilds_IsNotReadyWithTheNoteAsync()
    {
        const string s = "frame-stuck";
        await OpenShellAsync(s, "LD302000");
        await IntoMainAsync(s, "LD302000");

        HostReply get = await AskAsync(_lab, s, "get", "css:#edOrder-CustomerName");
        await BackToTopAsync(s, "LD302000");
        HostReply top = await AskAsync(_lab, s, "get", "css:#who");

        Assert.Equal(("screen not ready: LD302000 after 20s" + Note, 4), Reply(get));
        Assert.Equal(("p\"shell\"", 0), Reply(top));
    }

    // A current frame that went answers nothing of the screen it showed: no command falls back, and cache gives no
    // verdict of a document that is no more.
    [Fact]
    public async Task Cache_AfterTheCurrentFrameWent_IsNoVerdictOfItAsync()
    {
        const string s = "frame-gone";
        await OpenShellAsync(s, "SO301000");
        Assert.Equal(0, (await AskAsync(_lab, s, "act", "css:#shell-drop")).Code);
        await IntoMainAsync(s, "SO301000");
        await UntilFramesAsync(s, "0 frames, current frame gone");

        HostReply get = await AskAsync(_lab, s, "get", "Order.Status");
        HostReply cache = await AskAsync(_lab, s, "cache");

        Assert.Equal(("frame gone: Order.Status", 1), Reply(get));
        Assert.Equal(("frame gone: cache", 1), Reply(cache));
    }

    // Asks for the list of the frames until it is the line given, or the settle time is over.
    private async Task UntilFramesAsync(string session, string line)
    {
        long began = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply frames = await AskAsync(_lab, session, "frames");
            if (frames.Line == line || TimeProvider.System.GetElapsedTime(began) > SettleBound)
            {
                Assert.Equal(line, frames.Line);
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }
}
