using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The words of the options of the shot, read out of the words of the command: the host and the client count the words that
// are left, so the option words are never counted as arguments.
public sealed class ShotOptionsTests
{
    [Theory]
    [InlineData("0", true, 0)]
    [InlineData("40", true, 40)]
    [InlineData("500", true, 500)]
    [InlineData("501", false, 0)]
    [InlineData("-1", false, 0)]
    [InlineData("1.5", false, 0)]
    [InlineData("", false, 0)]
    [InlineData(" 5", true, 5)]
    [InlineData("ten", false, 0)]
    public void TryPad_AcceptsWholePixelsFromZeroToFiveHundred(string word, bool good, int pixels)
    {
        Assert.Equal(good, ShotCommand.TryPad(word, out int read));
        Assert.True(!good || pixels == read);
    }

    [Fact]
    public void TryPad_ANullWord_IsNoPad() => Assert.False(ShotCommand.TryPad(word: null, out _));

    [Fact]
    public void TheBoundsAndTheDefault_AreTheDocumentedOnes()
    {
        Assert.Equal(0, ShotCommand.MinPad);
        Assert.Equal(500, ShotCommand.MaxPad);
        Assert.Equal(40, ShotCommand.DefaultPad);
    }

    [Fact]
    public void WithoutOptions_ReadsEveryOptionWhereverItStands()
    {
        string[] words = ShotCommand.WithoutOptions(
            ["--mark", "css:#a", "--pad", "12", "--context", "css:#b"], out string? context, out string? pad, out bool mark);

        Assert.Equal(["css:#a"], words);
        Assert.Equal(("css:#b", "12", true), (context, pad, mark));
    }

    [Fact]
    public void WithoutOptions_WithNoOption_ReturnsTheWordsAndNothingRead()
    {
        string[] words = ShotCommand.WithoutOptions(["css:#a"], out string? context, out string? pad, out bool mark);

        Assert.Equal(["css:#a"], words);
        Assert.Null(context);
        Assert.Null(pad);
        Assert.False(mark);
    }

    // An option that takes a word and stands last holds the empty word: the shot refuses it, it never swallows the address.
    [Fact]
    public void WithoutOptions_AValueOptionAtTheEnd_HoldsTheEmptyWord()
    {
        string[] words = ShotCommand.WithoutOptions(["css:#a", "--context"], out string? context, out string? pad, out bool _);

        Assert.Equal(["css:#a"], words);
        Assert.Equal((string.Empty, null), (context, pad));

        string[] none = ShotCommand.WithoutOptions(["--pad"], out _, out string? lonePad, out _);

        Assert.Empty(none);
        Assert.Equal(string.Empty, lonePad);
    }

    // The strict count counts what is left of the words: a second address stays one word too many whatever the options.
    [Theory]
    [InlineData(1, "css:#a", "--mark")]
    [InlineData(1, "css:#a", "--pad", "5", "--mark")]
    [InlineData(1, "--context", "css:#b", "css:#a")]
    [InlineData(2, "css:#a", "css:#b", "--mark")]
    [InlineData(0, "--mark")]
    public void WithoutOptions_LeavesTheCountOfTheArguments(int left, params string[] args) =>
        Assert.Equal(left, ShotCommand.WithoutOptions(args, out _, out _, out _).Length);

    // The word of an option is taken as typed: the option word is exact, and a lookalike is an argument.
    [Fact]
    public void WithoutOptions_ALookalikeOfAnOption_IsAnArgument()
    {
        string[] words = ShotCommand.WithoutOptions(["--MARK", "--padding", "css:#a"], out _, out string? pad, out bool mark);

        Assert.Equal(["--MARK", "--padding", "css:#a"], words);
        Assert.Null(pad);
        Assert.False(mark);
    }

    // A word that starts with the dashes of an option is never the value of one: it is read as the option it is, or left
    // as a word, and the option before it holds the empty word.
    [Fact]
    public void WithoutOptions_AnOptionWordAfterTheContext_IsNotSwallowedAsItsValue()
    {
        string[] words = ShotCommand.WithoutOptions(["a", "--context", "--site", "s"], out string? context, out _, out _);

        Assert.Equal(["a", "--site", "s"], words);
        Assert.Equal(string.Empty, context);
    }

    [Fact]
    public void WithoutOptions_AnOptionOfTheShotAfterAValueOption_IsStillRead()
    {
        string[] words = ShotCommand.WithoutOptions(
            ["a", "--context", "--pad", "--mark"], out string? context, out string? pad, out bool mark);

        Assert.Equal(["a"], words);
        Assert.Equal((string.Empty, string.Empty, true), (context, pad, mark));
    }
}
