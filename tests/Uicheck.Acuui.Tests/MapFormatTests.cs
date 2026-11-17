using System.Globalization;
using System.Text;
using Xunit;

namespace Uicheck.Acuui.Tests;

public sealed class MapFormatTests
{
    // A wrapper of forms: one container per view with the given number of fields.
    private static ScreenWrapper Views(params (string View, int Fields)[] views)
    {
        StringBuilder json = new("{\"containers\":[");
        for (int v = 0; v < views.Length; v++)
        {
            json.Append(v > 0 ? "," : string.Empty)
                .Append(CultureInfo.InvariantCulture, $"{{\"id\":\"c{v}\",\"graphView\":\"{views[v].View}\",\"fields\":[");
            for (int f = 0; f < views[v].Fields; f++)
            {
                json.Append(f > 0 ? "," : string.Empty)
                    .Append(CultureInfo.InvariantCulture,
                        $"{{\"id\":\"e{v}-{f}\",\"fieldName\":\"F{f}\",\"viewName\":\"{views[v].View}\",\"displayName\":\"D{f}\"}}");
            }

            json.Append("]}");
        }

        json.Append("],\"actions\":[]}");
        return ScreenWrapper.Parse(json.ToString())!;
    }

    [Fact]
    public void Summary_TopThreeByFieldCount_TiesByName()
    {
        ScreenWrapper wrapper = Views(("Zed", 3), ("Alpha", 3), ("Big", 5), ("Small", 1));

        string line = MapFormat.Summary("SO301000", wrapper);

        Assert.Equal("SO301000: 4 views, 12 fields; top: Big(5) Alpha(3) Zed(3)", line);
    }

    [Fact]
    public void Summary_FewerThanThreeViews_NamesThemAll()
    {
        string line = MapFormat.Summary("AR301000", Views(("Only", 2), ("Other", 4)));

        Assert.Equal("AR301000: 2 views, 6 fields; top: Other(4) Only(2)", line);
    }

    [Fact]
    public void Summary_OneView_NamesIt()
    {
        string line = MapFormat.Summary("AR301000", Views(("Only", 2)));

        Assert.Equal("AR301000: 1 views, 2 fields; top: Only(2)", line);
    }

    [Fact]
    public void Lines_OneLinePerField_DisplayNamesQuotedInTheFormOfPageText_ThenTheActions()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(WrapperSample.Json)!;

        IReadOnlyList<string> lines = MapFormat.Lines(wrapper);

        Assert.Equal(
            [
                "Order.Description edOrder-Description p\"Description\"",
                "Order.Status edOrder-Status p\"Status\"",
                "Details.Quantity grid-Details_Quantity_editor p\"Quantity\"",
                "actions: Save release",
            ],
            lines);
    }

    [Fact]
    public void Lines_AHostileDisplayName_IsQuotedAndEscaped()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            "{\"containers\":[{\"id\":\"c\",\"graphView\":\"V\",\"fields\":["
            + "{\"id\":\"e1\",\"fieldName\":\"F\",\"displayName\":\"a\\\"b\\nc\\u200bd\"}]}]}")!;

        string line = Assert.Single(MapFormat.Lines(wrapper));

        Assert.StartsWith("V.F e1 p\"", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain(char.ConvertFromUtf32(0x200B), line, StringComparison.Ordinal);
        Assert.DoesNotContain("a\"b", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_NoActions_NoActionsLine()
    {
        IReadOnlyList<string> lines = MapFormat.Lines(Views(("V", 1)));

        Assert.Equal(["V.F0 e0-0 p\"D0\""], lines);
    }

    [Fact]
    public void Lines_UnsafeViewNameFieldNameOrId_AreSkipped()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """
            {"containers":[
              {"id":"c1","graphView":"Bad View","fields":[{"id":"e1","fieldName":"F","displayName":"x"}]},
              {"id":"c2","graphView":"Good","fields":[
                {"id":"e2","fieldName":"Ok","displayName":"ok"},
                {"id":"e 3","fieldName":"BadId","displayName":"x"},
                {"id":"e4","fieldName":"Bad Name","displayName":"x"}]}],
             "actions":[{"id":"a b"},{"id":"go"}]}
            """)!;

        IReadOnlyList<string> lines = MapFormat.Lines(wrapper);

        Assert.Equal(["Good.Ok e2 p\"ok\"", "actions: go"], lines);
        Assert.Equal("S: 1 views, 1 fields; top: Good(1)", MapFormat.Summary("S", wrapper));
    }
}
