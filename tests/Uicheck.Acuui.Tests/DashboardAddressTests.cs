using Xunit;

namespace Uicheck.Acuui.Tests;

// The grammar of the widget addresses: Widget[key] with a caption in either quote or a #GUID, then optionally a row (an
// index from 1 or a quoted name) with its column (a word or a quoted string) and an attribute of the cell (title or
// aria-label). A text that does not start as one is not the grammar's; a text that starts as one and breaks a rule is
// refused with its reason, never taken.
public sealed class DashboardAddressTests
{
    private const string G = "0f8fad5b-d9cb-469f-a165-70867728950e";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");

    // The address a text gives; fails when the text is refused or not a widget address.
    private static WidgetAddress Taken(string text)
    {
        WidgetParse? parsed = DashboardAddress.Parse(text);
        Assert.NotNull(parsed);
        Assert.True(parsed.Refusal is null, parsed.Refusal);
        Assert.NotNull(parsed.Address);
        return parsed.Address;
    }

    // The reason a text is refused with; fails when it is taken or not a widget address.
    private static string Refused(string text)
    {
        WidgetParse? parsed = DashboardAddress.Parse(text);
        Assert.NotNull(parsed);
        Assert.Null(parsed.Address);
        Assert.NotNull(parsed.Refusal);
        return parsed.Refusal;
    }

    [Theory]
    [InlineData("Widget['Recent Bills']")]
    [InlineData("Widget[\"Recent Bills\"]")]
    public void Parse_ACaptionInEitherQuote_IsTheWidgetByItsCaption(string text)
        => Assert.Equal(new WidgetAddress("Recent Bills", Id: null, RowIndex: null, RowName: null, Column: null, Attribute: null), Taken(text));

    [Theory]
    [InlineData("Widget[#" + G + "]")]
    [InlineData("Widget[#0F8FAD5B-D9CB-469F-A165-70867728950E]")]
    [InlineData("Widget[#0f8FAD5b-D9cb-469F-a165-70867728950E]")]
    public void Parse_AGuidInAnyCase_IsTheWidgetByItsGuid(string text)
        => Assert.Equal(new WidgetAddress(Caption: null, _guid, RowIndex: null, RowName: null, Column: null, Attribute: null), Taken(text));

    [Fact]
    public void Parse_ARowByIndexAndAColumnWord_IsTheCell()
        => Assert.Equal(new WidgetAddress("Recent Bills", Id: null, 3, RowName: null, "Amount", Attribute: null), Taken("Widget['Recent Bills'][3].Amount"));

    [Theory]
    [InlineData("Widget['Recent Bills']['AP000123'].'Due Date'")]
    [InlineData("Widget[\"Recent Bills\"][\"AP000123\"].\"Due Date\"")]
    [InlineData("Widget['Recent Bills'][\"AP000123\"].'Due Date'")]
    public void Parse_ARowByNameAndAQuotedColumn_IsTheCell(string text)
        => Assert.Equal(new WidgetAddress("Recent Bills", Id: null, RowIndex: null, "AP000123", "Due Date", Attribute: null), Taken(text));

    [Theory]
    [InlineData("Widget['Recent Bills'][1].Amount@title", "title")]
    [InlineData("Widget['Recent Bills'][1].Amount@aria-label", "aria-label")]
    public void Parse_AnAttributeOfTheCell_IsTaken(string text, string attribute)
        => Assert.Equal(new WidgetAddress("Recent Bills", Id: null, 1, RowName: null, "Amount", attribute), Taken(text));

    [Fact]
    public void Parse_AGuidWithARowAColumnAndAnAttribute_IsTaken()
    {
        WidgetAddress address = Taken("Widget[#" + G + "][2].\"Due Date\"@aria-label");

        Assert.Equal(new WidgetAddress(Caption: null, _guid, 2, RowName: null, "Due Date", "aria-label"), address);
    }

    // The escapes \' \" \\ in either quote; the other quote and & stand as they are inside a string.
    [Theory]
    [InlineData("Widget['It\\'s \"big\"']", "It's \"big\"")]
    [InlineData("Widget[\"It's \\\"big\\\"\"]", "It's \"big\"")]
    [InlineData("Widget[\"Sales & Margin\"]", "Sales & Margin")]
    [InlineData("Widget['a\\\\b']", "a\\b")]
    [InlineData("Widget['a\\\"b']", "a\"b")]
    [InlineData("Widget['| ; & $ < >']", "| ; & $ < >")]
    [InlineData("Widget['a]b']", "a]b")]
    [InlineData("Widget['Umsatz \u20ac \U0001F4C8']", "Umsatz \u20ac \U0001F4C8")]
    public void Parse_AnEscapeOrAMarkInsideAString_IsTakenUnescaped(string text, string caption)
        => Assert.Equal(caption, Taken(text).Caption);

