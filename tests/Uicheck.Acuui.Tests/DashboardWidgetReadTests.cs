using System.Globalization;
using System.Text.Json;
using Uicheck.Core;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The widget shell as the layer takes it from the answer of its page script, which is untrusted: an item whose id
// holds no GUID is skipped and counted, a type token that breaks its rule is "-", the caption and the text are cut and
// taken in their visible form, and the kind of content follows from a table-like structure, then from a caption or
// text, else the widget is an empty slot. The refusals of the commands that take no such widget address come before
// the page is read, and the selector of a widget is built from a GUID alone.
public sealed class DashboardWidgetReadTests
{
    private const string G = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private const string Upper = "AB12CD34-0000-4000-8000-00000000C0DE";

    // The answer of the script for the given items and count of skipped ids.
    private static string Json(int skipped, params object[] items) =>
        JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal) { ["w"] = items, ["k"] = skipped });

    private static Dictionary<string, object> Item(string g, string c = "", bool s = true, string k = "kpi", bool t = false, string x = "") =>
        new(StringComparer.Ordinal) { ["g"] = g, ["c"] = c, ["s"] = s, ["k"] = k, ["t"] = t, ["x"] = x };

    private static DashboardWidgetList Read(string json)
    {
        DashboardWidgetList? list = DashboardPage.ReadWidgets(json);
        Assert.NotNull(list);
        return list;
    }

    [Fact]
    public void ReadWidgets_AnItem_IsTheWidgetWithItsGuidAsFound()
    {
        DashboardWidgetList list = Read(Json(0, Item(Upper, c: "Margin", k: "kpi", x: "-45%")));

        DashboardWidget widget = Assert.Single(list.Widgets);
        Assert.Equal(new DashboardWidget(Upper, Guid.ParseExact(Upper, "D"), "Margin", Shown: true, "kpi", WidgetContent.Text, "-45%"), widget);
        Assert.Equal(0, list.Skipped);
    }

    [Theory]
    [InlineData("Revenue", "", false, "Text")]
    [InlineData("", "Quarter overview", false, "Text")]
    [InlineData("", "", false, "Empty")]
    [InlineData("  ", " \n ", false, "Empty")]
    [InlineData("Open Orders", "OrderNbr Amount", true, "Rows")]
    [InlineData("", "", true, "Rows")]
    public void ReadWidgets_TheKindOfContent_FollowsFromATableThenACaptionOrText(string caption, string text, bool table, string content)
    {
        DashboardWidget widget = Assert.Single(Read(Json(0, Item(G, c: caption, t: table, x: text))).Widgets);

        Assert.Equal(Enum.Parse<WidgetContent>(content), widget.Content);
    }

    // A missing or blank caption is none.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ReadWidgets_ABlankCaption_IsNone(string caption)
        => Assert.Null(Assert.Single(Read(Json(0, Item(G, c: caption, x: "t"))).Widgets).Caption);

    [Fact]
    public void ReadWidgets_TheCaptionAndTheText_AreTakenInTheirVisibleForm()
    {
        DashboardWidget widget = Assert.Single(Read(Json(0, Item(G, c: "  Status\n  Note  ", x: " ok;\n\tstatus=200 "))).Widgets);

        Assert.Equal("Status Note", widget.Caption);
        Assert.Equal("ok; status=200", widget.Text);
    }

    // The page cuts too, but the layer does not trust it: a caption is at most 256 characters and a text 2048.
    [Fact]
    public void ReadWidgets_ACaptionAndATextOverTheirBounds_AreCut()
    {
        DashboardWidget widget = Assert.Single(Read(Json(0, Item(G, c: new string('c', 300), x: new string('x', 3000)))).Widgets);

        Assert.Equal(new string('c', 256), widget.Caption);
        Assert.Equal(new string('x', 2048), widget.Text);
    }

    [Theory]
    [InlineData("kpi", "kpi")]
    [InlineData("fancy-new", "fancy-new")]
    [InlineData("brand-new-kind", "brand-new-kind")]
    [InlineData("a0-9", "a0-9")]
    [InlineData("", "-")]
    [InlineData("Kpi", "-")]
    [InlineData("9kpi", "-")]
    [InlineData("-kpi", "-")]
    [InlineData("kpi_x", "-")]
    [InlineData("kpi x", "-")]
    [InlineData("k\u00e9", "-")]
    public void ReadWidgets_ATypeToken_IsKeptOnlyWhenItPassesItsRule(string token, string kept)
        => Assert.Equal(kept, Assert.Single(Read(Json(0, Item(G, c: "a", k: token))).Widgets).Token);

    [Fact]
    public void ReadWidgets_ATypeTokenOf64Characters_IsKeptAnd65AreNot()
    {
        string at = "t" + new string('a', 63);
        string over = "t" + new string('a', 64);

        Assert.Equal(at, Assert.Single(Read(Json(0, Item(G, c: "a", k: at))).Widgets).Token);
        Assert.Equal("-", Assert.Single(Read(Json(0, Item(G, c: "a", k: over))).Widgets).Token);
    }

    // The page counted the ids it skipped; the layer skips and counts again every item that breaks a rule.
    [Fact]
    public void ReadWidgets_AnItemWithoutAGuid_IsSkippedAndCounted()
    {
        DashboardWidgetList list = Read(Json(
            2,
            Item("not-a-guid", c: "Skipped Tile"),
            Item(G, c: "Kept"),
            Item("{" + G + "}", c: "Braced"),
            new Dictionary<string, object>(StringComparer.Ordinal) { ["c"] = "No Id" },
            "not an object"));

        DashboardWidget widget = Assert.Single(list.Widgets);
        Assert.Equal("Kept", widget.Caption);
        Assert.Equal(6, list.Skipped);
    }

    [Theory]
    [InlineData("{\"w\":[],\"k\":-3}", 0)]
    [InlineData("{\"w\":[],\"k\":\"7\"}", 0)]
    [InlineData("{\"w\":[]}", 0)]
    [InlineData("{\"w\":[],\"k\":5}", 5)]
    [InlineData("{\"w\":[],\"k\":99999999}", 1000000)]
    public void ReadWidgets_TheCountOfSkippedIds_IsTakenWithinItsBound(string json, int skipped)
        => Assert.Equal(skipped, Read(json).Skipped);

    // A shown flag or a table flag that is not true is false.
    [Fact]
    public void ReadWidgets_FlagsThatAreNotTrue_AreFalse()
    {
        const string json = "{\"w\":[{\"g\":\"" + G + "\",\"c\":\"a\",\"s\":\"true\",\"t\":1,\"x\":\"v\"}],\"k\":0}";

        DashboardWidget widget = Assert.Single(Read(json).Widgets);

        Assert.False(widget.Shown);
        Assert.Equal(WidgetContent.Text, widget.Content);
        Assert.Equal("-", widget.Token);
    }

    [Fact]
    public void ReadWidgets_AWidgetNotShown_IsKeptWithItsFlag()
        => Assert.False(Assert.Single(Read(Json(0, Item(G, c: "Hidden KPI", s: false, x: "1,000"))).Widgets).Shown);

    [Fact]
    public void ReadWidgets_MoreThan200Items_AreReadUpTo200()
    {
        object[] items = [.. Enumerable.Range(0, 205).Select(i => (object)Item("00000000-0000-4000-8000-" + i.ToString("x12", CultureInfo.InvariantCulture), c: "w"))];

        Assert.Equal(DashboardPage.MaxWidgets, Read(Json(0, items)).Widgets.Count);
        Assert.Equal(200, DashboardPage.MaxWidgets);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"w\":{}}")]
    [InlineData("null")]
    public void ReadWidgets_AnAnswerThatIsNotTheShapeOfTheScript_IsNull(string json)
        => Assert.Null(DashboardPage.ReadWidgets(json));

    [Theory]
    [InlineData("act", "act takes no widget address in v1")]
    [InlineData("set", "set takes no widget address in v1")]
    [InlineData("press", "press takes no widget address in v1")]
    public void Refusal_ActSetAndPress_TakeNoWidgetAddress(string command, string line)
    {
        string[] texts = ["Widget['Revenue']", "Widget[#" + G + "]", "Widget['a'][1].X", "Widget['a'][1].X@title"];
        foreach (string text in texts)
        {
            AddressResolution? refused = WidgetReads.Refusal(command, Address(text));

            Assert.NotNull(refused);
            Assert.Equal(new Answer(line, ExitCode.Usage), refused.Failure);
        }
    }

    [Theory]
    [InlineData("Widget['a'][1].X@title")]
    [InlineData("Widget['a'][1].X@aria-label")]
    public void Refusal_ShotOfAnAttribute_IsRefused(string text)
    {
        AddressResolution? refused = WidgetReads.Refusal("shot", Address(text));

        Assert.NotNull(refused);
        Assert.Equal(new Answer("shot takes no attribute address", ExitCode.Usage), refused.Failure);
    }

    [Theory]
    [InlineData("shot", "Widget['Revenue']")]
    [InlineData("shot", "Widget['a'][1].X")]
    [InlineData("get", "Widget['Revenue']")]
    [InlineData("get", "Widget['a'][1].X@title")]
    [InlineData("find", "Widget['Revenue']")]
    public void Refusal_TheOtherCommands_AreNotRefusedBeforeThePage(string command, string text)
        => Assert.Null(WidgetReads.Refusal(command, Address(text)));

    [Theory]
    [InlineData(G)]
    [InlineData(Upper)]
    public void WidgetSelector_IsTheIdOfTheWidgetInTheContainer(string id)
        => Assert.Equal("#dashboard-container [id=\"DashboardWidget-" + id + "\"]", WidgetReads.WidgetSelector(id));

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData(G + "\"] , body")]
    [InlineData("")]
    public void WidgetSelector_OfATextThatIsNotAGuid_Throws(string id)
        => _ = Assert.Throws<ArgumentException>(() => WidgetReads.WidgetSelector(id));

    [Fact]
    public void TableSelector_IsAStockGridAnHtmlTableOrAnAriaGridOrTable()
        => Assert.Equal("qp-grid, table, [role=\"grid\"], [role=\"table\"]", DashboardPage.TableSelector);

    private static WidgetAddress Address(string text)
    {
        WidgetParse? parsed = DashboardAddress.Parse(text);
        Assert.NotNull(parsed);
        Assert.NotNull(parsed.Address);
        return parsed.Address;
    }
}
