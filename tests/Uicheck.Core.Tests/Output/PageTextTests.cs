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

    [Fact]
    public void Path_Null_IsEmpty() =>
        Assert.Equal(string.Empty, PageText.Path(path: null));

    [Fact]
    public void Path_SafePath_IsRaw() =>
        Assert.Equal("/api/save-1_x.js~", PageText.Path("/api/save-1_x.js~"));

    [Fact]
    public void Path_Percent_IsQuoted() =>
        Assert.Equal("p\"/a%20b\"", PageText.Path("/a%20b"));

    [Fact]
    public void Path_MatrixParameters_AreDropped() =>
        Assert.Equal("/a/b", PageText.Path("/a/b;jsessionid=x"));

    [Theory]
    [InlineData(0x0085, " ")] // U+0085 is whitespace: Collapse makes it a space before Escape runs.
    [InlineData(0x202E, "\\u202e")]
    [InlineData(0x2067, "\\u2067")]
    [InlineData(0x200B, "\\u200b")]
    [InlineData(0xFEFF, "\\ufeff")]
    public void Quote_HiddenCharacter_IsEscaped(int hidden, string escaped) =>
        Assert.Equal("p\"a" + escaped + "b\"", PageText.Quote("a" + (char)hidden + "b"));

    [Fact]
    public void Quote_TagBlockCharacter_IsEscapedAsItsUnits()
    {
        string quoted = PageText.Quote("a" + char.ConvertFromUtf32(0xE0041) + "b");

        Assert.Equal("p\"a\\udb40\\udc41b\"", quoted);
    }

    [Theory]
    [InlineData(0x061C, "\\u061c")]
    [InlineData(0x180E, "\\u180e")]
    [InlineData(0x2061, "\\u2061")]
    [InlineData(0x206A, "\\u206a")]
    [InlineData(0xFFF9, "\\ufff9")]
    [InlineData(0x2028, " ")] // Whitespace: Collapse makes it a space before Escape runs.
    [InlineData(0x2029, " ")] // Whitespace: Collapse makes it a space before Escape runs.
    [InlineData(0xE000, "\\ue000")]
    [InlineData(0x0378, "\\u0378")]
    [InlineData(0xD800, "\\ud800")]
    [InlineData(0xDC00, "\\udc00")]
    public void Quote_FormatOtherAndLoneSurrogate_AreEscaped(int codePoint, string escaped) =>
        Assert.Equal("p\"a" + escaped + "b\"", PageText.Quote("a" + (char)codePoint + "b"));

    [Theory]
    [InlineData(0x00E9)]
    [InlineData(0x4E2D)]
    [InlineData(0x1F600)]
    public void Quote_AccentedCjkAndEmoji_StayRaw(int codePoint)
    {
        string text = char.ConvertFromUtf32(codePoint);

        Assert.Equal("p\"" + text + "\"", PageText.Quote(text));
    }

    [Fact]
    public void Quote_LimitInsideAnEscape_EndsAtPieceBoundaryAndCountsDroppedOutput() =>
        Assert.Equal("p\"ab…(+8)\"", PageText.Quote("ab" + (char)0x200B + "cd", max: 4));

    [Fact]
    public void Quote_LimitBetweenHalvesOfEmoji_DropsThePairWhole()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);

        Assert.Equal("p\"ab…(+3)\"", PageText.Quote("ab" + emoji + "c", max: 3));
    }

    [Fact]
    public void Quote_LimitAfterEmoji_KeepsThePairWhole()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);

        Assert.Equal("p\"ab" + emoji + "…(+1)\"", PageText.Quote("ab" + emoji + "c", max: 4));
    }

    [Theory]
    [InlineData(0x034F, "\\u034f")]
    [InlineData(0x115F, "\\u115f")]
    [InlineData(0x17B4, "\\u17b4")]
    [InlineData(0x180B, "\\u180b")]
    [InlineData(0x180F, "\\u180f")]
    [InlineData(0x3164, "\\u3164")]
    [InlineData(0xFE0F, "\\ufe0f")]
    [InlineData(0xFFA0, "\\uffa0")]
    public void Quote_DefaultIgnorable_IsEscaped(int codePoint, string escaped) =>
        Assert.Equal("p\"a" + escaped + "b\"", PageText.Quote("a" + (char)codePoint + "b"));

    [Fact]
    public void Quote_VariationSelectorSupplement_IsEscapedAsTwoUnits()
    {
        string quoted = PageText.Quote("a" + char.ConvertFromUtf32(0xE0100) + "b");

        Assert.Equal("p\"a\\udb40\\udd00b\"", quoted);
    }

    [Fact]
    public void Quote_EmojiThenSelector_KeepsEmojiRawAndEscapesSelector()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);

        Assert.Equal("p\"" + emoji + "\\ufe0f\"", PageText.Quote(emoji + (char)0xFE0F));
    }

    [Fact]
    public void Quote_LongText_CountsTheDroppedCharacters() =>
        Assert.Equal("p\"" + new string('a', 80) + "…(+9920)\"", PageText.Quote(new string('a', 10_000)));

    [Theory]
    [InlineData("/a b", "p\"/a b\"")]
    [InlineData("/a\"b", "p\"/a\\\"b\"")]
    public void Path_UnsafeCharacter_IsQuoted(string path, string expected) =>
        Assert.Equal(expected, PageText.Path(path));

    [Fact]
    public void Path_LongSafePath_IsCutWithEllipsis()
    {
        string shown = PageText.Path("/" + new string('a', 200));

        Assert.Equal(80, shown.Length);
        Assert.EndsWith("…", shown, StringComparison.Ordinal);
    }
}
