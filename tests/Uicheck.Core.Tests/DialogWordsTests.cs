using Xunit;

namespace Uicheck.Core.Tests;

// The words of the dialog command, shared by the command and the plans: nothing, dismiss alone, or accept and maybe the
// text of a prompt of 256 marks at most. A plan step takes accept or dismiss alone.
public sealed class DialogWordsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("dismiss")]
    [InlineData("accept")]
    [InlineData("accept|")]
    [InlineData("accept|0")]
    [InlineData("accept|a b")]
    [InlineData("accept|a|b|c")]
    public void Fit_NoWordsDismissAloneOrAcceptWithItsText_Fit(string words) =>
        Assert.True(DialogWords.Fit(Args(words)), words);

    // The text of a prompt may hold 256 marks; the 257th is refused.
    [Fact]
    public void Fit_TheTextOfAPrompt_Takes256MarksAtMost()
    {
        Assert.True(DialogWords.Fit(["accept", new string('a', 256)]));
        Assert.False(DialogWords.Fit(["accept", new string('a', 257)]));
    }

    // The words are case-sensitive, and dismiss takes no text after it.
    [Theory]
    [InlineData("dismiss|x")]
    [InlineData("dismiss|x|y")]
    [InlineData("DISMISS")]
    [InlineData("Accept")]
    [InlineData("dismissive")]
    [InlineData("accepted")]
    [InlineData("arm")]
    public void Fit_AnyOtherWord_DoesNotFit(string words) =>
        Assert.False(DialogWords.Fit(Args(words)), words);

    // A plan step takes accept or dismiss, exactly; no value, and any other text, does not fit.
    [Theory]
    [InlineData("accept", true)]
    [InlineData("dismiss", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Accept", false)]
    [InlineData("prompt", false)]
    [InlineData("dismiss now", false)]
    public void FitStep_APlanStep_TakesAcceptOrDismissExactly(string? value, bool fits) =>
        Assert.Equal(fits, DialogWords.FitStep(value));

    // The text of a prompt: the words after accept, joined by one space; none without a word after it.
    [Fact]
    public void Text_TheWordsAfterAccept_AreJoinedByOneSpace()
    {
        Assert.Equal("a b", DialogWords.Text(["accept", "a", "b"]));
        Assert.Equal("just one", DialogWords.Text(["accept", "just one"]));
        Assert.Null(DialogWords.Text(["accept"]));
        Assert.Null(DialogWords.Text([]));
    }

    [Fact]
    public void Refused_IsTheOneUsageLine()
    {
        Assert.Equal("dialog takes accept [<text>], dismiss, disarm or nothing", DialogWords.Refused);
        Assert.Equal("dialog takes accept or dismiss", DialogWords.StepRefused);
        Assert.Equal(("accept", "dismiss"), (DialogWords.Accept, DialogWords.Dismiss));
        Assert.Equal(256, DialogWords.MaxText);
    }

    // The words of a command as the tests write them: "" is no word at all, "|" splits the rest.
    private static string[] Args(string words) =>
        words.Length is 0 ? [] : words.Split('|');
}
