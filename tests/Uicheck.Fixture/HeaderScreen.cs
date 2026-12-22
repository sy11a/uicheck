using System.Text.Json;

namespace Uicheck.Fixture;

// HD301000: a fake Modern UI screen with a header form whose container carries no graph view of its own, the shape of
// a createSingle header: "graphView" is null and each field names its view in "viewName". The grid below it has a graph
// view as usual.
// - The header: ScheduleID "Schedule ID", Description "Description" and Active "Active", all of the view Schedule.
// - The grid of the view Details: one column, RefNbr "Reference Nbr.".
//
// The page is at /screen/HD301000, its wrapper at /ui/wrappers/HD301000.
internal static class HeaderScreen
{
    public const string Id = "HD301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;

    private const string HeaderView = "Schedule";
    private const string GridView = "Details";

    private static readonly (string Name, string Display)[] _fields =
    [
        ("ScheduleID", "Schedule ID"),
        ("Description", "Description"),
        ("Active", "Active"),
    ];

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage());

    // The page or the wrapper of a GET of a path: the body and its content type, or null.
    public static (string Body, string ContentType)? Serve(string path)
    {
        return path switch
        {
            PagePath => (_page.Value, "text/html; charset=utf-8"),
            WrapperPath => (_wrapper.Value, "application/json"),
            _ => null,
        };
    }

    private static string FieldId(string name) => "ed" + HeaderView + "-" + name;

    private static string ColumnId => "grid-" + GridView + "_RefNbr_editor";

    private static string BuildWrapper()
    {
        object header = new
        {
            id = "fsHeader",
            name = "fsHeader",
            graphView = (string?)null,
            controlType = "QP-FIELDSET",
            isCollection = false,
            fields = _fields.Select(f => new
            {
                id = FieldId(f.Name),
                fieldName = f.Name,
                viewName = HeaderView,
                displayName = f.Display,
            }).ToArray(),
        };
        object grid = new
        {
            id = "grid-" + GridView,
            name = GridView + "_grid-" + GridView,
            graphView = GridView,
            controlType = "QP-GRID",
            isCollection = true,
            fields = new[]
            {
                new { id = ColumnId, fieldName = "RefNbr", viewName = GridView, displayName = "Reference Nbr." },
            },
        };
        return JsonSerializer.Serialize(new
        {
            containers = new[] { header, grid },
            fields = Array.Empty<object>(),
            actions = Array.Empty<object>(),
            wrapperType = "screen",
        });
    }

    private static string BuildPage()
    {
        string inputs = string.Concat(_fields.Select(f =>
            "<div><label for=\"" + FieldId(f.Name) + "\">" + LabData.Html(f.Display) + "</label><input id=\""
            + FieldId(f.Name) + "\" type=\"text\"></div>"));
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with a header without a graph view</title></head><body data-screen=\"" + Id + "\">"
            + "<fieldset id=\"fsHeader\">" + inputs + "</fieldset>"
            + "<table id=\"grid-" + GridView + "\"><thead><tr><th>Reference Nbr.</th></tr></thead><tbody><tr><td data-field=\""
            + ColumnId + "\">RefNbr-001</td></tr></tbody></table></body></html>";
    }
}
