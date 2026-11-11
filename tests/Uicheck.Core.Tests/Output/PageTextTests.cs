using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Output;

public sealed class PageTextTests
{
    [Fact]
    public void Quote_Null_GivesEmptyMarkedQuote() =>
        Assert.Equal("p\"\"", PageText.Quote(text: null));

    [Fact]
    public void Quote_PlainText_IsWrappedWithMarker() =>
        Assert.Equal("p\"hello\"", PageText.Quote("hello"));

    [Fact]
    public void Quote_WhitespaceRuns_CollapseToOneSpace() =>
        Assert.Equal("p\"hello world\"", PageText.Quote("  hello \n\t world  "));

    [Fact]
    public void Quote_QuoteAndBackslash_AreEscaped() =>
        Assert.Equal("p\"say \\\"hi\\\" \\\\ now\"", PageText.Quote("say \"hi\" \\ now"));

    [Fact]
    public void Quote_ControlCharacter_IsEscapedAndNeverRaw()
    {
        string quoted = PageText.Quote("a\u0001b\u001Bc");

        Assert.DoesNotContain('\u0001', quoted);
        Assert.DoesNotContain('\u001B', quoted);
        Assert.StartsWith("p\"a", quoted, StringComparison.Ordinal);
        Assert.EndsWith("c\"", quoted, StringComparison.Ordinal);
    }

    [Fact]
    public void Quote_TextAtTheLimit_IsNotCut()
    {
        string text = new('a', 80);

        Assert.Equal("p\"" + text + "\"", PageText.Quote(text));
    }

    [Fact]
    public void Quote_TextAboveTheLimit_IsCutWithDroppedCount() =>
        Assert.Equal("p\"" + new string('a', 80) + "…(+20)\"", PageText.Quote(new string('a', 100)));

    [Fact]
    public void Quote_CustomLimit_IsHonoured() =>
        Assert.Equal("p\"abc…(+7)\"", PageText.Quote("abcdefghij", max: 3));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("with \"quote\" and \\ and \n newline")]
    public void Quote_Always_CarriesTheMarkerAndClosingQuote(string? text)
    {
        string quoted = PageText.Quote(text);

        Assert.StartsWith("p\"", quoted, StringComparison.Ordinal);
        Assert.EndsWith("\"", quoted, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', quoted);
    }
}
