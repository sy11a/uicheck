using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// Issue #138: the failures that say the browser refused to parse a selector. Only a failure of Playwright that is not a
// timeout counts; the exceptions of Playwright are made by name (this tier names no Playwright symbol).
public sealed class SelectorErrorTests
{
    private static Exception OfPlaywright(string typeName, string message)
    {
        Type type = Type.GetType("Microsoft.Playwright." + typeName + ", Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(type, message)!;
    }

    // The words of the selector parser of Playwright, as its InvalidSelectorError and the unknown engine say them.
    [Theory]
    [InlineData("Unexpected token \")\" while parsing css selector \")\". Did you mean to CSS.escape it?")]
    [InlineData("Unexpected end of selector while parsing selector `div[`")]
    [InlineData("Malformed selector: css=div[")]
    [InlineData("Unknown engine \"css\" while parsing selector css:.a")]
    [InlineData("\"nth\" engine selector cannot be first")]
    [InlineData("\"internal:has\" is only allowed as the first selector token")]
    [InlineData("Failed to execute 'querySelectorAll' on 'Document': '[[[' is not a valid selector.")]
    public void IsInvalidSelector_APlaywrightFailureWithTheWordsOfItsParser_IsTrue(string message)
        => Assert.True(SelectorError.IsInvalidSelector(OfPlaywright("PlaywrightException", message)));

    [Theory]
    [InlineData("Target page, context or browser has been closed")]
    [InlineData("net::ERR_CONNECTION_REFUSED at http://127.0.0.1:1/")]
    [InlineData("Element is not an <input>, <textarea> or <select> element")]
    [InlineData("")]
    public void IsInvalidSelector_AnotherPlaywrightFailure_IsFalse(string message)
        => Assert.False(SelectorError.IsInvalidSelector(OfPlaywright("PlaywrightException", message)));

    // The words decide only for a failure of Playwright: a timeout, or a failure of anything else, never.
    [Fact]
    public void IsInvalidSelector_ATimeoutOrAFailureNotOfPlaywright_IsFalse()
    {
        const string words = "Unexpected token \")\" while parsing css selector \")\"";

        Assert.False(SelectorError.IsInvalidSelector(new TimeoutException(words)));
        Assert.False(SelectorError.IsInvalidSelector(new InvalidOperationException(words)));
        Assert.False(SelectorError.IsInvalidSelector(new FormatException("Malformed selector")));
    }
}
