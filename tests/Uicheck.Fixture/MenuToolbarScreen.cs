using System.Text.Json;
using System.Text.Json.Nodes;

namespace Uicheck.Fixture;

// TM301000: a fake Modern UI screen whose toolbar holds actions in closed menus, the shape of a real Acumatica 2026 R2
// toolbar. The toolbar is a list; each item (li) of a menu holds one button with an aria-label and no data-cmd (an icon,
// no text) and the menu, a hidden div of the items [data-cmd="<actionName>"]. The wrapper lists every item in
// "allActions" with "parentActionName", the id of the action of its menu. The form and the grid are those of SO301000.
//
// The menus, by the label of their button:
// - Schedule: opens at once on a click; items ScheduleAdd ("Add") and ScheduleView ("View"). ScheduleView also has a
//   shown button of its own on the toolbar.
// - Print: opens 800 ms after a click; item PrintLabel.
// - Export: the button sits in the toolbar and names the menu with aria-controls; the menu is a hidden div right under
//   the body (a portal); item ExportCsv.
// - Reports: a click does not open it; item ReportPrint.
// An item with no button: the item li of Archive holds the text "Archive" and a hidden div with ArchiveDoc, no button.
//
// A click on a button of a menu posts to /api/screen/TM301000/open/<menu id> before anything else happens; a click on
// an item or a shown action posts to /api/screen/TM301000/<route> and closes the menu around it. The server answers
// {"status":"Saved"} and its RequestedPaths shows which ones came.
internal static class MenuToolbarScreen
{
    public const string Id = "TM301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string RoutePrefix = "/api/screen/" + Id + "/";
    public const string OpenPrefix = RoutePrefix + "open/";

    // The actions: id, actionName, displayName, the route of a click, the id of the action of the menu (null: none).
    private static readonly (string Id, string ActionName, string DisplayName, string Route, string? Parent)[] _actions =
    [
        ("MainToolbarts_Save", "Save", "Save", "save", null),
        ("MainToolbarts_Schedule", "Schedule", "Schedule", "schedule", null),
        ("MainToolbarts_ScheduleAdd", "ScheduleAdd", "Add", "scheduleadd", "MainToolbarts_Schedule"),
        ("MainToolbarts_ScheduleView", "ScheduleView", "View", "scheduleview", "MainToolbarts_Schedule"),
        ("MainToolbarts_Print", "Print", "Print", "print", null),
        ("MainToolbarts_PrintLabel", "PrintLabel", "Print Label", "printlabel", "MainToolbarts_Print"),
        ("MainToolbarts_Export", "Export", "Export", "export", null),
        ("MainToolbarts_ExportCsv", "ExportCsv", "Export CSV", "exportcsv", "MainToolbarts_Export"),
        ("MainToolbarts_Reports", "Reports", "Reports", "reports", null),
        ("MainToolbarts_ReportPrint", "ReportPrint", "Print Report", "reportprint", "MainToolbarts_Reports"),
        ("MainToolbarts_Archive", "Archive", "Archive", "archive", null),
        ("MainToolbarts_ArchiveDoc", "ArchiveDoc", "Archive Document", "archivedoc", "MainToolbarts_Archive"),
    ];