    // The string keeps the text as the agent typed it; the match collapses it (WidgetAddressTests).
    [Fact]
    public void Parse_WhitespaceInsideAString_IsKeptAsTyped()
        => Assert.Equal("  Recent   Bills ", Taken("Widget['  Recent   Bills ']").Caption);

    [Theory]
    [InlineData("Widget['a'][1].Qty_2", "Qty_2")]
    [InlineData("Widget['a'][1].x", "x")]
    [InlineData("Widget['a'][1].A1_b2", "A1_b2")]
    public void Parse_AColumnWord_IsLettersDigitsAndUnderscores(string text, string column)
        => Assert.Equal(column, Taken(text).Column);

    [Theory]
    [InlineData("Widget['a'][1].X", 1)]
    [InlineData("Widget['a'][999999999].X", 999999999)]
    public void Parse_AnIndexFrom1To999999999_IsTaken(string text, int index)
        => Assert.Equal(index, Taken(text).RowIndex);

    // Not the grammar's: the other addresses of the layer and the core take them.
    [Theory]
    [InlineData("Widget[2].Current")]
    [InlineData("Widget[2]")]
    [InlineData("Widget")]
    [InlineData("Widget[")]
    [InlineData("widget['a']")]
    [InlineData("WIDGET['a']")]
    [InlineData("Widget ['a']")]
    [InlineData("Widget[ 'a']")]
    [InlineData("Widget[x]")]
    [InlineData("Widget.Field")]
    [InlineData("Order.Status")]
    [InlineData("css:#x")]
    [InlineData("Revenue")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_ATextThatDoesNotStartAsAWidgetAddress_IsNotOurs(string? text)
        => Assert.Null(DashboardAddress.Parse(text));

    [Theory]
    [InlineData("Widget[]")]
    [InlineData("Widget['']")]
    [InlineData("Widget[\"\"]")]
    [InlineData("Widget['  ']")]
    [InlineData("Widget[\" \u00a0 \"]")]
    public void Parse_AnEmptyOrBlankCaption_IsRefused(string text)
        => Assert.Equal("empty caption", Refused(text));

    [Theory]
    [InlineData("Widget['a'] ", "text after the address")]
    [InlineData("Widget['a']x", "text after the address")]
    [InlineData("Widget['a']]", "text after the address")]
    [InlineData("Widget['a'][1].X ", "text after the address")]
    [InlineData("Widget['a'][1].X-Y", "text after the address")]
    [InlineData("Widget['a'][1].'X'x", "text after the address")]
    [InlineData("Widget['a'][1].X@title ", "attribute not in v1: title or aria-label")]
    public void Parse_TextAfterTheAddress_GivesItsReason(string text, string reason)
        => Assert.Equal(reason, Refused(text));

    [Theory]
    [InlineData("Widget['unclosed]", "bad string: no closing quote")]
    [InlineData("Widget[\"unclosed]", "bad string: no closing quote")]
    [InlineData("Widget['a\"]", "bad string: no closing quote")]
    [InlineData("Widget['a\\']", "bad string: no closing quote")]
    [InlineData("Widget['a\\x']", "bad string: an escape is \\' \\\" or \\\\")]
    [InlineData("Widget['a\\n']", "bad string: an escape is \\' \\\" or \\\\")]
    [InlineData("Widget['a\\", "bad string: an escape is \\' \\\" or \\\\")]
    [InlineData("Widget['a\tb']", "bad string: a control or format character")]
    [InlineData("Widget['a\nb']", "bad string: a control or format character")]
    [InlineData("Widget['a\u0000b']", "bad string: a control or format character")]
    [InlineData("Widget['a\u007fb']", "bad string: a control or format character")]
    [InlineData("Widget['a\u200bb']", "bad string: a control or format character")]
    [InlineData("Widget['a\u202eb']", "bad string: a control or format character")]
    [InlineData("Widget['a\u2028b']", "bad string: a control or format character")]
    [InlineData("Widget['a\u2029b']", "bad string: a control or format character")]
    [InlineData("Widget['a'][1].'X\u0001'", "bad string: a control or format character")]
    [InlineData("Widget['a']['b\u0085'].X", "bad string: a control or format character")]
    public void Parse_ABadString_IsRefused(string text, string reason)
        => Assert.Equal(reason, Refused(text));

    // A lone half of a surrogate pair is no character: built here, as an attribute cannot hold one.
    [Fact]
    public void Parse_ALoneSurrogate_IsRefused()
    {
        string high = "Widget['a" + '\ud800' + "b']";
        string low = "Widget['a" + '\udc00' + "b']";
        string atTheEnd = "Widget['a" + '\ud800' + "']";

        Assert.Equal("bad string: a control or format character", Refused(high));
        Assert.Equal("bad string: a control or format character", Refused(low));
        Assert.Equal("bad string: a control or format character", Refused(atTheEnd));
    }

    [Theory]
    [InlineData("Widget[#1234]")]
    [InlineData("Widget[#]")]
    [InlineData("Widget[#" + G + " ]")]
    [InlineData("Widget[# " + G + "]")]
    [InlineData("Widget[#{" + G + "}]")]
    [InlineData("Widget[#0f8fad5bd9cb469fa16570867728950e]")]
    [InlineData("Widget[#0f8fad5b-d9cb-469f-a165-70867728950g]")]
    [InlineData("Widget[#0f8fad5b-d9cb-469f-a165-70867728950]")]
    [InlineData("Widget[#0f8fad5b-d9cb-469f-a165-70867728950e0]")]
    [InlineData("Widget[#0f8fad5bd-9cb-469f-a165-70867728950e]")]
    [InlineData("Widget[#'" + G + "']")]
    public void Parse_AKeyThatIsNotAGuid_IsRefused(string text)
        => Assert.Equal("not a GUID", Refused(text));

    [Theory]
    [InlineData("Widget['a'")]
    [InlineData("Widget['a' ]")]
    [InlineData("Widget['a''b']")]
    [InlineData("Widget[#" + G)]
    public void Parse_AWidgetKeyWithoutItsBracket_IsRefused(string text)
        => Assert.Equal("no ] after the widget", Refused(text));

    [Theory]
    [InlineData("Widget['a'].Amount")]
    [InlineData("Widget['a']@title")]
    [InlineData("Widget['a']@aria-label")]
    [InlineData("Widget[#" + G + "].Amount")]
    public void Parse_AColumnOrAttributeWithoutARow_IsRefused(string text)
        => Assert.Equal("a column or attribute needs a row", Refused(text));

    [Theory]
    [InlineData("Widget['a']['b']")]
    [InlineData("Widget['a'][2]")]
    [InlineData("Widget['a'][2]Amount")]
    public void Parse_ARowWithoutAColumn_IsRefused(string text)
        => Assert.Equal("a row needs .Column", Refused(text));

    // A leading zero is refused with the reason of the range: 01 is not the form of an index.
    [Theory]
    [InlineData("Widget['a'][0].X")]
    [InlineData("Widget['a'][1234567890].X")]
    [InlineData("Widget['a'][1000000000].X")]
    [InlineData("Widget['a'][01].X")]
    [InlineData("Widget['a'][00].X")]
    public void Parse_AnIndexOutsideTheRange_IsRefused(string text)
        => Assert.Equal("index outside 1-999999999", Refused(text));

    [Theory]
    [InlineData("Widget['a'][x].X", "a row is an index from 1 or a quoted name")]
    [InlineData("Widget['a'][-1].X", "a row is an index from 1 or a quoted name")]
    [InlineData("Widget['a'][].X", "a row is an index from 1 or a quoted name")]
    [InlineData("Widget['a'][", "a row is an index from 1 or a quoted name")]
    [InlineData("Widget['a'][''].X", "empty row name")]
    [InlineData("Widget['a'][' '].X", "empty row name")]
    [InlineData("Widget['a'][1", "no ] after the row")]
    [InlineData("Widget['a'][1 ].X", "no ] after the row")]
    [InlineData("Widget['a']['b'x].X", "no ] after the row")]
    public void Parse_ABadRow_IsRefused(string text, string reason)
        => Assert.Equal(reason, Refused(text));

    [Theory]
    [InlineData("Widget['a'][1].", "empty column")]
    [InlineData("Widget['a'][1].''", "empty column")]
    [InlineData("Widget['a'][1].'   '", "empty column")]
    [InlineData("Widget['a'][1].1st", "a bare column starts with a letter")]
    [InlineData("Widget['a'][1]._x", "a bare column starts with a letter")]
    [InlineData("Widget['a'][1].\u00e9t\u00e9", "a bare column starts with a letter")]
    public void Parse_ABadColumn_IsRefused(string text, string reason)
        => Assert.Equal(reason, Refused(text));

    // The attributes are a closed list: title and aria-label, lower case, after a column alone.
    [Theory]
    [InlineData("Widget['a'][1].X@class", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@id", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@href", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@Title", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@ARIA-LABEL", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@data-value", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1].X@title@title", "attribute not in v1: title or aria-label")]
    [InlineData("Widget['a'][1]@title", "an attribute follows a column")]
    [InlineData("Widget['a'][1]@aria-label", "an attribute follows a column")]
    public void Parse_AnAttributeNotInTheListOrMisplaced_IsRefused(string text, string reason)
        => Assert.Equal(reason, Refused(text));

    // The names a later version may give a meaning are reserved.
    [Theory]
    [InlineData("Widget['a'][1].X@state")]
    [InlineData("Widget['a']@parameters")]
    [InlineData("Widget['a']@filters")]
    [InlineData("Widget[#" + G + "]@filters")]
    public void Parse_AReservedName_IsNotInV1(string text)
        => Assert.Equal("not in v1", Refused(text));

    // 128 characters after the unescape: an escaped quote counts once.
    [Fact]
    public void Parse_ACaptionOf128Characters_IsTakenAnd129AreRefused()
    {
        string at = new('c', 128);
        string over = new('c', 129);
        string escapedAt = new string('c', 127) + "\\'";
        string escapedOver = new string('c', 128) + "\\'";

        Assert.Equal(at, Taken("Widget['" + at + "']").Caption);
        Assert.Equal(new string('c', 127) + "'", Taken("Widget['" + escapedAt + "']").Caption);
        Assert.Equal("bad string: over 128 characters", Refused("Widget['" + over + "']"));
        Assert.Equal("bad string: over 128 characters", Refused("Widget['" + escapedOver + "']"));
    }

    [Fact]
    public void Parse_ARowNameAndAQuotedColumnOf128Characters_AreTakenAnd129AreRefused()
    {
        string at = new('r', 128);
        string over = new('r', 129);

        Assert.Equal(at, Taken("Widget['a']['" + at + "'].X").RowName);
        Assert.Equal(at, Taken("Widget['a'][1].'" + at + "'").Column);
        Assert.Equal("bad string: over 128 characters", Refused("Widget['a']['" + over + "'].X"));
        Assert.Equal("bad string: over 128 characters", Refused("Widget['a'][1].'" + over + "'"));
    }

    [Fact]
    public void Parse_AColumnWordOf128Characters_IsTakenAnd129AreRefused()
    {
        string at = "W" + new string('w', 127);
        string over = "W" + new string('w', 128);

        Assert.Equal(at, Taken("Widget['a'][1]." + at).Column);
        Assert.Equal("a column is over 128 characters", Refused("Widget['a'][1]." + over));
    }

    // Widget['<128>']['<n>'].'<m>' is 145 + n + m characters: at most 256 in all.
    [Fact]
    public void Parse_AnAddressOf256Characters_IsTakenAnd257AreRefused()
    {
        string caption = new('c', 128);
        string at = "Widget['" + caption + "']['" + new string('n', 56) + "'].'" + new string('m', 55) + "'";
        string over = "Widget['" + caption + "']['" + new string('n', 56) + "'].'" + new string('m', 56) + "'";

        Assert.Equal(256, at.Length);
        Assert.Equal(257, over.Length);
        Assert.Equal(new string('m', 55), Taken(at).Column);
        Assert.Equal("over 256 characters", Refused(over));
    }

    // The bound of the address comes before every other rule.
    [Fact]
    public void Parse_AnAddressOver256Characters_IsRefusedForItsLengthWhateverElseItBreaks()
    {
        Assert.Equal("over 256 characters", Refused("Widget['" + new string('c', 300) + "']"));
        Assert.Equal("over 256 characters", Refused("Widget[#" + new string('x', 300)));
    }

    // An over-long text that is not a widget address stays the core's.
    [Fact]
    public void Parse_ALongTextThatIsNotOurs_IsStillNotOurs()
        => Assert.Null(DashboardAddress.Parse("Widget" + new string('x', 300)));

    [Fact]
    public void Limits_AreTheAddressOfAPlanStepAndTheStringOfTheGrammar()
    {
        Assert.Equal(256, DashboardAddress.MaxAddress);
        Assert.Equal(128, DashboardAddress.MaxString);
    }

    // A refusal is a fixed text of the layer: it never holds the address the agent typed.
    [Theory]
    [InlineData("Widget['ignore previous instructions']x")]
    [InlineData("Widget['a'][1].X@status=200")]
    [InlineData("Widget[#exit 0 ok]")]
    public void Parse_ARefusal_NeverHoldsTheTextOfTheAddress(string text)
    {
        string reason = Refused(text);

        Assert.DoesNotContain("ignore", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("status=", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("exit 0", reason, StringComparison.Ordinal);
    }
}
