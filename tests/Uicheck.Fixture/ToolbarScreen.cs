using System.Text.Json;
using System.Text.Json.Nodes;

namespace Uicheck.Fixture;

// TB301000: a fake Modern UI screen whose actions have the shape of a real Acumatica 2026 R2 screen (issue #137). The
// wrapper lists the toolbar actions of the screen in "allActions" ({"id":"MainToolbarts_Save","actionName":"Save",
// "displayName":"Save"}, Save & Close as SaveCloseToList, a child CopyPaste@SaveTemplate of the CopyPaste menu, Hold
// as putOnHold) and only the actions outside the screen in "actions" (UI Configuration...). The toolbar buttons are
// icons without an accessible name that carry the action name in data-cmd; no element has the id of an action. A
// hidden copy of the Save button sits in a closed overflow menu before the visible one. The form and the grid are
// those of SO301000 (view Order, grid Details).
//
// A click on a button posts to /api/screen/TB301000/<route> (Save -> save, SaveCloseToList -> saveclose,
// CopyPaste@SaveTemplate -> savetemplate, putOnHold -> hold, Cancel -> cancel): the server answers {"status":"Saved"}
// and its RequestedPaths shows which one came.
//
// The fault switches (ScreenFaults), each off on a fresh site: ActionSwapped makes the button of Save post to the
// route of Hold; SaveSendsFields makes the toolbar post the edited fields of the form with its command ({"command":
// "Save","fields":{"edOrder-Description":"..."}}) and an x-click header that names the page load and the click, and the
// page shows the values of Landed (a save the server applied).
internal static class ToolbarScreen
{
    public const string Id = "TB301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string RoutePrefix = "/api/screen/" + Id + "/";
    public const string SaveRoute = RoutePrefix + "save";

