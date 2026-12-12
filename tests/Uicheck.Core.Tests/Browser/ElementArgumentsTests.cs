using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The strict count of the words of a command of an element: the static lookup the client of the do command uses, and the
// shapes of the address that carry a suffix of a read (the count, the box or the style of the element).
public sealed class ElementArgumentsTests
{
    [Theory]
    [InlineData("act", 1)]
    [InlineData("get", 1)]
    [InlineData("shot", 1)]
    [InlineData("set", 2)]
    [InlineData("press", 2)]
    public void ArgumentMaximums_NameTheMostWordsOfEachCommand(string command, int most) =>
        Assert.Equal(most, ElementCommand.ArgumentMaximums[command]);

    [Theory]
    [InlineData("act", 2, "act takes one argument")]
    [InlineData("get", 2, "get takes one argument")]
    [InlineData("shot", 2, "shot takes one argument")]
    [InlineData("set", 3, "set takes two arguments")]
    [InlineData("press", 3, "press takes a key and maybe an address")]
    public void TooManyLine_OneWordPastTheMost_NamesTheCommand(string command, int count, string line) =>
        Assert.Equal(line, ElementCommand.TooManyLine(command, count));

    [Theory]
    [InlineData("act", 0)]
    [InlineData("act", 1)]
    [InlineData("get", 1)]
    [InlineData("shot", 1)]
    [InlineData("set", 2)]
    [InlineData("press", 2)]
    [InlineData("find", 9)]
    [InlineData("tree", 9)]
    [InlineData("open", 9)]
    public void TooManyLine_WordsTheCommandTakes_IsNull(string command, int count) =>
        Assert.Null(ElementCommand.TooManyLine(command, count));

    // The suffixes that split: the @ is outside quotes and brackets, and the word after the last one is a suffix in full.
    [Theory]
    [InlineData("css:.m@count")]
    [InlineData("css:.m@box")]
    [InlineData("css:.m@style:color")]
    [InlineData("css:.m@style:font-size,font-weight")]
    [InlineData("css:.m@style:a,b,c,d,e,f,g,h")]
    [InlineData("role:button@count")]
    [InlineData("role:button[name=\"a@b\"]@count")]
    [InlineData("css:.k[data-k='a@b']@count")]
    [InlineData("css:.k[data-k=\"a@b\"]@box")]
    [InlineData("css:button:has-text('a@b')@count")]
    [InlineData("css:button:has-text(\"a@b\")@count")]
    [InlineData("testid:a@count")]
    [InlineData("testid:a@b@count")]
    [InlineData("css:[title=\"a\\\"b\"]@count")]
    [InlineData("css:[title='a\\'b']@box")]
    public void CarriesSuffix_ASuffixInFull_IsTrue(string text) =>
        Assert.True(AddressResolver.CarriesSuffix(text), text);

    // No suffix, or one the grammar refuses (the resolution says the bad suffix; the shapes carry none here).
    [Theory]
    [InlineData("css:.m")]
    [InlineData("css:.k[data-k='a@b']")]
    [InlineData("css:.k[data-k=\"a@b\"]")]
    [InlineData("role:button[name=\"a@b\"]")]
    [InlineData("css:button:has-text('a@count')")]
    [InlineData("testid:a@b")]
    [InlineData("testid:a@count@b")]
    [InlineData("ref:e12@count")]
    [InlineData("a@count")]
    [InlineData("Ship@box")]
    [InlineData("css:.m@x@count")]
    [InlineData("css:.m@count@b")]
    [InlineData("css:.m@COUNT")]
    [InlineData("css:.m@countdown")]
    [InlineData("css:.m@count ")]
    [InlineData("css:.m@style:")]
    [InlineData("css:.m@style:a,")]
    [InlineData("css:.m@style:Font-Size")]
    [InlineData("css:.m@style:font_size")]
    [InlineData("css:.m@style:a,b,c,d,e,f,g,h,i")]
    // An escaped quote inside a quote does not close it: the @ after it is still inside the string.
    [InlineData("css:[title=\"a\\\"@count\"]")]
    [InlineData("css:[title='a\\'@count']")]
    // Outside a quote a backslash is an ordinary symbol: the escaped @ is an outside @, and @b is no suffix.
    [InlineData("css:#a\\@b")]
    // A lone backslash at the end: inside a quote the quote stays open; outside it turns nothing.
    [InlineData("css:[title=\"a@count\\")]
    [InlineData("css:.m@count\\")]
    public void CarriesSuffix_NoSuffixInFull_IsFalse(string text) =>
        Assert.False(AddressResolver.CarriesSuffix(text), text);
}
