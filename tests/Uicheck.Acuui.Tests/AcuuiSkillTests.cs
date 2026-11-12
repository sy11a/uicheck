using Uicheck.Core.Skill;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The section of the layer in the skill (decision 0002 B9).
public sealed class AcuuiSkillTests
{
    [Fact]
    public void SkillSection_IsTheSectionOfTheLayer_AndOpensWithItsHeading()
    {
        ISkillSection layer = new AcuuiLayer();

        Assert.StartsWith("## acuui (Acumatica Modern UI)", layer.SkillSection, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("`map SO301000`")]
    [InlineData("`View.Field`")]
    [InlineData("`View[row].Field`")]
    [InlineData("`act save`")]
    [InlineData("SM203510")]
    [InlineData("`unknown field: <addr>`")]
    [InlineData("`no wrapper for <screen>`")]
    public void SkillSection_Names(string text) =>
        Assert.Contains(text, new AcuuiLayer().SkillSection, StringComparison.Ordinal);

    [Fact]
    public void SkillSection_SevenStepExample_ListsTheSevenCommands()
    {
        string section = new AcuuiLayer().SkillSection;

        foreach (string step in new[] { "`open SO301000`", "`set Order.Description", "`act save`", "`net *save* status`", "`get Details`", "`cache`", "`shot Order.OrderNbr`" })
        {
            Assert.Contains(step, section, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Compose_WithTheLayerSection_PutsItAfterTheCoreAndBeforeTheVersion()
    {
        string text = SkillFile.Compose("1.2.3", [new AcuuiLayer().SkillSection]);

        int core = text.IndexOf("## When to stop", StringComparison.Ordinal);
        int layer = text.IndexOf("## acuui", StringComparison.Ordinal);
        Assert.True(core >= 0 && layer > core);
        Assert.EndsWith("\nuicheck 1.2.3\n", text, StringComparison.Ordinal);
    }
}
