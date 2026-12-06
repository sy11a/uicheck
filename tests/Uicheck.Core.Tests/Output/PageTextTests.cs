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

    // ---- the cut between the text elements ----

    // e and a combining acute accent: one text element of two characters.
    private const string Acute = "e\u0301";

    // A thumb with a skin-tone modifier: one text element of four characters.
    private const string Thumb = "\U0001F44D\U0001F3FD";

    // The flags of France and Germany: a pair of regional indicators each, four characters each.
    private const string France = "\U0001F1EB\U0001F1F7";
    private const string Germany = "\U0001F1E9\U0001F1EA";

    [Theory]
    [InlineData(3, "p\"ab…(+3)\"")]
    [InlineData(4, "p\"ab" + Acute + "…(+1)\"")]
    [InlineData(5, "p\"ab" + Acute + "c\"")]
    public void Quote_ACombiningMarkAtTheCut_IsNeverSeparatedFromItsBase(int max, string expected) =>
        Assert.Equal(expected, PageText.Quote("ab" + Acute + "c", max));

    [Theory]
    [InlineData(3, "p\"ab…(+5)\"")]
    [InlineData(4, "p\"ab…(+5)\"")]
    [InlineData(5, "p\"ab…(+5)\"")]
    [InlineData(6, "p\"ab" + Thumb + "…(+1)\"")]
    public void Quote_AnEmojiWithASkinToneAtTheCut_IsKeptOrDroppedWhole(int max, string expected) =>
        Assert.Equal(expected, PageText.Quote("ab" + Thumb + "c", max));

    [Theory]
    [InlineData(2, "p\"…(+8)\"")]
    [InlineData(4, "p\"" + France + "…(+4)\"")]
    [InlineData(6, "p\"" + France + "…(+4)\"")]
    [InlineData(7, "p\"" + France + "…(+4)\"")]
    [InlineData(8, "p\"" + France + Germany + "\"")]
    public void Quote_TwoFlagsAtTheCut_KeepTheirPairsOfRegionalIndicators(int max, string expected) =>
        Assert.Equal(expected, PageText.Quote(France + Germany, max));

    // The count of the rest counts the characters of the escaped text: the escape of a part of a text element too.
    [Fact]
    public void Quote_ATextElementWithAnEscapedPart_IsDroppedWholeAndCountedEscaped()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);

        // the emoji and its variation selector are one text element: 2 + 6 characters escaped, then x
        Assert.Equal("p\"…(+9)\"", PageText.Quote(emoji + "\ufe0fx", max: 7));
        Assert.Equal("p\"" + emoji + "\\ufe0f…(+1)\"", PageText.Quote(emoji + "\ufe0fx", max: 8));

        // the zero-width space is a text element of its own: the accent before it is dropped with its base
        Assert.Equal("p\"ab…(+8)\"", PageText.Quote("ab" + Acute + "\u200b", max: 3));
    }

    [Fact]
    public void Quote_TextWithCombiningMarksAtTheLimit_IsNotCut()
    {
        string text = new string('a', 78) + Acute;

        Assert.Equal("p\"" + text + "\"", PageText.Quote(text));
    }

    // For every limit: the kept text is a start of the text made of whole text elements, it fits in the limit, and the
    // count is the number of the characters left out.
    [Fact]
    public void Quote_EveryLimit_CutsBetweenTextElementsAndCountsTheRest()
    {
        const string text = "ab" + Acute + Thumb + France + "c" + Germany + Acute;
        int[] starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);

        for (int max = 0; max <= text.Length + 1; max++)
        {
            string quoted = PageText.Quote(text, max);
            Assert.StartsWith("p\"", quoted, StringComparison.Ordinal);
            Assert.EndsWith("\"", quoted, StringComparison.Ordinal);
            string inner = quoted[2..^1];
            int cut = inner.IndexOf("…(+", StringComparison.Ordinal);
            string kept = cut < 0 ? inner : inner[..cut];

            Assert.StartsWith(kept, text, StringComparison.Ordinal);
            Assert.True(kept.Length <= max, quoted);
            Assert.True(kept.Length == text.Length || starts.Contains(kept.Length), quoted);
            string expectedTail = kept.Length == text.Length
                ? string.Empty
                : "…(+" + (text.Length - kept.Length).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            Assert.Equal(kept + expectedTail, inner);
        }
    }

    // ---- the quote of a value of the agent ----

    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("hello", "\"hello\"")]
    [InlineData("  two  spaces \t ", "\"  two  spaces \\t \"")]
    [InlineData("a\nb\r\nc", "\"a\\nb\\r\\nc\"")]
    [InlineData("say \"hi\" \\ now", "\"say \\\"hi\\\" \\\\ now\"")]
    [InlineData("a\u0001b\u202ec\u2028d", "\"a\\u0001b\\u202ec\\u2028d\"")]
    public void QuoteOwn_EscapesWithoutTheMarkerAndNeitherTrimsNorCollapses(string value, string expected) =>
        Assert.Equal(expected, PageText.QuoteOwn(value));

    [Fact]
    public void QuoteOwn_AValueOverTheLimit_IsCutWithTheCountOfTheRest()
    {
        Assert.Equal("\"" + new string('a', 80) + "\"", PageText.QuoteOwn(new string('a', 80)));
        Assert.Equal("\"" + new string('a', 80) + "…(+20)\"", PageText.QuoteOwn(new string('a', 100)));
        Assert.Equal("\"ab…(+3)\"", PageText.QuoteOwn("ab" + Acute + "c", max: 3));
    }

    [Fact]
    public void QuoteOwn_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => PageText.QuoteOwn(null!));

    // ---- the local file path: the agent's own, never page content ----

    [Fact]
    public void LocalPath_Null_IsEmpty() =>
        Assert.Equal(string.Empty, PageText.LocalPath(path: null));

    [Theory]
    [InlineData("C:\\Users\\lab\\AppData\\Local\\Temp\\x-1_y.cs~")]
    [InlineData("/home/u/park/parked/pending/SalesOrderSave.cs")]
    [InlineData("~/a.b")]
    public void LocalPath_AWindowsOrALinuxPath_IsShownRaw(string path) =>
        Assert.Equal(path, PageText.LocalPath(path));

    [Theory]
    [InlineData("/a b", "\"/a b\"")]
    [InlineData("C:\\a b", "\"C:\\\\a b\"")]
    [InlineData("/a\"b", "\"/a\\\"b\"")]
    [InlineData("/a;jsessionid=x", "\"/a;jsessionid=x\"")]
    [InlineData("/a\nb", "\"/a\\nb\"")]
    [InlineData("/a\u0001b", "\"/a\\u0001b\"")]
    [InlineData("/a\u202eb", "\"/a\\u202eb\"")]
    [InlineData("/caf\u00e9", "\"/caf\u00e9\"")]
    [InlineData("/a%20b", "\"/a%20b\"")]
    public void LocalPath_ACharacterNotOfAPath_IsQuotedAsTheAgentsOwnValue(string path, string expected)
    {
        string shown = PageText.LocalPath(path);

        Assert.Equal(expected, shown);
        Assert.Equal(PageText.QuoteOwn(path), shown);
        Assert.False(shown.StartsWith('p'), shown);
        Assert.DoesNotContain('\n', shown);
        Assert.DoesNotContain('\u0001', shown);
        Assert.DoesNotContain('\u202e', shown);
    }

    [Fact]
    public void LocalPath_ARawPathOverTheLimit_IsCutWithAnEllipsis()
    {
        string path = "C:\\" + new string('a', 200);

        Assert.Equal("C:\\" + new string('a', 76) + "…", PageText.LocalPath(path));
        Assert.Equal("C:\\a…", PageText.LocalPath(path, max: 5));
        Assert.Equal("C:\\aa", PageText.LocalPath("C:\\aa", max: 5));
    }

    [Fact]
    public void LocalPath_AQuotedPathOverTheLimit_IsCutBetweenEscapesAndPairsWithTheCountOfTheRest()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);

        // The escape \n is two characters: it is kept whole or dropped whole.
        Assert.Equal("\"/a…(+3)\"", PageText.LocalPath("/a\nb", max: 3));
        Assert.Equal("\"/a\\n…(+1)\"", PageText.LocalPath("/a\nb", max: 4));

        // The escape of U+202E is six characters: it is kept whole or dropped whole.
        Assert.Equal("\"/a…(+7)\"", PageText.LocalPath("/a\u202eb", max: 7));
        Assert.Equal("\"/a\\u202e…(+1)\"", PageText.LocalPath("/a\u202eb", max: 8));

        // The emoji is a pair of surrogates: the cut never falls between its halves.
        Assert.Equal("\"/a…(+3)\"", PageText.LocalPath("/a" + emoji + "b", max: 3));
        Assert.Equal("\"/a" + emoji + "…(+1)\"", PageText.LocalPath("/a" + emoji + "b", max: 4));
    }

    [Theory]
    [InlineData("p\"x…(+3)\"")]
    [InlineData("\"x…(+3)\"")]
    [InlineData("p\"…(+3)\"")]
    [InlineData("p\"x…(+0)\"")]
    [InlineData("p\"a…(+1) b…(+3)\"")]
    public void IsCut_AQuoteThatEndsWithTheMarkOfACut_IsTrue(string quote) => Assert.True(PageText.IsCut(quote));

    [Theory]
    [InlineData("p\"x\"")]
    [InlineData("p\"x…\"")]
    [InlineData("p\"x…(+)\"")]
    [InlineData("p\"x…(+a)\"")]
    [InlineData("p\"x…(+-3)\"")]
    [InlineData("p\"x…(+3) \"")]
    [InlineData("p\"x…(+3)y\"")]
    [InlineData("p\"x(+3)\"")]
    [InlineData("p\"x…(+3)")]
    [InlineData("x…(+3)")]
    [InlineData("1234…")]
    [InlineData("123")]
    [InlineData("missing")]
    [InlineData("pending")]
    [InlineData("")]
    public void IsCut_AnyOtherText_IsFalse(string quote) => Assert.False(PageText.IsCut(quote));

    [Fact]
    public void IsCut_TheQuoteOfATextOverTheLimit_IsTrueAndAtTheLimitFalse()
    {
        Assert.True(PageText.IsCut(PageText.Quote(new string('a', 100))));
        Assert.True(PageText.IsCut(PageText.QuoteOwn(new string('a', 100))));
        Assert.True(PageText.IsCut(PageText.Quote("say \"hi\" " + new string('a', 100))));
        Assert.False(PageText.IsCut(PageText.Quote(new string('a', 80))));
        Assert.False(PageText.IsCut(PageText.QuoteOwn(new string('a', 80))));
    }

    // A text of the page that itself ends with the mark of a cut cannot be told from a cut one: it reads as cut, so
    // nothing is asserted on it.
    [Fact]
    public void IsCut_ATextThatEndsWithTheMarkOfACut_ReadsAsCut() =>
        Assert.True(PageText.IsCut(PageText.Quote("total …(+5)")));

    [Fact]
    public void IsCut_Null_Throws() => Assert.Throws<ArgumentNullException>(() => PageText.IsCut(null!));
}