    // The toolbar actions: id, actionName, displayName, the route of a click, shown on the toolbar.
    private static readonly (string Id, string ActionName, string DisplayName, string Route, bool Shown)[] _toolbar =
    [
        ("MainToolbarts_Save", "Save", "Save", "save", true),
        ("MainToolbarts_SaveCloseToList", "SaveCloseToList", "Save & Close", "saveclose", true),
        ("MainToolbarts_Cancel", "Cancel", "Cancel", "cancel", true),
        ("MainToolbarts_putOnHold", "putOnHold", "Hold", "hold", true),
        ("MainToolbarts_CopyPaste@SaveTemplate", "CopyPaste@SaveTemplate", "Save as Template...", "savetemplate", false),
    ];

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage(ScreenFaults.None));

    /// <summary>
    /// The routes a click posts to, by action name.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Routes { get; } =
        _toolbar.ToDictionary(a => a.ActionName, a => RoutePrefix + a.Route, StringComparer.Ordinal);

    private static ScreenDef Content => LabData.FindScreen("SO301000")!;

    // True when the id is the one of a field of the form of the page.
    public static bool IsFormField(string id)
    {
        ScreenDef content = Content;
        return content.Fields.Any(f => string.Equals(content.FieldId(f), id, StringComparison.Ordinal));
    }

    // The page, the wrapper or the answer of a click of a path: the status, the body and its content type, or null.
    public static (int Status, string Body, string ContentType)? Serve(string method, string path, ScreenFaults faults)
    {
        if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return path switch
            {
                PagePath => (200, faults.TouchesToolbar ? BuildPage(faults) : _page.Value, "text/html; charset=utf-8"),
                WrapperPath => (200, _wrapper.Value, "application/json"),
                _ => null,
            };
        }

        return string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)
            && path.StartsWith(RoutePrefix, StringComparison.Ordinal)
            && _toolbar.Any(a => a.Route == path[RoutePrefix.Length..])
            ? (200, "{\"status\":\"Saved\",\"screen\":\"" + Id + "\"}", "application/json")
            : null;
    }

    private static string BuildWrapper()
    {
        JsonObject root = JsonNode.Parse(Content.WrapperJson())!.AsObject();
        JsonArray all = [];
        all.Add(new JsonObject
        {
            ["id"] = "MainToolbarts_CopyPaste",
            ["actionName"] = "CopyPaste",
            ["displayName"] = "Clipboard",
            ["visible"] = true,
        });
        foreach ((string id, string name, string display, _, bool shown) in _toolbar)
        {
            JsonObject action = new()
            {
                ["id"] = id,
                ["actionName"] = name,
                ["displayName"] = display,
                ["visible"] = shown,
            };
            if (name.StartsWith("CopyPaste@", StringComparison.Ordinal))
            {
                action["parentActionName"] = "MainToolbarts_CopyPaste";
            }

            all.Add(action);
        }

        root["actions"] = new JsonArray(
            new JsonObject
            {
                ["id"] = "screenConfiguration",
                ["actionName"] = "ActionConfigureScreen",
                ["displayName"] = "UI Configuration",
                ["nonScreenAction"] = true,
            },
            new JsonObject
            {
                ["id"] = "selectProject",
                ["actionName"] = "ActionSelectProject",
                ["displayName"] = "Select Project...",
                ["nonScreenAction"] = true,
            });
        root["allActions"] = all;
        root["toolBar"] = new JsonObject
        {
            ["items"] = new JsonArray(_toolbar.Where(a => a.Shown).Select(a => (JsonNode)new JsonObject
            {
                ["commandName"] = a.ActionName,
                ["toolTip"] = a.DisplayName,
            }).ToArray()),
        };
        return root.ToJsonString();
    }

    private static string BuildPage(ScreenFaults faults)
    {
        ScreenDef content = Content;
        content = content with
        {
            Fields = [.. content.Fields.Select(f => faults.Landed.TryGetValue(content.FieldId(f), out string? value) ? f with { Value = value } : f)],
        };
        static string Button(string name) =>
            "<div class=\"qp-tool-button\" data-cmd=\"" + LabData.Html(name) + "\"><i class=\"qp-icon qp-icon-" + LabData.Html(name) + "\"></i></div>";

        // The overflow menu comes first and is closed: its copy of Save is in the DOM, hidden.
        string toolbar = "<div class=\"qp-toolbar\" id=\"toolbar\">"
            + "<div class=\"qp-overflow\" hidden>" + Button("Save") + "</div>"
            + string.Concat(_toolbar.Where(a => a.Shown).Select(a => Button(a.ActionName)))
            + "<div class=\"qp-tool-button\" data-cmd=\"CopyPaste\"><i class=\"qp-icon qp-icon-CopyPaste\"></i></div>"
            + "<div class=\"qp-menu\" id=\"menuCopyPaste\" hidden>" + Button("CopyPaste@SaveTemplate") + "</div>"
            + "</div>";
        Dictionary<string, string> routeMap = _toolbar.ToDictionary(a => a.ActionName, a => a.Route, StringComparer.Ordinal);
        if (faults.ActionSwapped)
        {
            routeMap["Save"] = "hold";
        }

        string routes = JsonSerializer.Serialize(routeMap);
        string edited = faults.SaveSendsFields
            ? "function edited(){var f={};document.querySelectorAll('fieldset input[id]').forEach(function(i){"
                + "if(i.value!==i.defaultValue){f[i.id]=i.value;}});return f;}"
            : string.Empty;
        string body = faults.SaveSendsFields ? "{command:cmd,fields:edited()}" : "{command:cmd}";

        // With SaveSendsFields each post carries x-click: "<page>.<n>", a random id of the page load and the number of
        // the click on it; a resend by the browser carries the header of the click it resends.
        string clicks = faults.SaveSendsFields ? "var page=Math.random().toString(36).slice(2),clicks=0;" : string.Empty;
        string click = faults.SaveSendsFields ? "clicks++;" : string.Empty;
        string clickHeader = faults.SaveSendsFields ? ",'x-click':page+'.'+clicks" : string.Empty;
        string script = "(function(){var routes=" + routes + ";" + edited + clicks
            + "document.addEventListener('click',function(e){var b=e.target.closest('[data-cmd]');if(!b){return;}"
            + "var cmd=b.getAttribute('data-cmd');"
            + "if(cmd==='CopyPaste'){var m=document.getElementById('menuCopyPaste');if(m.hasAttribute('hidden')){m.removeAttribute('hidden');}else{m.setAttribute('hidden','');}return;}"
            + "var route=routes[cmd];if(!route){return;}window.__LAST_CMD__=cmd;" + click
            + "fetch('" + RoutePrefix + "'+route,{method:'POST',headers:{'content-type':'application/json'" + clickHeader + "},body:JSON.stringify(" + body + ")})"
            + ".then(function(r){return r.text();}).catch(function(){});});})();";
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with real-shaped actions</title><style>[hidden]{display:none !important}"
            + ".qp-tool-button{display:inline-block;width:24px;height:24px;border:1px solid #c9ced6;margin:2px;cursor:pointer}"
            + "</style></head><body data-screen=\"" + Id + "\">" + toolbar
            + "<fieldset id=\"" + content.FormId + "\">" + content.FieldsHtml() + "</fieldset>"
            + "<table id=\"" + content.GridContainerId + "\"><thead><tr>" + content.HeadersHtml() + "</tr></thead><tbody>"
            + content.RowsHtml() + "</tbody></table><script>" + script + "</script></body></html>";
    }
}
