using System.Text.Json;

namespace Uicheck.Fixture.Host;

// The fixed facts a grader needs (GET /truth on the control port), read from the fixture's own data: the rows the lab
// page and the screens render, the save payloads, the screens and their fields. Only the values FixtureServer keeps
// in private constants (the login area, the broken save) are written here, and they say so.
internal static class Truth
{
    private const string AnyBuild = "b1";

    public static object Facts { get; } = Build();

    private static object Build()
    {
        using JsonDocument save = JsonDocument.Parse(LabData.SavePayload(AnyBuild));
        JsonElement root = save.RootElement;
        return new
        {
            lab = new
            {
                page = "/",
                grid = "#grid",
                gridRows = Count(LabData.GridRows(), "<tr>"),
                navLinks = Count(LabData.NavLinks(), "<a "),
                saveRoute = "/api/save",
                saveStatus = root.GetProperty("status").GetString(),
                saveId = root.GetProperty("id").GetInt32(),
                saveLines = root.GetProperty("lines").GetArrayLength(),
                buildRoute = "/__build",
            },

            // FixtureServer.BreakSaveAsync: both save routes answer 500 with {"status":"Error"} (a private literal).
            brokenSave = new { httpStatus = 500, status = "Error" },

            // FixtureServer.HandleLoginAsync (private constants of the login area).
            login = new
            {
                auto = "/__login/auto",
                home = "/__login/home",
                invalidate = "/__login/invalidate",
                signedIn = "#signed-in",
                signedOut = "#signed-out",
                cookie = "lab_session",
            },
            screens = LabData.Screens.Select(s => Screen(s)).ToArray(),
        };
    }

    private static object Screen(ScreenDef screen)
    {
        using JsonDocument save = JsonDocument.Parse(screen.SavePayload());
        return new
        {
            id = screen.Id,
            page = "/screen/" + screen.Id,
            wrapper = "/ui/wrappers/" + screen.Id,
            saveRoute = "/api/screen/" + screen.Id + "/save",
            view = screen.View,
            form = screen.FormId,
            grid = screen.GridContainerId,
            gridView = screen.GridId,
            action = ScreenDef.ActionId,

            // The rows of the page, without the header row.
            gridRows = Count(screen.PageHtml(AnyBuild), "<tr>") - 1,
            saveStatus = save.RootElement.GetProperty("status").GetString(),
            saveRows = save.RootElement.GetProperty("rows").GetArrayLength(),
            fields = screen.Fields.Select(f => new
            {
                name = f.Name,
                id = screen.FieldId(f),
                displayName = f.DisplayName,
                controlType = f.ControlType,
                dataType = f.DataType,
                value = f.Value,
            }).ToArray(),
            columns = screen.Columns.Select(c => new
            {
                name = c.Name,
                id = screen.ColumnId(c),
                displayName = c.DisplayName,
                controlType = c.ControlType,
                dataType = c.DataType,
            }).ToArray(),
        };
    }

    private static int Count(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
