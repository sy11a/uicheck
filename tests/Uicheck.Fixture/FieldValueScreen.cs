using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

// FV301000 (issue #143): a fake Modern UI screen whose form fields have the shape of a real one. The id of a field in
// the wrapper names a wrapper div around the control, not the control: the value is in the one form control inside it
// (a qp-selector input that shows the displayed text, a qp-check-box checkbox, a date editor input next to its
// button). The visible label of such a field names the wrapper div in its for, and a div is not labelable: the control
// has no accessible name. Each wrapper div is 420x72 with its label in the top 48 px, so a click on the middle of the
// div lands on the label, not on the control.
//
// The fields of the view CurrentDocument (summary, shown):
// - ShipVia "Ship Via": a selector, displayed text UPSGROUND - UPS Ground (and a hidden input with the key).
// - Residential "Residential Delivery": a checkbox, unchecked.
// - RequestedOn "Requested On": a date editor, 9/8/2014, with its calendar button.
// - Description "Description": a plain text input, empty.
// - DualValue "Dual Value": two shown inputs (ambiguous).
// - PickShown "Pick Shown": two inputs, one of them not shown (the shown one is the value).
// - EmptyField "Empty Field": no form control, a span of text only.
// - LateValue "Late Value": no form control until the button "Add late value" is clicked, then one after 3.5 s (longer than an act takes, within the 5 s element wait).
// - ExternalRef "External Ref": an input that has the label as its accessible name (aria-label).
// - ShipTo "Ship To": a plain input that is itself the element of the id, tied to its label.
// - CustomerOrder: no display name in the wrapper; the page label tied to its id says "Customer Order Nbr.".
// - Phone "Contact Phone": the label of BillingContact.Phone as well (two fields, one label).
// The view BillingContact (summary, shown): Phone "Contact Phone".
// The view Delivery on the closed tab Delivery: CarrierCode "Carrier Code" (shown once the tab is opened).
// The grid FvLines (isCollection): column Memo "Line Memo" (header "Memo"); the cell of row 1 holds an open editor
// whose div has the id of the column, the cell of row 2 shows its text only.
//
// The page is at /screen/FV301000, its wrapper at /ui/wrappers/FV301000. A click anywhere writes the tag name of its
// target in #fv-last-click (shown), so a test reads what a click hit. On every load the page fetches its load answer
// /api/screen/FV301000/load, which carries the code UPSGROUND of Ship Via (the clean-page net route).
//
// The fault switches (ScreenFaults), each off on a fresh site:
// - SelectorShowsDescription: Ship Via shows UPS Ground only (the load answer still carries the code).
// - AlternateOdd: External Ref holds EXT-1 on an odd load of the page and EXT-2 on an even one.
// - TurnRightAfter: Customer Order shows PO-00 at load and PO-77 that long after.
internal static class FieldValueScreen
{
    public const string Id = "FV301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string LoadPath = "/api/screen/" + Id + "/load";

    public const string ShipVia = "UPSGROUND - UPS Ground";
    public const string ShipViaCode = "UPSGROUND";
    public const string ShipViaDescription = "UPS Ground";
    public const string ExternalRef = "EXT-1";
    public const string ExternalRefEven = "EXT-2";
    public const string CustomerOrder = "PO-77";
    public const string CustomerOrderEarly = "PO-00";
    public const string RequestedOn = "9/8/2014";
    public const string PickShown = "the shown one";
    public const string LateValue = "arrived late";
    public const int LateMilliseconds = 3500;
    public const int WrapperWidth = 420;
    public const int WrapperHeight = 72;

