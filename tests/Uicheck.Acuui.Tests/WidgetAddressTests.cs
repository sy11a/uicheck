using Xunit;

namespace Uicheck.Acuui.Tests;

// The widget an address names: by its GUID compared as a GUID (either case), or by its caption compared as visible text
// (trimmed, whitespace runs collapsed to one space, then ordinal and case-sensitive). A caption address never names a
// widget by its GUID, a GUID address never names one by its caption, and a widget with no caption is named by its GUID
// alone.
public sealed class WidgetAddressTests
{
    private const string G = "0f8fad5b-d9cb-469f-a165-70867728950e";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Guid _other = Guid.ParseExact("7a1a0000-0000-4000-8000-000000000001", "D");

    // The address of a text the grammar takes.
    private static WidgetAddress Address(string text)
    {
        WidgetParse? parsed = DashboardAddress.Parse(text);
        Assert.NotNull(parsed);
        Assert.NotNull(parsed.Address);
        return parsed.Address;
    }

    [Theory]
    [InlineData("Widget[#" + G + "]")]
    [InlineData("Widget[#0F8FAD5B-D9CB-469F-A165-70867728950E]")]
    public void Names_AGuidAddress_NamesTheWidgetOfThatGuidInEitherCase(string text)
    {
        WidgetAddress address = Address(text);

        Assert.True(address.Names(_guid, caption: null));
        Assert.True(address.Names(Guid.ParseExact(G.ToUpperInvariant(), "D"), "Recent Bills"));
        Assert.False(address.Names(_other, caption: null));
    }

    // The caption of the page and of the address both go to their visible form.
    [Theory]
    [InlineData("Widget['Recent Bills']", "Recent Bills")]
    [InlineData("Widget['Recent Bills']", "  Recent   Bills ")]
    [InlineData("Widget['Recent Bills']", "Recent\n\tBills")]
    [InlineData("Widget['Recent Bills']", "Recent\u00a0Bills")]
    [InlineData("Widget['  Recent   Bills ']", "Recent Bills")]
    [InlineData("Widget[\"Recent Bills\"]", " Recent Bills\r\n")]
    public void Names_ACaptionAddress_NamesTheWidgetWhoseCaptionReadsTheSame(string text, string caption)
        => Assert.True(Address(text).Names(_guid, caption));

    [Theory]
    [InlineData("Widget['Recent Bills']", "recent bills")]
    [InlineData("Widget['Recent Bills']", "Recent Bill")]
    [InlineData("Widget['Recent Bills']", "RecentBills")]
    [InlineData("Widget['Recent Bills']", "Recent Bills 2")]
    [InlineData("Widget['Recent Bills']", "Recent-Bills")]
    [InlineData("Widget['Open Orders']", "Open Orders\u200b")]
    public void Names_ACaptionAddress_DoesNotNameAnotherCaptionOrCase(string text, string caption)
        => Assert.False(Address(text).Names(_guid, caption));

    // A widget with no caption is named by its GUID alone; a caption that reads as the GUID names no widget by GUID.
    [Fact]
    public void Names_ACaptionAddress_NeverNamesAWidgetWithoutACaptionOrByItsGuid()
    {
        Assert.False(Address("Widget['Recent Bills']").Names(_guid, caption: null));
        Assert.False(Address("Widget['" + G + "']").Names(_guid, caption: null));
        Assert.False(Address("Widget['#" + G + "']").Names(_guid, "Other"));
    }

    // A GUID address names a widget by its GUID only, whatever its caption reads.
    [Fact]
    public void Names_AGuidAddress_NeverNamesAWidgetByItsCaption()
    {
        Assert.False(Address("Widget[#" + G + "]").Names(_other, G));
        Assert.False(Address("Widget[#" + G + "]").Names(_other, "#" + G));
    }

    [Theory]
    [InlineData("Recent Bills", "Recent Bills")]
    [InlineData("  a \t b\n c  ", "a b c")]
    [InlineData("\u00a0a\u2003b\u00a0", "a b")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("a", "a")]
    public void Visible_TrimsAndCollapsesTheWhitespace(string text, string visible)
        => Assert.Equal(visible, WidgetAddress.Visible(text));

    [Theory]
    [InlineData(G, true)]
    [InlineData("0F8FAD5B-D9CB-469F-A165-70867728950E", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", true)]
    [InlineData("0f8fad5bd9cb469fa16570867728950e", false)]
    [InlineData("{0f8fad5b-d9cb-469f-a165-70867728950e}", false)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950", false)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e0", false)]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950g", false)]
    [InlineData("0f8fad5bd-9cb-469f-a165-70867728950e", false)]
    [InlineData(" 0f8fad5b-d9cb-469f-a165-70867728950", false)]
    [InlineData("not-a-guid", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsGuidText_IsTheDashedFormInEitherCaseAndNothingElse(string? text, bool isGuid)
        => Assert.Equal(isGuid, WidgetAddress.IsGuidText(text));

    [Theory]
    [InlineData("Widget['a']", false)]
    [InlineData("Widget['a'][1].X", true)]
    [InlineData("Widget['a']['b'].X", true)]
    public void HasRow_TellsWhetherTheAddressNamesARow(string text, bool row)
        => Assert.Equal(row, Address(text).HasRow);
}
