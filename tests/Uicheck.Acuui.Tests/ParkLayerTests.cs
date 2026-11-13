using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The category a parked test gets from the layer: the screen id the test opens, and nothing else (decision 0002 B8).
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

    [Theory]
    [InlineData("http://127.0.0.1:41234/screen/SO301000")]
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
