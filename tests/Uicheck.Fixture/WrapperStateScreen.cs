using System.Text.Json;

namespace Uicheck.Fixture;

// WS301000: a fake Modern UI screen whose field wrappers hold a state or a list of options the control inside them does
// not show. The id of a field names a wrapper div around one form control, as on FV301000. The inputs are never
// natively disabled or read-only. The fields of the view CurrentDocument:
// - Off "Off": the wrapper says aria-disabled="true", the input says nothing.
// - OffSilent "Off Silent": the wrapper says aria-disabled="true", the input says aria-disabled="false", so the nearest
//   holder of the attribute on the input itself says it takes input.
// - Locked "Locked": the wrapper says aria-readonly="true".
// - LockedInner "Locked Inner": a container between the wrapper and the input says aria-readonly="true".
// - Action "Action": a combobox input and a listbox with the options Process and Process All.
// - Note "Note": a plain input, no state and no options.
// A click anywhere writes the id of the field wrapper of its target in #ws-hit (none until then).
//
// The page is at /screen/WS301000, its wrapper at /ui/wrappers/WS301000.
internal static class WrapperStateScreen
{
    public const string Id = "WS301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;

    private const string View = "CurrentDocument";

    private static readonly (string Name, string Display)[] _fields =
    [
        ("Off", "Off"),
        ("OffSilent", "Off Silent"),
        ("Locked", "Locked"),
        ("LockedInner", "Locked Inner"),
        ("Action", "Action"),
        ("Note", "Note"),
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

    private static string FieldId(string name) => "ed" + View + "-" + name;

    private static string BuildWrapper()
    {
        object form = new
        {
            id = "fs" + View,
            name = View + "_fs" + View,
            graphView = View,
            controlType = "QP-FIELDSET",
            isCollection = false,
            fields = _fields.Select(f => new
            {
                id = FieldId(f.Name),
                fieldName = f.Name,
                viewName = View,
                displayName = f.Display,
            }).ToArray(),
        };
        return JsonSerializer.Serialize(new
        {
            containers = new[] { form },
            fields = Array.Empty<object>(),
            actions = Array.Empty<object>(),
            wrapperType = "screen",
        });
    }

    private static string Wrapped(string name, string label, string state, string control)
    {
        string id = FieldId(name);
        return "<div class=\"qp-field\" id=\"" + id + "\"" + state + "><label for=\"" + id + "\">" + LabData.Html(label)
            + "</label>" + control + "</div>";
    }

    private static string BuildPage()
    {
        const string input = "<input type=\"text\" value=\"before\">";
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with wrapper states and options</title></head><body data-screen=\"" + Id + "\">"
            + "<p id=\"ws-hit\">none</p><fieldset id=\"fs" + View + "\" wg-container=\"" + View + "_fs" + View + "\">"
            + Wrapped("Off", "Off", " aria-disabled=\"true\"", input)
            + Wrapped("OffSilent", "Off Silent", " aria-disabled=\"true\"",
                "<input type=\"text\" aria-disabled=\"false\" value=\"before\">")
            + Wrapped("Locked", "Locked", " aria-readonly=\"true\"", input)
            + Wrapped("LockedInner", "Locked Inner", string.Empty,
                "<qp-text-editor aria-readonly=\"true\">" + input + "</qp-text-editor>")
            + Wrapped("Action", "Action", string.Empty,
                "<input type=\"text\" role=\"combobox\" value=\"\"><ul role=\"listbox\">"
                + "<li role=\"option\">Process</li><li role=\"option\">Process All</li></ul>")
            + Wrapped("Note", "Note", string.Empty, input)
            + "</fieldset><script>document.addEventListener('click',function(e){var w=e.target.closest('.qp-field');"
            + "if(w){document.getElementById('ws-hit').textContent=w.id;}});</script></body></html>";
    }
}
