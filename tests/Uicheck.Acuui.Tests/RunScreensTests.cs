using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The screens of uicheck run through the layer: a screen id is its category, anything else is a bad screen.
public sealed class RunScreensTests
{
    [Fact]
    public void Screens_ScreenIds_AreTheirCategories()
    {
        RunTargets targets = RunTargets.Screens("SO301000, AR302000,SO301000", new AcuuiLayer());

        Assert.Null(targets.Refusal);
        Assert.Equal(["SO301000", "AR302000"], targets.Categories);
    }

    [Theory]
    [InlineData("so301000", "bad screen: p\"so301000\"")]
    [InlineData("/screen/SO301000", "bad screen: p\"/screen/SO301000\"")]
    [InlineData("SO301000\"); X(\"", "bad screen: p\"SO301000\\\"); X(\\\"\"")]
    [InlineData("SO301000,ÉÉ301000", "bad screen: p\"ÉÉ301000\"")]
    public void Screens_NoScreenId_IsABadScreen(string screens, string line)
    {
        RunTargets targets = RunTargets.Screens(screens, new AcuuiLayer());

        Assert.NotNull(targets.Refusal);
        Assert.Equal(line, targets.Refusal.Line);
        Assert.Equal(ExitCode.Usage, targets.Refusal.Code);
    }
}
