using System.Text.Json;

namespace Uicheck.Fixture;

// MG301000: a fake Modern UI screen whose fields carry validation messages. The id of a field names a wrapper div around
// one text input, as on FV301000. The fields of the view CurrentDocument:
// - Warned "Warned": the wrapper has a title, nothing says the value is invalid.
// - WarnedInput "Warned Input": the input has the title.
// - Failed "Failed": the input says aria-invalid="true", the wrapper names a hidden element with the text in
//   aria-describedby.
// - FailedWrapper "Failed Wrapper": the wrapper says aria-invalid="true" and has a title.
// - Described "Described": the input names three elements in aria-describedby: one that is not there, one with no text
//   and one with the text. Nothing says the value is invalid.
// - Long "Long": the title of the wrapper has line breaks, quotes and more than 600 characters.
// - Silent "Silent": the input says aria-invalid="true" and no message is named.
// - Plain "Plain": no message and no state.
// - Absent "Absent": the wrappers response names it, the page has no element of it.
//
// The page is at /screen/MG301000, its wrapper at /ui/wrappers/MG301000.
internal static class MessageScreen
{
    public const string Id = "MG301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;

    private const string View = "CurrentDocument";

    private static readonly (string Name, string Display)[] _fields =
    [
        ("Warned", "Warned"),
        ("WarnedInput", "Warned Input"),
        ("Failed", "Failed"),
        ("FailedWrapper", "Failed Wrapper"),
        ("Described", "Described"),
        ("Long", "Long"),
        ("Silent", "Silent"),
        ("Plain", "Plain"),
        ("Absent", "Absent"),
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

    private static string Wrapped(string name, string label, string wrapper, string input)
    {
        string id = FieldId(name);
        return "<div class=\"qp-field\" id=\"" + id + "\"" + wrapper + "><label for=\"" + id + "\">" + LabData.Html(label)
            + "</label><input type=\"text\" value=\"before\"" + input + "></div>";
    }

    private static string BuildPage()
    {
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Id
            + " - fake Modern UI screen with validation messages</title></head><body data-screen=\"" + Id + "\">"
            + "<fieldset id=\"fs" + View + "\" wg-container=\"" + View + "_fs" + View + "\">"
            + Wrapped("Warned", "Warned", " title=\"The date is in a closed period\"", string.Empty)
            + Wrapped("WarnedInput", "Warned Input", string.Empty, " title=\"The price is below cost\"")
            + Wrapped("Failed", "Failed", " aria-describedby=\"msg-failed\"", " aria-invalid=\"true\"")
            + Wrapped("FailedWrapper", "Failed Wrapper", " aria-invalid=\"true\" title=\"A customer is required\"",
                string.Empty)
            + Wrapped("Described", "Described", string.Empty,
                " aria-describedby=\"msg-gone msg-blank msg-described\" aria-invalid=\"false\"")
            + Wrapped("Long", "Long", " title=\"Say &quot;no&quot;&#10;  twice " + new string('x', 600) + "\"", string.Empty)
            + Wrapped("Silent", "Silent", string.Empty, " aria-invalid=\"true\"")
            + Wrapped("Plain", "Plain", string.Empty, string.Empty)
            + "</fieldset>"
            + "<div id=\"msg-failed\" hidden>Quantity must be\n   positive</div>"
            + "<div id=\"msg-blank\" hidden>  </div>"
            + "<div id=\"msg-described\" hidden>Check the unit</div></body></html>";
    }
}