    // The ids of the menus a button opens.
    private static readonly string[] _menus = ["menuSchedule", "menuPrint", "menuExport", "menuReports"];

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage());

    private static ScreenDef Content => LabData.FindScreen("SO301000")!;

    // The path a click on the button of a menu posts to.
    public static string OpenPath(string menuId) => OpenPrefix + menuId;

    // The page, the wrapper or the answer of a click of a path: the status, the body and its content type, or null.
    public static (int Status, string Body, string ContentType)? Serve(string method, string path)
    {
        if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return path switch
            {
                PagePath => (200, _page.Value, "text/html; charset=utf-8"),
                WrapperPath => (200, _wrapper.Value, "application/json"),
                _ => null,
            };
        }

        if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) || !path.StartsWith(RoutePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string tail = path[RoutePrefix.Length..];
        bool known = _actions.Any(a => a.Route == tail) || _menus.Any(m => path == OpenPath(m));
        return known ? (200, "{\"status\":\"Saved\",\"screen\":\"" + Id + "\"}", "application/json") : null;
    }

    private static string BuildWrapper()
    {
        JsonObject root = JsonNode.Parse(Content.WrapperJson())!.AsObject();
        JsonArray all = [];
        foreach ((string id, string name, string display, _, string? parent) in _actions)
        {
            JsonObject action = new()
            {
                ["id"] = id,
                ["actionName"] = name,
                ["displayName"] = display,
                ["visible"] = true,
            };
            if (parent is not null)
            {
                action["parentActionName"] = parent;
            }

            all.Add(action);
        }

        root["allActions"] = all;
        root["actions"] = new JsonArray();
        return root.ToJsonString();
    }

    private static string BuildPage()
    {
        ScreenDef content = Content;
        static string Item(string name, string text) =>
            "<div class=\"qp-menu-item\" data-cmd=\"" + LabData.Html(name) + "\">" + LabData.Html(text) + "</div>";
        static string Opener(string label, string menu, string mode, string extra)
        {
            return "<button type=\"button\" class=\"qp-menu-button\" aria-label=\"" + LabData.Html(label) + "\" data-opens=\""
                + menu + "\" data-mode=\"" + mode + "\"" + extra + "><i class=\"qp-icon\"></i></button>";
        }

        string toolbar = "<div class=\"qp-toolbar\" id=\"toolbar\"><ul class=\"qp-toolbar-list\" role=\"toolbar\">"
            + "<li><div class=\"qp-tool-button\" data-cmd=\"Save\">Save</div></li>"
            + "<li>" + Opener("Schedule", "menuSchedule", "now", string.Empty)
            + "<div class=\"qp-menu\" id=\"menuSchedule\" hidden>" + Item("ScheduleAdd", "Add") + Item("ScheduleView", "View") + "</div></li>"
            + "<li><div class=\"qp-tool-button\" data-cmd=\"ScheduleView\">View</div></li>"
            + "<li>" + Opener("Print", "menuPrint", "late", string.Empty)
            + "<div class=\"qp-menu\" id=\"menuPrint\" hidden>" + Item("PrintLabel", "Print Label") + "</div></li>"
            + "<li>" + Opener("Export", "menuExport", "now", " aria-controls=\"menuExport\" aria-haspopup=\"menu\"") + "</li>"
            + "<li>" + Opener("Reports", "menuReports", "never", string.Empty)
            + "<div class=\"qp-menu\" id=\"menuReports\" hidden>" + Item("ReportPrint", "Print Report") + "</div></li>"
            + "<li><span class=\"qp-tool-text\">Archive</span>"
            + "<div class=\"qp-menu\" id=\"menuArchive\" hidden>" + Item("ArchiveDoc", "Archive Document") + "</div></li>"
            + "</ul></div>";
        string portal = "<div class=\"qp-menu qp-portal\" id=\"menuExport\" hidden>" + Item("ExportCsv", "Export CSV") + "</div>";

        string routes = JsonSerializer.Serialize(_actions.ToDictionary(a => a.ActionName, a => a.Route, StringComparer.Ordinal));
        string script = "(function(){var routes=" + routes + ";"
            + "function post(p){fetch('" + RoutePrefix + "'+p,{method:'POST',headers:{'content-type':'application/json'},body:'{}'})"
            + ".then(function(r){return r.text();}).catch(function(){});}"
            + "document.addEventListener('click',function(e){"
            + "var o=e.target.closest('[data-opens]');if(o){var id=o.getAttribute('data-opens'),mode=o.getAttribute('data-mode');"
            + "post('open/'+id);var m=document.getElementById(id);"
            + "if(mode==='now'){m.toggleAttribute('hidden');}else if(mode==='late'){setTimeout(function(){m.removeAttribute('hidden');},800);}"
            + "return;}"
            + "var b=e.target.closest('[data-cmd]');if(!b){return;}var route=routes[b.getAttribute('data-cmd')];if(!route){return;}"
            + "var menu=b.closest('.qp-menu');if(menu){menu.setAttribute('hidden','');}"
            + "window.__LAST_CMD__=b.getAttribute('data-cmd');post(route);});})();";
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with toolbar menus</title><style>[hidden]{display:none !important}"
            + ".qp-toolbar-list{list-style:none;margin:0;padding:0;display:flex}"
            + ".qp-tool-button,.qp-menu-button{display:inline-block;min-width:24px;height:24px;border:1px solid #c9ced6;margin:2px;cursor:pointer}"
            + ".qp-menu-item{display:block;padding:2px 8px;cursor:pointer}"
            + "</style></head><body data-screen=\"" + Id + "\">" + toolbar
            + "<fieldset id=\"" + content.FormId + "\">" + content.FieldsHtml() + "</fieldset>"
            + "<table id=\"" + content.GridContainerId + "\"><thead><tr>" + content.HeadersHtml() + "</tr></thead><tbody>"
            + content.RowsHtml() + "</tbody></table>" + portal + "<script>" + script + "</script></body></html>";
    }
}
