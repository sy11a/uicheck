using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests;

// The bare words of the answer of the net command that stand for no value: missing, not-json and pending, written as
// they are. No other text is one of them: no other case, no space around them, no quote, no number. A value token the
// command cut to its cap is a quote that ends with the mark of a cut, …(+N), or a number that ends with ….
public sealed class NetWordsTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("not-json")]
    [InlineData("pending")]
    public void IsWord_OneOfTheThreeWords_IsTrue(string text) => Assert.True(NetWords.IsWord(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Pending")]
    [InlineData("PENDING")]
    [InlineData("Missing")]
    [InlineData("NOT-JSON")]
    [InlineData("not_json")]
    [InlineData("notjson")]
    [InlineData(" pending")]
    [InlineData("pending ")]
    [InlineData("p\"pending\"")]
    [InlineData("p\"missing\"")]
    [InlineData("p\"not-json\"")]
    [InlineData("\"pending\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("3")]
    public void IsWord_AnyOtherText_IsFalse(string? text) => Assert.False(NetWords.IsWord(text));

    [Fact]
    public void Words_AreTheTokensTheAnswerWrites() =>
        Assert.Equal(("missing", "not-json", "pending"), (NetWords.Missing, NetWords.NotJson, NetWords.Pending));

    [Theory]
    [InlineData("p\"x…(+3)\"")]
    [InlineData("p\"x…(+12345)\"")]
    [InlineData("1234…")]
    [InlineData("-1.5e…")]
    public void IsCut_ACutQuoteOrACutNumber_IsTrue(string token) => Assert.True(NetWords.IsCut(token));

    [Theory]
    [InlineData("p\"x\"")]
    [InlineData("p\"x…\"")]
    [InlineData("p\"x…(+)\"")]
    [InlineData("p\"x…(+a)\"")]
    [InlineData("p\"x…(+3) \"")]
    [InlineData("p\"x(+3)\"")]
    [InlineData("123")]
    [InlineData("missing")]
    [InlineData("pending")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("")]
    public void IsCut_AWholeValueOrAWord_IsFalse(string token) => Assert.False(NetWords.IsCut(token));

    // The command cuts a quote of more than 80 characters: the quote it writes reads as cut, one of 80 does not.
    [Fact]
    public void IsCut_TheQuoteOfALongText_IsTrueAndOfATextAtTheLimitFalse()
    {
        Assert.True(NetWords.IsCut(PageText.Quote(new string('a', 100))));
        Assert.False(NetWords.IsCut(PageText.Quote(new string('a', 80))));
    }

    // A text of the page that itself ends with the mark of a cut cannot be told from a cut one: it reads as cut, so
    // nothing is asserted on it.
    [Fact]
    public void IsCut_ATextThatEndsWithTheMarkOfACut_ReadsAsCut() =>
        Assert.True(NetWords.IsCut(PageText.Quote("total …(+5)")));

    [Fact]
    public void IsCut_Null_Throws() => Assert.Throws<ArgumentNullException>(() => NetWords.IsCut(null!));

    [Theory]
    [InlineData("p\"x…(+3)\"")]
    [InlineData("1234…")]
    [InlineData("p\"x\"")]
    [InlineData("p\"x…\"")]
    [InlineData("p\"x…(+)\"")]
    [InlineData("p\"x…(+a)\"")]
    [InlineData("123")]
    [InlineData("missing")]
    [InlineData("pending")]
    public void IsCut_OfTheNetCommand_IsTheIsCutOfTheWords(string token) =>
        Assert.Equal(NetWords.IsCut(token), NetCommand.IsCut(token));
}
