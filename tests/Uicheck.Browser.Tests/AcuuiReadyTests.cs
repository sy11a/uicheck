using System.Diagnostics;
using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The wait for a screen that builds itself after its page loaded: the fixture screen LD301000 shows the splash
// "Screen is loading..." for the build delay of the fixture (1.5 s), its empty containers come at half of it; LD303000
// is not a script application, with a splash that never goes.
public sealed class AcuuiReadyTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task Open_ALoadingScreen_AnswersOnceTheScreenIsBuiltAsync()
    {
        TimeSpan delay = _lab.Fixture.ScreenBuildDelay;
        Stopwatch watch = Stopwatch.StartNew();

        HostReply open = await _lab.AskAsync("r-open", "open", "LD301000");
        TimeSpan took = watch.Elapsed;

        Assert.Equal(0, open.Code);
        Assert.Equal("opened LD301000", open.Line);

        // The splash goes at the end of the build delay, which starts after the navigation: an open that answered
        // before it did not wait for the screen.
        Assert.True(took >= delay - TimeSpan.FromMilliseconds(100), "open answered after " + took.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }

    [Fact]
    public async Task GetAndFind_RightAfterTheOpenOfALoadingScreen_SeeTheBuiltScreenAsync()
    {
        _ = await _lab.AskAsync("r-read", "open", "LD301000");

        HostReply get = await _lab.AskAsync("r-read", "get", "Order.CustomerName");
        HostReply cell = await _lab.AskAsync("r-read", "get", "Details[3].Quantity");
        HostReply find = await _lab.AskAsync("r-read", "find", "Customer Name");
        HostReply splash = await _lab.AskAsync("r-read", "find", "Screen is loading");

        Assert.Equal(0, get.Code);
        Assert.Equal("p\"Northwind Components\"", get.Line);
        Assert.Equal(0, cell.Code);
        Assert.Equal("p\"37.50\"", cell.Line);
        Assert.Equal(0, find.Code);
        Assert.StartsWith("1 match: textbox p\"Customer Name\"", find.Line, StringComparison.Ordinal);
        Assert.Equal(1, splash.Code);
    }

    // Its splash never goes: a command held for it would take the whole ready wait of the layer, so each command
    // answers under half of it. The open is sent once; each read, which changes nothing, up to three times.
    [Fact]
    public async Task Open_APageThatIsNotAScriptApplication_IsNotHeldAsync()
    {
        // The control: the same layer holds LD302000 for its whole ready wait, here and under this load; a command that
        // is not held answers under half of what the held one took.
        TimeSpan bound = AcuuiReadyWait.HalfOf(await AcuuiReadyWait.HeldControlAsync(_lab, "r-held"));

        HostReply open = await AcuuiReadyWait.OnceAsync(_lab, "r-plain", bound, "open", "LD303000");
        HostReply find = await AcuuiReadyWait.ReadAsync(_lab, "r-plain", bound, "find", "Customer Name");
        HostReply get = await AcuuiReadyWait.ReadAsync(_lab, "r-plain", bound, "get", "Order.CustomerName");
        HostReply splash = await AcuuiReadyWait.ReadAsync(_lab, "r-plain", bound, "find", "Screen is loading");

        Assert.Equal(0, open.Code);
        Assert.Equal("opened LD303000", open.Line);
        Assert.Equal(0, find.Code);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"Northwind Components\"", get.Line);
        Assert.Equal(0, splash.Code);
    }
}
