using Xunit;

namespace Uicheck.Core.Tests;

// The words of the frame command, shared by the command, the plans and the parked tests: one word, top, # and an id of
// letters, digits, _, -, : and . (at most 128), or a frame name of the layer of lower-case letters, digits, _ and -
// that starts with a letter (at most 64). The answer echoes the word, so nothing else is taken.
public sealed class FrameWordsTests
{
    [Theory]
    [InlineData("top")]
    [InlineData("#x")]
    [InlineData("#X")]
    [InlineData("#0")]
    [InlineData("#a_b-c:d.e")]
    [InlineData("#main-frame")]
    [InlineData("main")]
    [InlineData("panel-2")]
    [InlineData("a_b")]
    [InlineData("x9")]
    public void Fit_OneWordOfTheThreeForms_Fits(string word) => Assert.True(FrameWords.Fit([word]), word);

    // The longest id (128 after the #) and the longest name (64) fit; one more does not.
    [Fact]
    public void Fit_TheLengthLimits_AreTheLongestIdAndName()
    {
        Assert.True(FrameWords.Fit(["#" + new string('a', 128)]));
        Assert.False(FrameWords.Fit(["#" + new string('a', 129)]));
        Assert.True(FrameWords.Fit([new string('a', 64)]));
        Assert.False(FrameWords.Fit([new string('a', 65)]));
    }

    // Empty, a bare #, spaces, quotes, marks a selector would read, an upper-case or digit-first name, a second #.
    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("##x")]
    [InlineData(" ")]
    [InlineData("# x")]
    [InlineData("#x y")]
    [InlineData(" top")]
    [InlineData("top ")]
    [InlineData("#x\"")]
    [InlineData("#x'")]
    [InlineData("#x\\")]
    [InlineData("#x]")]
    [InlineData("#x,#y")]
    [InlineData("#x>y")]
    [InlineData("#é")]
    [InlineData("Top")]
    [InlineData("TOP")]
    [InlineData("Main")]
    [InlineData("mAin")]
    [InlineData("9lives")]
    [InlineData("-x")]
    [InlineData("_x")]
    [InlineData("a.b")]
    [InlineData("a:b")]
    [InlineData("iframe[name=x]")]
    [InlineData("css:#x")]
    public void Fit_AnyOtherWord_DoesNotFit(string word) => Assert.False(FrameWords.Fit([word]), word);

    // One word exactly: none, two, and a null word do not fit.
    [Theory]
    [InlineData("")]
    [InlineData("#x|#y")]
    [InlineData("top|top")]
    [InlineData("main|x")]
    public void Fit_NotOneWord_DoesNotFit(string words)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        Assert.False(FrameWords.Fit(args), words);
    }

    [Fact]
    public void Fit_ANullWord_DoesNotFit() => Assert.False(FrameWords.Fit([null!]));

    [Fact]
    public void Fit_NullArgs_Throws() => Assert.Throws<ArgumentNullException>(() => FrameWords.Fit(null!));

    [Theory]
    [InlineData("#x", "x")]
    [InlineData("#a_b-c:d.e", "a_b-c:d.e")]
    [InlineData("top", null)]
    [InlineData("main", null)]
    public void Id_OfAnIdName_IsTheIdWithoutItsHash(string name, string? id) => Assert.Equal(id, FrameWords.Id(name));

    [Fact]
    public void RefusedAndTop_AreTheFixedWords()
    {
        Assert.Equal("frame takes top, #<id> or a frame name", FrameWords.Refused);
        Assert.Equal("top", FrameWords.Top);
    }
}
