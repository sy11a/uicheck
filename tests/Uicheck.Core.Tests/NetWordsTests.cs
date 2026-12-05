using Xunit;

namespace Uicheck.Core.Tests;

// The bare words of the answer of the net command that stand for no value: missing, not-json and pending, written as
// they are. No other text is one of them: no other case, no space around them, no quote, no number.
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
}
