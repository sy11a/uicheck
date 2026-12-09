using Uicheck.Core;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The frame names of the layer: main is the frame element the shell shows the screen in; no other name is one of it
// (the frame command then answers "no frame <name>").
public sealed class FrameSelectorTests
{
    [Fact]
    public void FrameSelector_Main_IsTheFrameElementOfTheShell()
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Equal("iframe#main", layer.FrameSelector("main"));
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("Main")]
    [InlineData("main ")]
    [InlineData("")]
    public void FrameSelector_AnotherName_IsNull(string name)
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Null(layer.FrameSelector(name));
    }
}
