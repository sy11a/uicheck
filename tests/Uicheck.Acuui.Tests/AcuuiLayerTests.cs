using Uicheck.Core;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Acuui.Tests;

public sealed class AcuuiLayerTests
{
    [Fact]
    public void AcuuiLayer_IsASiteLayer_NamedAcuui()
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Equal("acuui", layer.Name);
    }
}
