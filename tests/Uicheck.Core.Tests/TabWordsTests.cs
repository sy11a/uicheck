using Xunit;

namespace Uicheck.Core.Tests;

// The words of the tab command, shared by the command, the plans and the parked tests: a tab (t<n> or <n>), new and a
// target, or close and a tab. Anything else is refused with one fixed line.
public sealed class TabWordsTests
{
    [Theory]
    [InlineData("t1", 1)]
    [InlineData("t2", 2)]
    [InlineData("2", 2)]
    [InlineData("t10", 10)]
    [InlineData("007", 7)]
    [InlineData("t999999999", 999_999_999)]
    public void Number_ATabAsTheAgentNamesIt_IsItsNumber(string word, int number) => Assert.Equal(number, TabWords.Number(word));

    // No tab 0, no sign, no space, no other letter, no more than nine digits, no digits of other scripts.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("t")]
    [InlineData("t0")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("t-1")]
    [InlineData("+2")]
    [InlineData(" 2")]
    [InlineData("2 ")]
    [InlineData("T2")]
    [InlineData("tt2")]
    [InlineData("t2x")]
    [InlineData("tab2")]
    [InlineData("t1234567890")]
    [InlineData("1234567890")]
    [InlineData("t٢")]
    [InlineData("new")]
    [InlineData("close")]
    public void Number_AnyOtherWord_IsNull(string? word) => Assert.Null(TabWords.Number(word));

    [Theory]
    [InlineData("t2")]
    [InlineData("3")]
    [InlineData("new|/__tabs")]
    [InlineData("new|SO301000")]
    [InlineData("new|t2")]
    [InlineData("close|t2")]
    [InlineData("close|1")]
    public void Fit_TheThreeForms_Fit(string words) => Assert.True(TabWords.Fit(words.Split('|')), words);

    // new needs a target, close needs a tab, a switch takes one tab and nothing more, and the words are case-sensitive.
    [Theory]
    [InlineData("")]
    [InlineData("new")]
    [InlineData("close")]
    [InlineData("t0")]
    [InlineData("tx")]
    [InlineData("new|")]
    [InlineData("close|x")]
    [InlineData("close|t0")]
    [InlineData("close|t2|t3")]
    [InlineData("new|/a|/b")]
    [InlineData("t2|t3")]
    [InlineData("NEW|/a")]
    [InlineData("Close|t2")]
    [InlineData("open|/a")]
    public void Fit_AnythingElse_DoesNotFit(string words)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        Assert.False(TabWords.Fit(args), words);
    }

    [Fact]
    public void Refused_IsTheOneUsageLine()
    {
        Assert.Equal("tab takes t<n>, new <target> or close t<n>", TabWords.Refused);
        Assert.Equal(("new", "close"), (TabWords.New, TabWords.Close));
    }
}