    // The load answer of the page: the code of the selector, not its shown text.
    private const string LoadJson = "{\"view\":\"CurrentDocument\",\"fields\":{\"ShipVia\":\"" + ShipViaCode + "\"}}";

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage(ScreenFaults.None));

    // The page, the wrapper or the load answer of a GET of a path: the body and its content type, or null.
    public static (string Body, string ContentType)? Serve(string path, ScreenFaults faults)
    {
        return path switch
        {
            PagePath => (faults.TouchesFieldScreen ? BuildPage(faults) : _page.Value, "text/html; charset=utf-8"),
            WrapperPath => (_wrapper.Value, "application/json"),
            LoadPath => (LoadJson, "application/json"),
            _ => null,
        };
    }

    private static string BuildWrapper()
    {
        object[] containers =
        [
            Form("CurrentDocument",
            [
                ("ShipVia", "Ship Via"),
                ("Residential", "Residential Delivery"),
                ("RequestedOn", "Requested On"),
                ("Description", "Description"),
                ("DualValue", "Dual Value"),
                ("PickShown", "Pick Shown"),
                ("EmptyField", "Empty Field"),
                ("LateValue", "Late Value"),
                ("ExternalRef", "External Ref"),
                ("ShipTo", "Ship To"),
                ("CustomerOrder", string.Empty),
                ("Phone", "Contact Phone"),
            ]),
            Form("BillingContact", [("Phone", "Contact Phone")]),
            Form("Delivery", [("CarrierCode", "Carrier Code")]),
            new
            {
                id = "grid-FvLines",
                name = "FvLines_grid-FvLines",
                graphView = "FvLines",
                controlType = "QP-GRID",
                isCollection = true,
                fields = new[]
                {
                    new { id = "grid-FvLines_Memo_editor", fieldName = "Memo", viewName = "FvLines", displayName = "Line Memo" },
                },
            },
        ];

        object save = new { id = "save", actionName = "Save", displayName = "Save" };
        return JsonSerializer.Serialize(new
        {
            containers,
            fields = Array.Empty<object>(),
            actions = new[] { save },
            wrapperType = "screen",
        });
    }

    private static object Form(string view, (string Name, string Display)[] fields)
    {
        return new
        {
            id = "fs" + view,
            name = view + "_fs" + view,
            graphView = view,
            controlType = "QP-FIELDSET",
            isCollection = false,
            fields = fields.Select(f => new
            {
                id = FieldId(view, f.Name),
                fieldName = f.Name,
                viewName = view,
                displayName = f.Display,
            }).ToArray(),
        };
    }

    public static string FieldId(string view, string name) => "ed" + view + "-" + name;

    private static string BuildPage(ScreenFaults faults)
    {
        StringBuilder sb = new();
        AppendHead(sb);
        AppendFields(sb, faults);
        AppendRest(sb, faults);
        return sb.ToString();
    }

    private static void AppendHead(StringBuilder sb)
    {
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>").Append(Id)
            .Append(" - fake Modern UI screen with real-shaped field controls</title><style>[hidden]{display:none !important}")
            .Append("body{margin:0;padding:8px}qp-tabbar,qp-tab,qp-grid{display:block}")
            .Append(".qp-field{display:block;box-sizing:border-box;width:").Append(WrapperWidth).Append("px;height:")
            .Append(WrapperHeight).Append("px;overflow:hidden;margin:4px 0;border:1px solid #c9ced6}")
            .Append(".qp-field>label{display:block;height:48px;line-height:48px;padding-left:180px}")
            .Append(".qp-field input[type=text]{width:140px;height:18px}")
            .Append(".tab-header{display:inline-block;padding:4px 10px;cursor:pointer;border:1px solid #c9ced6}")
            .Append("</style></head><body data-screen=\"").Append(Id).Append("\">\n");
    }

    private static void AppendFields(StringBuilder sb, ScreenFaults faults)
    {
        sb.Append("<div id=\"fv-tools\"><button id=\"fv-add-late\" type=\"button\">Add late value</button>")
            .Append("<span id=\"fv-last-click\">none</span></div>\n");

        string shipVia = faults.SelectorShowsDescription ? ShipViaDescription : ShipVia;
        string externalRef = faults.AlternateOdd is false ? ExternalRefEven : ExternalRef;
        string customerOrder = faults.TurnRightAfter is null ? CustomerOrder : CustomerOrderEarly;
        sb.Append("<fieldset id=\"fsCurrentDocument\" wg-container=\"CurrentDocument_fsCurrentDocument\">");
        sb.Append(Wrapped("CurrentDocument", "ShipVia", "Ship Via",
            "<qp-selector><input type=\"text\" value=\"" + LabData.Html(shipVia) + "\"></qp-selector>"
            + "<input type=\"hidden\" value=\"" + ShipViaCode + "\">"));
        sb.Append(Wrapped("CurrentDocument", "Residential", "Residential Delivery",
            "<qp-check-box><input type=\"checkbox\"></qp-check-box>"));
        sb.Append(Wrapped("CurrentDocument", "RequestedOn", "Requested On",
            "<qp-datetime-edit><input type=\"text\" value=\"" + LabData.Html(RequestedOn) + "\">"
            + "<button type=\"button\" class=\"calendar\" tabindex=\"-1\">...</button></qp-datetime-edit>"));
        sb.Append(Wrapped("CurrentDocument", "Description", "Description", "<input type=\"text\" value=\"\">"));
        sb.Append(Wrapped("CurrentDocument", "DualValue", "Dual Value",
            "<input type=\"text\" value=\"first\"><input type=\"text\" value=\"second\">"));
        sb.Append(Wrapped("CurrentDocument", "PickShown", "Pick Shown",
            "<input type=\"text\" value=\"not shown\" style=\"display:none\"><input type=\"text\" value=\""
            + LabData.Html(PickShown) + "\">"));
        sb.Append(Wrapped("CurrentDocument", "EmptyField", "Empty Field", "<span class=\"read-only\">no control here</span>"));
        sb.Append(Wrapped("CurrentDocument", "LateValue", "Late Value", string.Empty));
        sb.Append(Wrapped("CurrentDocument", "ExternalRef", "External Ref",
            "<input type=\"text\" aria-label=\"External Ref\" value=\"" + externalRef + "\">"));

        // Ship To: the element of the id is the input itself, and its label is tied to it.
        string shipTo = FieldId("CurrentDocument", "ShipTo");
        sb.Append("<div><label for=\"").Append(shipTo).Append("\">Ship To</label><input id=\"").Append(shipTo)
            .Append("\" type=\"text\" value=\"Main Office\"></div>");
        sb.Append(Wrapped("CurrentDocument", "CustomerOrder", "Customer Order Nbr.", "<input type=\"text\" value=\"" + customerOrder + "\">"));
        sb.Append(Wrapped("CurrentDocument", "Phone", "Contact Phone", "<input type=\"text\" value=\"555-0100\">"));
        sb.Append("</fieldset>\n");
    }

    private static void AppendRest(StringBuilder sb, ScreenFaults faults)
    {
        sb.Append("<fieldset id=\"fsBillingContact\" wg-container=\"BillingContact_fsBillingContact\">")
            .Append(Wrapped("BillingContact", "Phone", "Contact Phone", "<input type=\"text\" value=\"555-0199\">"))
            .Append("</fieldset>\n");

        sb.Append("<qp-grid id=\"grid-FvLines\" wg-container=\"FvLines_grid-FvLines\"><table><thead><tr><th>Memo</th></tr></thead><tbody>")
            .Append("<tr><td data-field=\"grid-FvLines_Memo_editor\"><div id=\"grid-FvLines_Memo_editor\">")
            .Append("<input type=\"text\" value=\"memo one\"></div></td></tr>")
            .Append("<tr><td data-field=\"grid-FvLines_Memo_editor\">memo two</td></tr>")
            .Append("</tbody></table></qp-grid>\n");

        sb.Append("<qp-tabbar id=\"tabsFv\"><div class=\"qp-tabbar-header\">")
            .Append("<div class=\"tab-header\" tabid=\"tab-General\"><span class=\"tab-caption\">General</span></div>")
            .Append("<div class=\"tab-header\" tabid=\"tab-Delivery\"><span class=\"tab-caption\">Delivery</span></div>")
            .Append("</div>\n<qp-tab id=\"tab-General\"><p>General content</p></qp-tab>\n")
            .Append("<qp-tab id=\"tab-Delivery\" hidden><fieldset id=\"fsDelivery\" wg-container=\"Delivery_fsDelivery\">")
            .Append(Wrapped("Delivery", "CarrierCode", "Carrier Code", "<input type=\"text\" value=\"DHL-EXPRESS\">"))
            .Append("</fieldset></qp-tab>\n</qp-tabbar>\n");

        sb.Append("<script>").Append(Script(faults)).Append("</script></body></html>");
    }

    // A field as a Modern UI screen gives it: the id on a wrapper div, the label tied to that div (no name for the
    // control), the control inside.
    private static string Wrapped(string view, string name, string label, string control)
    {
        string id = FieldId(view, name);
        return "<div class=\"qp-field\" id=\"" + id + "\"><label for=\"" + id + "\">" + LabData.Html(label) + "</label>"
            + control + "</div>";
    }

    // The page fetches its load answer on every load; the click on a tab header shows its tab and hides the others; the
    // button of the late field adds its input after a pause; every click writes the tag name of its target. With the
    // fault: Customer Order turns right after its delay.
    private static string Script(ScreenFaults faults)
    {
        string late = FieldId("CurrentDocument", "LateValue");
        const string load = "fetch('" + LoadPath + "').then(function(r){return r.text();}).catch(function(){});";
        string turn = faults.TurnRightAfter is TimeSpan after
            ? "setTimeout(function(){var c=document.querySelector('#" + FieldId("CurrentDocument", "CustomerOrder") + " input');"
                + "c.setAttribute('value','" + CustomerOrder + "');c.value='" + CustomerOrder + "';},"
                + ((long)after.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + ");"
            : string.Empty;
        return "(function(){" + load + turn
            + "document.addEventListener('click',function(e){"
            + "document.getElementById('fv-last-click').textContent=e.target.tagName;"
            + "var h=e.target.closest('[tabid]');if(!h){return;}"
            + "var id=h.getAttribute('tabid');document.querySelectorAll('qp-tab').forEach(function(t){"
            + "if(t.id===id){t.removeAttribute('hidden');}else{t.setAttribute('hidden','');}});});"
            + "document.getElementById('fv-add-late').addEventListener('click',function(){setTimeout(function(){"
            + "var i=document.createElement('input');i.type='text';i.value='" + LateValue + "';"
            + "document.getElementById('" + late + "').appendChild(i);}," + LateMilliseconds.ToString(CultureInfo.InvariantCulture) + ");});"
            + "})();";
    }
}
