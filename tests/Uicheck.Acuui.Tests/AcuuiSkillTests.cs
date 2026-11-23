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
    [InlineData("`'View[row].Field'`")]
    [InlineData("`act save`")]
    [InlineData("SM203510")]
    [InlineData("`unknown field: <addr>`")]
    [InlineData("`no wrapper for <screen>`")]
    public void SkillSection_Names(string text) =>
        Assert.Contains(text, new AcuuiLayer().SkillSection, StringComparison.Ordinal);

    // A step given to the agent (a plan, a `do`) runs with its address as written; the same bullet that says "never
    // build its URL" says so (issue #179).
    [Fact]
    public void SkillSection_GivenStepRunsWithItsAddressAsWritten_InTheNeverBuildUrlBullet()
    {
        string section = new AcuuiLayer().SkillSection;
        int never = section.IndexOf("never build its URL", StringComparison.Ordinal);
        int given = section.IndexOf("runs with its address as written", StringComparison.Ordinal);
        int nextBullet = section.IndexOf("\n- ", never + 1, StringComparison.Ordinal);

        Assert.True(never >= 0);
        Assert.True(given > never);
        Assert.True(nextBullet < 0 || given < nextBullet);
    }

    // The map bullet says that the spill ends with the net routes of the screen (issue #223).
    [Fact]
    public void SkillSection_MapBullet_NamesTheNetRoutes()
    {
        string section = new AcuuiLayer().SkillSection;
        int map = section.IndexOf("- `map SO301000`", StringComparison.Ordinal);
        Assert.True(map >= 0, "the section has the map bullet");

        int nextBullet = section.IndexOf("\n- ", map + 1, StringComparison.Ordinal);
        string bullet = section[map..(nextBullet < 0 ? section.Length : nextBullet)];

        int actions = bullet.IndexOf("`actions: Save ...`", StringComparison.Ordinal);
        int net = bullet.IndexOf("`net ...`", StringComparison.Ordinal);
        Assert.True(actions >= 0, "the map bullet names the `actions: Save ...` line");
        Assert.True(net > actions, "the map bullet names the `net ...` routes after the actions line");
    }

    // A lookup (selector) field displays `CODE - Description`; its value is the code, and the agent reports the code.
    // One bullet, with its wrapped continuation lines, says all of it.
    [Fact]
    public void SkillSection_LookupFieldValue_IsTheCodeBeforeTheDescription()
    {
        string section = new AcuuiLayer().SkillSection;
        int display = section.IndexOf("CODE - Description", StringComparison.Ordinal);
        Assert.True(display >= 0, "the section names the `CODE - Description` display of a lookup");

        int bulletStart = section.LastIndexOf("\n- ", display, StringComparison.Ordinal);
        int nextBullet = section.IndexOf("\n- ", display, StringComparison.Ordinal);
        string bullet = section[(bulletStart < 0 ? 0 : bulletStart)..(nextBullet < 0 ? section.Length : nextBullet)];

        Assert.Contains("UPSGROUND", bullet, StringComparison.Ordinal);
        Assert.Contains("report", bullet, StringComparison.Ordinal);
        Assert.Contains("code", bullet, StringComparison.Ordinal);
    }

    // The save check names its commands in order, with site-neutral addresses (View.Field from map) and the save
    // request of the screen, not a fixture route (issue #141).
    [Fact]
    public void SkillSection_SevenStepExample_ListsTheSevenCommands()
    {
        string section = new AcuuiLayer().SkillSection;
        int check = section.IndexOf("Check a save:", StringComparison.Ordinal);
        Assert.True(check >= 0, "the section has the save check");

        int at = check;
        foreach (string step in new[] { "`open SO301000`", "`set View.Field 'lab check'`", "`mark`", "`act save`", "`net 'screen/SO301000'`", "`get Details`", "`cache`", "`shot View.Field`" })
        {
            int next = section.IndexOf(step, at, StringComparison.Ordinal);
            Assert.True(next > at, step + " follows the step before it in the save check");
            at = next;
        }
    }

    // The fixture's names and route do not hold on a real site (issue #141).
    [Theory]
    [InlineData("Order.Description")]
    [InlineData("Order.OrderNbr")]
    [InlineData("*save*")]
    public void SkillSection_HoldsNoFixtureShapedExample(string text) =>
        Assert.DoesNotContain(text, new AcuuiLayer().SkillSection, StringComparison.Ordinal);

    // The skill the host installs for an acuui site: the core and the section of the layer, with a long version.
    [Fact]
    public void Compose_CoreAndLayerSection_StaysUnderTheSizeLimit()
    {
        // The composed skill budget: 6,000 chars (operator decision 2026-11-18, issue #139 Q2).
        const int limit = 6000;

        string text = SkillFile.Compose("1.0.0+0123456789abcdef0123456789abcdef01234567", [new AcuuiLayer().SkillSection]);

        Assert.True(text.Length <= limit, $"composed skill is {text.Length} chars (limit {limit})");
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
