using System.Text.Json;
using System.Text.Json.Nodes;

namespace Uicheck.Fixture;

// TM302000: a fake Modern UI screen whose toolbar menus make their items only when the menu is clicked, the shape of a
// real Acumatica 2026 R2 toolbar. Before the click nothing of an item is in the document. A parent is a list item with an
// icon, its name and an empty hidden container the click makes the items in; the name stays outside the container. The
// name is mostly held by hidden tooltips (".tooltip-content"), so the innerText of such a parent is empty. An item made
// by the click has the id of the wrapper and data-cmd of the wrapper actionName (_ScheduleAdd_); it stays in the
// document when the menu closes. The wrapper lists it with "parentActionName", the id of the action of its menu. The
// form and the grid are those of SO301000.
//
// The parents:
// - MainToolbarts_Schedule (by id), named Schedules by two copies of a tooltip, so its textContent reads
//   "Schedules Schedules": items _ScheduleAdd_ ("Add") and _ScheduleView_ ("View").
//   ScheduleList is an item of it as well, with a shown button of its own on the toolbar.
// - MainToolbarts_Print (no such id: the element carries the actionName of the action, Print, in data-cmd), named by
//   plain text without a tooltip: item PrintLabel, made 800 ms after the click, without an id.
// - MainToolbarts_Reports, named "Report Forms" by a tooltip with newlines, tabs and spaces: the click makes nothing.
// - MainToolbarts_Hidden is in the document but not shown; MainToolbarts_Gone is not in the document at all.
//
// A click on a parent posts to /api/screen/TM302000/open/<id of the parent> before anything else happens; a click on an
// item or a shown action posts to /api/screen/TM302000/<route>. The server answers {"status":"Saved"} and its
// RequestedPaths shows which ones came.
internal static class DynamicMenuScreen
{
    public const string Id = "TM302000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string RoutePrefix = "/api/screen/" + Id + "/";
    public const string OpenPrefix = RoutePrefix + "open/";

    // The actions: id, actionName, displayName, the id of the action of the menu (null: none).
    private static readonly (string Id, string ActionName, string DisplayName, string? Parent)[] _actions =
    [
        ("MainToolbarts_Save", "Save", "Save", null),
        ("MainToolbarts_Schedule", "Schedule", "Schedule", null),
        ("MainToolbarts__ScheduleAdd_", "_ScheduleAdd_", "Add", "MainToolbarts_Schedule"),
        ("MainToolbarts__ScheduleView_", "_ScheduleView_", "View", "MainToolbarts_Schedule"),
        ("MainToolbarts_ScheduleList", "ScheduleList", "List", "MainToolbarts_Schedule"),
        ("MainToolbarts_Print", "Print", "Print", null),
        ("MainToolbarts_PrintLabel", "PrintLabel", "Print Label", "MainToolbarts_Print"),
        ("MainToolbarts_Reports", "Reports", "Reports", null),
        ("MainToolbarts__ReportPrint_", "_ReportPrint_", "Print Report", "MainToolbarts_Reports"),
        ("MainToolbarts__Secret_", "_Secret_", "Secret", "MainToolbarts_Hidden"),
        ("MainToolbarts__Ghost_", "_Ghost_", "Ghost", "MainToolbarts_Gone"),
    ];

    // The data-cmd of an element a click of posts, and its route.
    private static readonly Dictionary<string, string> _routes = new(StringComparer.Ordinal)
    {
        ["Save"] = "save",
        ["_ScheduleAdd_"] = "scheduleadd",
        ["_ScheduleView_"] = "scheduleview",
        ["ScheduleList"] = "schedulelist",
        ["PrintLabel"] = "printlabel",
    };

    // The items a parent makes: data-cmd, id (empty: none), text.
    private static readonly string[][] _scheduleItems =
    [
        ["_ScheduleAdd_", "MainToolbarts__ScheduleAdd_", "Add"],
        ["_ScheduleView_", "MainToolbarts__ScheduleView_", "View"],
    ];

    private static readonly string[][] _printItems = [["PrintLabel", string.Empty, "Print Label"]];

