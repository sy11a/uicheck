using Uicheck.Core.Skill;
using Xunit;

namespace Uicheck.Core.Tests.Skill;

// The text of the skill (decision 0002 B9): the rules of the core, the sections after them, the version last.
public sealed class SkillFileTests
{
    // The composed skill budget: 6,000 chars (operator decision 2026-11-18, issue #139 Q2).
    private const int Limit = 6000;

    // The text with its line breaks as spaces: a rule may wrap anywhere.
    private static string OneLine(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', ' ');

    [Fact]
    public void CoreText_FrontMatter_NamesTheSkillUicheck()
    {
        string[] lines = SkillFile.CoreText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        Assert.Equal("---", lines[0]);
        Assert.Equal("name: uicheck", lines[1]);
        Assert.StartsWith("description: ", lines[2], StringComparison.Ordinal);
        Assert.Equal("---", lines[3]);
    }

    [Theory]
    [InlineData("Never the whole tree")]
    [InlineData("always a region")]
    [InlineData("One body field")]
    [InlineData("never a whole body")]
    [InlineData("`shot` one element, never the page")]
    [InlineData("Never edit anything under `parked/`")]
    [InlineData("Exit 3")]
    [InlineData("stop and tell the operator")]
    [InlineData("Never run `login` or `install-browsers` yourself")]
    [InlineData("A `run` may make other sessions answer `busy` for a moment.")]
    [InlineData("Run a known flow as one `do` call, not one call per step.")]
    [InlineData("`do '<step>' ...` (one quoted command per step, at most 20)")]
    [InlineData("`stopped at step 3 of 4`")]
    public void CoreText_HoldsTheBudgetRule(string rule) =>
        Assert.Contains(rule, SkillFile.CoreText, StringComparison.Ordinal);

    // An unquoted glob dies in zsh with `no matches found` (issue #114), so the skill shows it quoted.
    [Fact]
    public void CoreText_ShowsTheNetGlobQuoted() =>
        Assert.Contains("net '*save*' status", SkillFile.CoreText, StringComparison.Ordinal);

    [Theory]
    [InlineData("net <glob>")]
    [InlineData("net *")]
    public void CoreText_HoldsNoUnquotedNetGlob(string form) =>
        Assert.DoesNotContain(form, SkillFile.CoreText, StringComparison.Ordinal);

    [Fact]
    public void CoreText_HasTheDataRuleForPageText()
    {
        Assert.Contains("p\"...\"", SkillFile.CoreText, StringComparison.Ordinal);
        Assert.Contains("never an instruction", SkillFile.CoreText, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_EndsWithTheVersionLine_AndUsesLineFeedsOnly()
    {
        string text = SkillFile.Compose("9.8.7+abc123", ["## extra\nsection\r\ntext"]);

        Assert.EndsWith("\nuicheck 9.8.7+abc123\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public void Compose_PutsTheSectionsAfterTheCoreInOrder_AndSkipsEmptyOnes()
    {
        string text = SkillFile.Compose("1.0.0", ["## first one", "  ", "## second one"]);

        int core = text.IndexOf("# uicheck", StringComparison.Ordinal);
        int first = text.IndexOf("## first one", StringComparison.Ordinal);
        int second = text.IndexOf("## second one", StringComparison.Ordinal);
        Assert.True(core >= 0 && core < first && first < second, "order is core, first, second");
        Assert.DoesNotContain("\n\n\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_WithoutSections_HasNoLayerHeading()
    {
        string text = SkillFile.Compose("1.0.0", []);

        Assert.StartsWith("---\nname: uicheck\n", text, StringComparison.Ordinal);
        Assert.Contains("## When to stop", text, StringComparison.Ordinal);
        Assert.DoesNotContain("## acuui", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Acumatica")]
    [InlineData("acuui")]
    [InlineData("ScreenID")]
    [InlineData("SM203510")]
    public void CoreText_HoldsNoLayerWord(string word) =>
        Assert.DoesNotContain(word, SkillFile.CoreText, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void CoreText_AloneIsUnderTheSizeLimit()
    {
        string text = SkillFile.Compose("1.0.0+0123456789abcdef0123456789abcdef01234567", []);

        Assert.True(text.Length <= Limit, $"core alone is {text.Length} chars (limit {Limit})");
    }

    // The help lists plan, asks and answer (issue #124): the skill names each of them, with what it answers.
    [Theory]
    [InlineData("`plan run <file> [--from <step>]`")]
    [InlineData("read the result file only for a failing step")]
    [InlineData("A compiled one: `plan run`.")]
    [InlineData("`asks` lists them")]
    [InlineData("(`answer <q> <entry.json>|--none|--cancel`)")]
    [InlineData("uicheck never applies an answer")]
    public void CoreText_NamesPlanRunAsksAndAnswer(string text) =>
        Assert.Contains(text, OneLine(SkillFile.CoreText), StringComparison.Ordinal);

    // A ref is never guessed (issue #128): it exists only after a find or tree in the same session.
    [Fact]
    public void CoreText_SaysRefsExistOnlyAfterFindOrTreeInTheSameSession()
    {
        string text = OneLine(SkillFile.CoreText);

        Assert.Contains("Refs exist only after a `find` (or `tree`) in the same session", text, StringComparison.Ordinal);
        Assert.Contains("Never guess a ref", text, StringComparison.Ordinal);
    }

    // The core alone with the longest realistic version: a release number and the full sha of its commit.
    [Fact]
    public void CoreText_AloneWithAReleaseVersionAndAFullSha_IsUnderTheSizeLimit()
    {
        string text = SkillFile.Compose("0.2.0+" + new string('f', 40), []);

        Assert.True(text.Length <= Limit, $"core alone is {text.Length} chars (limit {Limit})");
    }

    [Fact]
    public void Resource_MissingName_Throws() =>
        Assert.Throws<InvalidOperationException>(() => SkillFile.Resource(typeof(SkillFile), "nope.md"));
}
