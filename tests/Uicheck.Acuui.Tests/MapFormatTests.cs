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

    [Fact]
    public void Lines_AContainerWithoutAGraphView_ListsItsFieldsUnderTheirViewName()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """
            {"containers":[
              {"id":"fsHeader","graphView":null,"fields":[
                {"id":"edSchedule-ScheduleID","fieldName":"ScheduleID","viewName":"Schedule","displayName":"Schedule ID"},
                {"id":"edSchedule-Active","fieldName":"Active","viewName":"Schedule","displayName":"Active"}]},
              {"id":"grid","graphView":"Details","fields":[
                {"id":"e1","fieldName":"RefNbr","viewName":"Details","displayName":"Ref"}]}]}
            """)!;

        IReadOnlyList<string> lines = MapFormat.Lines(wrapper);

        Assert.Equal(
            [
                "Schedule.ScheduleID edSchedule-ScheduleID p\"Schedule ID\"",
                "Schedule.Active edSchedule-Active p\"Active\"",
                "Details.RefNbr e1 p\"Ref\"",
            ],
            lines);
        Assert.Equal("S: 2 views, 3 fields; top: Schedule(2) Details(1)", MapFormat.Summary("S", wrapper));
    }

    [Fact]
    public void Summary_FieldsOfOneViewFromBothKindsOfContainer_AreOneView()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """
            {"containers":[
              {"id":"c1","graphView":"Schedule","fields":[{"id":"e1","fieldName":"A","displayName":"a"}]},
              {"id":"c2","fields":[
                {"id":"e2","fieldName":"B","viewName":"Schedule","displayName":"b"},
                {"id":"e3","fieldName":"C","viewName":"Other","displayName":"c"}]}]}
            """)!;

        Assert.Equal("S: 2 views, 3 fields; top: Schedule(2) Other(1)", MapFormat.Summary("S", wrapper));
    }

    [Fact]
    public void Lines_ASafeGraphView_WinsOverTheViewNameOfTheField()
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            """
            {"containers":[{"id":"c","graphView":"Order","fields":[
              {"id":"edOrder-Status","fieldName":"Status","viewName":"Other","displayName":"Status"}]}]}
            """)!;

        Assert.Equal("Order.Status edOrder-Status p\"Status\"", Assert.Single(MapFormat.Lines(wrapper)));
        Assert.Equal("S: 1 views, 1 fields; top: Order(1)", MapFormat.Summary("S", wrapper));
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("null", "\"\"")]
    [InlineData("\"\"", "null")]
    [InlineData("\"Bad View\"", "\"Worse View\"")]
    public void Lines_NeitherASafeGraphViewNorASafeViewName_DropsTheContainer(string graphView, string viewName)
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            $$"""
            {"containers":[{"id":"c","graphView":{{graphView}},"fields":[
              {"id":"e1","fieldName":"F","viewName":{{viewName}},"displayName":"x"}]}]}
            """)!;

        Assert.Empty(MapFormat.Lines(wrapper));
        Assert.Equal("S: 0 views, 0 fields", MapFormat.Summary("S", wrapper));
    }

    // The values are JSON: the escapes reach the layer as the characters they name.
    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"Sched\\nule\"")]
    [InlineData("\"Schedule\\n\"")]
    [InlineData("\"Sched\\u0007ule\"")]
    [InlineData("\"Sched\\u200bule\"")]
    [InlineData("7")]
    public void Lines_AnUnsafeViewName_LeavesTheFieldOut(string viewName)
    {
        ScreenWrapper wrapper = ScreenWrapper.Parse(
            $$"""
            {"containers":[{"id":"c","graphView":null,"fields":[
              {"id":"e1","fieldName":"Hostile","viewName":{{viewName}},"displayName":"x"},
              {"id":"e2","fieldName":"Ok","viewName":"Schedule","displayName":"ok"}]}]}
            """)!;

        Assert.Equal(["Schedule.Ok e2 p\"ok\""], MapFormat.Lines(wrapper));
        Assert.Equal("S: 1 views, 1 fields; top: Schedule(1)", MapFormat.Summary("S", wrapper));
    }

    // The net routes that end the spill of a map.
    [Fact]
    public void Routes_ASiteInAVirtualDirectory_GivesTheThreeLines()
    {
        IReadOnlyList<string> routes = MapFormat.Routes(new Uri("http://h/AcuDemo/"), "SO301000");

        Assert.Equal(
            [
                "net '/AcuDemo/ui/screen/SO301000': the POST of a load or a save (a tab click sends none)",
                "net field: fieldStates.<View>[i].fieldState.value; fieldStates.<View>[i].fieldName names i; "
                    + "a lookup: .value.id, .value.text",
                "net cell: controlsData.<View>.rows[r].cells.<Field>.value (r from 0; a lookup: .value.id; "
                    + "past the last row: missing)",
            ],
            routes);
    }

    [Fact]
    public void Routes_TheRootSite_GivesAnEmptyBase()
    {
        IReadOnlyList<string> routes = MapFormat.Routes(new Uri("http://h/"), "SO301000");

        Assert.Equal(
            "net '/ui/screen/SO301000': the POST of a load or a save (a tab click sends none)",
            routes[0]);
    }

    [Fact]
    public void Routes_ASiteWithoutTheTrailingSlash_GivesTheSameBase()
    {
        IReadOnlyList<string> without = MapFormat.Routes(new Uri("http://h/AcuDemo"), "SO301000");
        IReadOnlyList<string> with = MapFormat.Routes(new Uri("http://h/AcuDemo/"), "SO301000");

        Assert.Equal(with, without);
        Assert.StartsWith("net '/AcuDemo/ui/screen/SO301000': ", without[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://h/Acu'Demo/")]
    [InlineData("http://h/Acu%20Demo/")]
    [InlineData("http://h/Acu;Demo/")]
    [InlineData("http://h/Acu$Demo/")]
    [InlineData("http://h/Acu`Demo/")]
    [InlineData("http://h/Acu*Demo/")]
    [InlineData("http://h/Acu(Demo/")]
    public void Routes_AHostilePath_GivesTheStarBase(string site)
    {
        string line = MapFormat.Routes(new Uri(site), "SO301000")[0];

        int open = line.IndexOf('\'', StringComparison.Ordinal);
        int close = line.IndexOf('\'', open + 1);
        Assert.True(open >= 0 && close > open, line);
        string glob = line[(open + 1)..close];
        Assert.Equal("*/ui/screen/SO301000", glob);
        Assert.Equal(-1, glob.IndexOfAny(['\'', ' ', '%', ';', '$', '`', '(']));
        Assert.Equal(1, glob.Count(c => c == '*'));
        Assert.Equal(2, line.Count(c => c == '\''));
    }

    [Theory]
    [InlineData("")]
    [InlineData("SO301000;x")]
    [InlineData("so301000")]
    public void Routes_NotAScreenId_Throws(string screen) =>
        Assert.Throws<ArgumentException>(() => MapFormat.Routes(new Uri("http://h/AcuDemo/"), screen));

    [Fact]
    public void Lines_HoldNoNetRoute()
    {
        IReadOnlyList<string> sample = MapFormat.Lines(ScreenWrapper.Parse(WrapperSample.Json)!);
        IReadOnlyList<string> many = MapFormat.Lines(Views(("V", 25)));

        Assert.DoesNotContain(sample, line => line.StartsWith("net ", StringComparison.Ordinal));
        Assert.DoesNotContain(many, line => line.StartsWith("net ", StringComparison.Ordinal));
    }
}