    // The ids of the parents a click opens.
    private static readonly string[] _parents = ["MainToolbarts_Schedule", "MainToolbarts_Print", "MainToolbarts_Reports"];

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage());

    private static ScreenDef Content => LabData.FindScreen("SO301000")!;

    // The path a click on a parent posts to.
    public static string OpenPath(string parentId) => OpenPrefix + parentId;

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

        bool known = _routes.ContainsValue(path[RoutePrefix.Length..]) || _parents.Any(p => path == OpenPath(p));
        return known ? (200, "{\"status\":\"Saved\",\"screen\":\"" + Id + "\"}", "application/json") : null;
    }

    private static string BuildWrapper()
    {
        JsonObject root = JsonNode.Parse(Content.WrapperJson())!.AsObject();
        JsonArray all = [];
        foreach ((string id, string name, string display, string? parent) in _actions)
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
        static string Parent(string attributes, string label)
        {
            return "<li class=\"qp-tool-item\" " + attributes + "><i class=\"qp-icon\"></i>" + label
                + "<div class=\"qp-menu\" hidden></div></li>";
        }

        static string Tooltip(string name) =>
            "<qp-tooltip hidden><div class=\"tooltip-content\">" + name + "</div></qp-tooltip>";

        string toolbar = "<div class=\"qp-toolbar\" id=\"toolbar\"><ul class=\"qp-toolbar-list\" role=\"toolbar\">"
            + "<li><div class=\"qp-tool-button\" data-cmd=\"Save\">Save</div></li>"
            + Parent("id=\"MainToolbarts_Schedule\"", Tooltip("Schedules") + " " + Tooltip("Schedules"))
            + "<li><div class=\"qp-tool-button\" data-cmd=\"ScheduleList\">List</div></li>"
            + Parent("data-cmd=\"Print\"", "Print")
            + Parent("id=\"MainToolbarts_Reports\"", Tooltip("\n\t  \n\tReport\n\t   \t Forms  \n\t\t \n"))
            + Parent("id=\"MainToolbarts_Hidden\" hidden", Tooltip("Hidden"))
            + "</ul></div>";

        // The items each parent makes, and the time they take to come.
        string menus = JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["MainToolbarts_Schedule"] = new { delay = 0, items = _scheduleItems },
            ["MainToolbarts_Print"] = new { delay = 800, items = _printItems },
            ["MainToolbarts_Reports"] = new { delay = 0, items = Array.Empty<string[]>() },
        });
        string script = "(function(){var routes=" + JsonSerializer.Serialize(_routes) + ",menus=" + menus + ";"
            + "function post(p){fetch('" + RoutePrefix + "'+p,{method:'POST',headers:{'content-type':'application/json'},body:'{}'})"
            + ".then(function(r){return r.text();}).catch(function(){});}"
            + "function fill(box,list){box.textContent='';list.forEach(function(i){var d=document.createElement('div');"
            + "d.className='qp-menu-item';d.setAttribute('data-cmd',i[0]);if(i[1]){d.id=i[1];}d.textContent=i[2];box.appendChild(d);});"
            + "box.removeAttribute('hidden');}"
            + "document.addEventListener('click',function(e){"
            + "var b=e.target.closest('[data-cmd]'),route=b&&routes[b.getAttribute('data-cmd')];"
            + "if(route){var menu=b.closest('.qp-menu');if(menu){menu.setAttribute('hidden','');}post(route);return;}"
            + "var o=e.target.closest('.qp-tool-item');if(!o){return;}"
            + "var id=o.id||'MainToolbarts_'+o.getAttribute('data-cmd'),m=menus[id];if(!m){return;}post('open/'+id);"
            + "if(m.items.length){setTimeout(function(){fill(o.querySelector('.qp-menu'),m.items);},m.delay);}});})();";
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with menus made on a click</title><style>[hidden]{display:none !important}"
            + ".qp-toolbar-list{list-style:none;margin:0;padding:0;display:flex}"
            + ".qp-tool-button,.qp-tool-item{display:block;min-width:24px;min-height:24px;border:1px solid #c9ced6;margin:2px;cursor:pointer}"
            + ".qp-menu-item{display:block;padding:2px 8px;cursor:pointer}"
            + "</style></head><body data-screen=\"" + Id + "\">" + toolbar
            + "<fieldset id=\"" + content.FormId + "\">" + content.FieldsHtml() + "</fieldset>"
            + "<table id=\"" + content.GridContainerId + "\"><thead><tr>" + content.HeadersHtml() + "</tr></thead><tbody>"
            + content.RowsHtml() + "</tbody></table><script>" + script + "</script></body></html>";
    }
}
