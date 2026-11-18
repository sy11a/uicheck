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
            largeScreen = Large(),
        };
    }

    // SO301500, the Acumatica-sized screen (LargeScreen): the facts a grader checks, and the sizes of the page.
    private static object Large()
    {
        const int row = 13;
        using JsonDocument save = JsonDocument.Parse(LargeScreen.SavePayload());
        string page = LargeScreen.PageHtml(AnyBuild);
        return new
        {
            id = LargeScreen.Id,
            title = LargeScreen.Title,
            page = ScreenPage(LargeScreen.Id),
            wrapper = LargeScreen.WrapperPath,
            saveRoute = LargeScreen.SaveRoute,
            action = ScreenDef.ActionId,
            saveStatus = save.RootElement.GetProperty("status").GetString(),
            saveRows = save.RootElement.GetProperty("rows").GetArrayLength(),
            pageBytes = System.Text.Encoding.UTF8.GetByteCount(page),
            description = new
            {
                view = LargeScreen.SummaryView,
                name = LargeScreen.DescriptionName,
                id = LargeScreen.DescriptionId,
                selector = "#" + LargeScreen.DescriptionId,
                label = "Description",
            },
            shipVia = new
            {
                tab = LargeScreen.ShippingTab,
                tabId = LargeScreen.TabId(LargeScreen.ShippingTab),
                view = LargeScreen.ShipViaView,
                name = LargeScreen.ShipViaName,
                id = LargeScreen.ShipViaId,
                selector = "#" + LargeScreen.ShipViaId,
                label = "Ship Via",
                value = LargeScreen.ShipViaValue,
            },
            details = new
            {
                tab = "Details",
                view = LargeScreen.DetailsView,
                grid = LargeScreen.DetailsGridId,
                rows = LargeScreen.DetailsRows,
                columns = LargeScreen.DetailsColumnCount,
                visibleColumns = LargeScreen.DetailsVisibleColumnCount,
            },
            detailsRow = new
            {
                row,
                inventoryId = LargeScreen.DetailsCell(row, "InventoryID"),
                quantity = LargeScreen.DetailsCell(row, "Quantity"),
                inventoryIdSelector = LargeScreen.DetailsCellSelector(row, "InventoryID"),
                quantitySelector = LargeScreen.DetailsCellSelector(row, "Quantity"),
            },
            counts = new
            {
                tabs = LargeScreen.TabCount,
                toolbarButtons = LargeScreen.ToolbarButtonCount,
                moreActions = LargeScreen.MoreActionCount,
                dialogs = LargeScreen.DialogCount,
                summaryVisibleFields = LargeScreen.SummaryVisibleFieldCount,
            },
        };
    }

    // The page of a screen as the acuui layer opens it (#135); the old /screen/<id> serves the same page.
    private static string ScreenPage(string id) => "/Scripts/Screens/" + id + ".html";

    private static object Screen(ScreenDef screen)
    {
        using JsonDocument save = JsonDocument.Parse(screen.SavePayload());
        return new
        {
            id = screen.Id,
            page = ScreenPage(screen.Id),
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
