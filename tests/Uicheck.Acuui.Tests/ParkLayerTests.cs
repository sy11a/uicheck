using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The category a parked test gets from the layer: the screen id the test opens, bare or as an http/https URL of a
// screen, and nothing else (decision 0002 B8).
public sealed class ParkLayerTests
{
    private static IParkLayer Layer() => new AcuuiLayer();

    [Fact]
    public void AcuuiLayer_IsAParkLayer() => Assert.IsType<IParkLayer>(new AcuuiLayer(), exactMatch: false);

    [Theory]
    [InlineData("SO301000")]
    [InlineData("AR302000")]
    [InlineData("ABCDE12345")]
    public void Category_AScreenId_IsTheScreenId(string target) => Assert.Equal(target, Layer().Category(target));

    // The path is the screen; a query, a fragment and a trailing slash leave it as it is.
    [Theory]
    [InlineData("http://127.0.0.1:41234/screen/SO301000", "SO301000")]
    [InlineData("http://h/screen/SO301000", "SO301000")]
    [InlineData("https://h/screen/AR302000", "AR302000")]
    [InlineData("https://h:8443/screen/ABCDE12345", "ABCDE12345")]
    [InlineData("http://h/screen/SO301000?CompanyID=1", "SO301000")]
    [InlineData("http://h/screen/SO301000#top", "SO301000")]
    [InlineData("http://h/screen/SO301000/", "SO301000")]
    public void Category_AScreenUrl_IsTheScreenId(string target, string screen) =>
        Assert.Equal(screen, Layer().Category(target));

    // The form the layer builds now (#135), a screen id with a query, and the shell (#130).
    [Theory]
    [InlineData("http://h/Scripts/Screens/SO301000.html", "SO301000")]
    [InlineData("http://h/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO", "SO301000")]
    [InlineData("SO301000?OrderType=SO", "SO301000")]
    [InlineData("http://h/AcuDemo/Main?ScreenId=AR302000&x=1", "AR302000")]
    public void Category_TheScreenUrlOrAQueryOrTheShell_IsTheScreenId(string target, string screen) =>
        Assert.Equal(screen, Layer().Category(target));

    [Theory]
    [InlineData("ftp://h/screen/SO301000")]
    [InlineData("file:///screen/SO301000")]
    [InlineData("http://h/screen/so301000")]
    [InlineData("http://h/screen/SO301000/x")]
    [InlineData("http://h/other/SO301000")]
    [InlineData("http://h/screen/")]
    [InlineData("/screen/SO301000")]
    [InlineData("so301000")]
    [InlineData("SO301000\n")]
    [InlineData("SO301000 ")]
    [InlineData("SO301000\"); X(\"")]
    [InlineData("SO3010000AB")]
    [InlineData("../SO301000")]
    [InlineData("a b")]
    [InlineData("ÉÉ301000")]
    [InlineData("")]
    public void Category_AUrlOrOddText_IsNull(string target) => Assert.Null(Layer().Category(target));
}
