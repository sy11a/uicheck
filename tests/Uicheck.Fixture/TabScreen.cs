using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

// TS301000: a fake Modern UI screen whose tabs and grids have the shapes the acuui layer reads on a real screen
// (issues #125, #126). The tab headers are not ARIA tabs: each is a div that names its tab in tabid
// (tabid="tab-Shipping"), and a click on it shows that qp-tab and hides the others. Details is open; Shipping, Totals
// and Approvals are closed (hidden), and the header of Approvals is not shown either. A hidden label sits outside any
// tab (Internal Note).
//
// The grids:
// - Transactions (tab Details) is a real-shaped Modern UI grid: a header table, a content table
//   (table.grid-content-table) whose tbody holds the virtual-repeat buffers, 10 data rows (tr[data-index]), the new row
//   and the row template, a footer table with a total row and the records counter. Only the 10 rows are data.
// - Packages (tab Shipping, closed) is real-shaped with 3 data rows; Taxes and Discounts (tab Totals, closed) 1 each.
// - Allocations (no tab) is real-shaped with 2 data rows, a qp-loader-indicator and a qp-empty-message (both hidden);
//   the buttons above it reload it: with the loader for 3 s, without loader and rows for 3 s (pending), with the
//   loader for ever (stuck), or empty with its empty message. The loader and the pending reload end with 6 rows; the
//   records counter follows the rows.
// - Lines (no tab) is the generic shape: one table, a group row of th only, 4 data rows, a nested grid (LineNotes,
//   2 rows) in the cell of the first one, and a tfoot total row. Only the 4 rows are data.
//
// The form fields: Order Nbr. and Ship To on the summary (shown); Ship Via, Ship Date and Freight Terms on Shipping;
// Freight Total on Totals; Approver on Approvals. The page is at /screen/TS301000, its wrapper at
// /ui/wrappers/TS301000. With the switch "field moved" (ScreenFaults.FieldMoved) Ship Via is on the tab Totals, while
// the wrapper still lists it in the form of Shipping. With the switch "field moved, stale copy left"
// (ScreenFaults.FieldMovedStale) Ship Via is on the tab Totals as edTotals-ShipVia with UPS-2DAY, and a stale
// edShipping-ShipVia with FEDEX-GROUND stays on Shipping.
internal static class TabScreen
{
    public const string Id = "TS301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;

    public const int TransactionsRows = 10;
    public const int PackagesRows = 3;
    public const int AllocationsRows = 2;
    public const int ReloadedRows = 6;
    public const int LinesRows = 4;
    public const int ReloadMilliseconds = 3000;

    public const string OrderNbr = "SO-004711";
    public const string ShipTo = "Main Office";
    public const string ShipVia = "FEDEX-GROUND";

    // The value of Ship Via on the tab Totals under the switch "field moved, stale copy left".
    public const string MovedShipVia = "UPS-2DAY";

    // The grids of the wrapper: view, the id of its tab (empty when it is on no tab), and its columns.
    private static readonly (string View, string Tab, string[] Columns)[] _grids =
    [
        ("Transactions", "tab-Details", ["InventoryID", "Quantity"]),
        ("Packages", "tab-Shipping", ["BoxID", "Weight"]),
        ("Taxes", "tab-Totals", ["TaxID", "TaxAmount"]),
        ("Discounts", "tab-Totals", ["DiscountID", "DiscountAmount"]),
        ("Allocations", string.Empty, ["LotSerialNbr", "Qty"]),
        ("Lines", string.Empty, ["LineNbr", "Notes"]),
    ];

    // The field the switch "field moved" puts on the tab Totals instead of Shipping; the wrapper keeps it in Shipping.
    public const string MovedFieldId = "edShipping-ShipVia";

    private static readonly Lazy<string> _wrapper = new(() => BuildWrapper());
    private static readonly Lazy<string> _page = new(() => BuildPage(moved: false));

    // The page or the wrapper of a GET of a path: the body and its content type, or null.
    public static (string Body, string ContentType)? Serve(string path, ScreenFaults faults)
    {
        return path switch
        {
            PagePath => (faults.FieldMoved || faults.FieldMovedStale ? BuildPage(faults.FieldMoved, faults.FieldMovedStale) : _page.Value, "text/html; charset=utf-8"),
            WrapperPath => (_wrapper.Value, "application/json"),
            _ => null,
        };
    }

    private static string BuildWrapper()
    {
        List<object> containers =
        [
            Form("Document", ["OrderNbr:Order Nbr.", "ShipTo:Ship To"]),
            Form("Shipping", ["ShipVia:Ship Via", "ShipDate:Ship Date", "FreightTerms:Freight Terms"]),
        ];
        foreach ((string view, _, string[] columns) in _grids)
        {
            string id = "grid-" + view;
            containers.Add(new
            {
                id,
                name = view + "_" + id,
                graphView = view,
                controlType = "QP-GRID",
                isCollection = true,
                fields = columns.Select(c => new
                {
                    id = id + "_" + c + "_editor",
                    fieldName = c,
                    viewName = view,
                    displayName = c,
                }).ToArray(),
            });
        }

        object save = new { id = "save", actionName = "Save", displayName = "Save" };
        return JsonSerializer.Serialize(new
        {
            containers,
            fields = Array.Empty<object>(),
            actions = new[] { save },
            wrapperType = "screen",
        });
    }

    private static object Form(string view, string[] fields)
    {
        return new
        {
            id = "fs" + view,
            name = view + "_fs" + view,
            graphView = view,
            controlType = "QP-FIELDSET",
            isCollection = false,
            fields = fields.Select(f => f.Split(':')).Select(f => new
            {
                id = "ed" + view + "-" + f[0],
                fieldName = f[0],
                viewName = view,
                displayName = f[1],
            }).ToArray(),
        };
    }

    // The page; moved: Ship Via sits on the tab Totals, not in the form of the tab Shipping; stale: Ship Via sits on the
    // tab Totals under its own id with the new value, and the old one stays on Shipping with the old value.
    private static string BuildPage(bool moved, bool stale = false)
    {
        string shipVia = Field("Shipping", "ShipVia", "Ship Via", ShipVia);
        string current = stale ? Field("Totals", "ShipVia", "Ship Via", MovedShipVia) : string.Empty;
        StringBuilder sb = new();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>").Append(Id)
            .Append(" - fake Modern UI screen with real-shaped tabs and grids</title><style>[hidden]{display:none !important}")
            .Append("qp-tabbar,qp-tab,qp-grid{display:block}.row-template{display:none}")
            .Append(".tab-header{display:inline-block;padding:4px 10px;cursor:pointer;border:1px solid #c9ced6}")
            .Append("</style></head><body data-screen=\"").Append(Id).Append("\">\n");

        sb.Append("<fieldset id=\"fsDocument\" wg-container=\"Document_fsDocument\">")
            .Append(Field("Document", "OrderNbr", "Order Nbr.", OrderNbr))
            .Append(Field("Document", "ShipTo", "Ship To", ShipTo))
            .Append("</fieldset>\n");
        sb.Append("<div class=\"qp-field-hidden\" hidden>").Append(Field("Document", "InternalNote", "Internal Note", string.Empty))
            .Append("</div>\n");

        sb.Append("<div class=\"grid-tools\">")
            .Append("<button id=\"reload-loading\" type=\"button\">Reload with loader</button>")
            .Append("<button id=\"reload-pending\" type=\"button\">Reload without loader</button>")
            .Append("<button id=\"reload-stuck\" type=\"button\">Reload for ever</button>")
            .Append("<button id=\"reload-empty\" type=\"button\">Reload empty</button></div>\n");
        AppendModernGrid(sb, "Allocations", AllocationsRows, withStates: true);
        AppendGenericGrid(sb);

        sb.Append("<qp-tabbar id=\"tabsDocument\"><div class=\"qp-tabbar-header\">")
            .Append(Header("Details", shown: true))
            .Append(Header("Shipping", shown: true))
            .Append(Header("Totals", shown: true))
            .Append(Header("Approvals", shown: false))
            .Append("</div>\n");

        sb.Append("<qp-tab id=\"tab-Details\">");
        AppendModernGrid(sb, "Transactions", TransactionsRows, withStates: false);
        sb.Append("</qp-tab>\n<qp-tab id=\"tab-Shipping\" hidden><fieldset id=\"fsShipping\" wg-container=\"Shipping_fsShipping\">")
            .Append(moved ? string.Empty : shipVia)
            .Append(Field("Shipping", "ShipDate", "Ship Date", "2026-11-20"))
            .Append(Field("Shipping", "FreightTerms", "Freight Terms", "Prepaid"))
            .Append("</fieldset>");
        AppendModernGrid(sb, "Packages", PackagesRows, withStates: false);
        sb.Append("</qp-tab>\n<qp-tab id=\"tab-Totals\" hidden>")
            .Append(moved ? shipVia : string.Empty)
            .Append(current)
            .Append(Field("Totals", "FreightTotal", "Freight Total", "12.00"));
        AppendModernGrid(sb, "Taxes", 1, withStates: false);
        AppendModernGrid(sb, "Discounts", 1, withStates: false);
        sb.Append("</qp-tab>\n<qp-tab id=\"tab-Approvals\" hidden>")
            .Append(Field("Approvals", "Approver", "Approver", "J. Doe"))
            .Append("</qp-tab>\n</qp-tabbar>\n");

        sb.Append("<script>").Append(Script()).Append("</script></body></html>");
        return sb.ToString();
    }

    private static string Field(string view, string name, string label, string value)
    {
        string id = "ed" + view + "-" + name;
        return "<div><label for=\"" + id + "\">" + LabData.Html(label) + "</label><input id=\"" + id
            + "\" type=\"text\" value=\"" + LabData.Html(value) + "\"></div>";
    }

    // The header of a tab as the tab bar of a real screen gives it: no role, the id of the tab in tabid.
    private static string Header(string caption, bool shown)
    {
        string hidden = shown ? string.Empty : " hidden";
        return "<div class=\"tab-header\" tabid=\"tab-" + caption + "\"" + hidden + "><span class=\"tab-caption\">" + caption + "</span></div>";
    }

    // A Modern UI grid: the header table, the content table with its buffers, the data rows, the new row and the row
    // template, and the footer with a total row and the records counter.
    private static void AppendModernGrid(StringBuilder sb, string view, int rows, bool withStates)
    {
        string id = "grid-" + view;
        string[] columns = _grids.Single(g => g.View == view).Columns;
        sb.Append(CultureInfo.InvariantCulture, $"<qp-grid id=\"{id}\" wg-container=\"{view}_{id}\">");
        sb.Append("<div class=\"grid-header\"><table class=\"grid-header-table\"><thead><tr>");
        foreach (string column in columns)
        {
            sb.Append("<th>").Append(view).Append(' ').Append(column).Append("</th>");
        }

        sb.Append("</tr></thead></table></div><div class=\"grid-body\"><table class=\"grid-content-table\"><tbody>");
        sb.Append("<tr class=\"buffer-row top-buffer\" style=\"height:0\"></tr>");
        for (int r = 0; r < rows; r++)
        {
            sb.Append(DataRow(view, columns, r));
        }

        sb.Append("<tr class=\"new-row\">").Append(string.Concat(columns.Select(_ => "<td></td>"))).Append("</tr>");
        sb.Append("<tr class=\"row-template\">").Append(string.Concat(columns.Select(_ => "<td></td>"))).Append("</tr>");
        sb.Append("<tr class=\"buffer-row bottom-buffer\" style=\"height:0\"></tr></tbody></table></div>");
        if (withStates)
        {
            sb.Append("<qp-loader-indicator hidden>Loading...</qp-loader-indicator>");
            sb.Append("<qp-empty-message hidden>No records found.</qp-empty-message>");
        }

        sb.Append("<div class=\"grid-footer\"><table class=\"grid-footer-table\"><tbody><tr><td>Total</td><td>")
            .Append(rows.ToString(CultureInfo.InvariantCulture))
            .Append(CultureInfo.InvariantCulture, $"</td></tr></tbody></table><span class=\"records-counter\">1 - {rows} of {rows}</span></div>");
        sb.Append("</qp-grid>\n");
    }

    private static string DataRow(string view, string[] columns, int index)
    {
        StringBuilder row = new();
        row.Append(CultureInfo.InvariantCulture, $"<tr class=\"grid-row\" data-index=\"{index}\">");
        foreach (string column in columns)
        {
            row.Append(CultureInfo.InvariantCulture, $"<td>{view}-{column}-{index + 1:000}</td>");
        }

        return row.Append("</tr>").ToString();
    }

    // The generic grid: one table, a group row of th only, the data rows, a nested grid in a cell, a tfoot row.
    private static void AppendGenericGrid(StringBuilder sb)
    {
        sb.Append("<qp-grid id=\"grid-Lines\" wg-container=\"Lines_grid-Lines\"><table class=\"lines-table\"><thead><tr><th>Line</th><th>Notes</th></tr></thead><tbody>");
        sb.Append("<tr class=\"group-row\"><th colspan=\"2\">Group A</th></tr>");
        for (int r = 1; r <= LinesRows; r++)
        {
            string notes = r is 1
                ? "<qp-grid id=\"grid-LineNotes\"><table><tbody><tr><td>Note 1</td></tr><tr><td>Note 2</td></tr></tbody></table></qp-grid>"
                : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>Line {r}</td><td>{notes}</td></tr>");
        }

        sb.Append("</tbody><tfoot><tr><td>Total</td><td>")
            .Append(LinesRows.ToString(CultureInfo.InvariantCulture))
            .Append("</td></tr></tfoot></table></qp-grid>\n");
    }

    // The click on a tab header shows its tab and hides the others; the reload buttons empty Allocations and fill it
    // again (or not) the way a loading grid does.
    private static string Script()
    {
        string delay = ReloadMilliseconds.ToString(CultureInfo.InvariantCulture);
        string rows = ReloadedRows.ToString(CultureInfo.InvariantCulture);
        return "(function(){"
            + "document.addEventListener('click',function(e){var h=e.target.closest('[tabid]');if(!h){return;}"
            + "var id=h.getAttribute('tabid');document.querySelectorAll('qp-tab').forEach(function(t){"
            + "if(t.id===id){t.removeAttribute('hidden');}else{t.setAttribute('hidden','');}});});"
            + "var g=document.getElementById('grid-Allocations');var body=g.querySelector('table.grid-content-table > tbody');"
            + "var loader=g.querySelector('qp-loader-indicator');var empty=g.querySelector('qp-empty-message');"
            + "var counter=g.querySelector('.records-counter');"
            + "function clear(){body.querySelectorAll('tr[data-index]').forEach(function(r){r.remove();});counter.textContent='0 - 0 of 0';}"
            + "function fill(n){clear();var a=body.querySelector('tr.new-row');for(var i=0;i<n;i++){var r=document.createElement('tr');"
            + "r.className='grid-row';r.setAttribute('data-index',String(i));r.innerHTML='<td>Lot '+(i+1)+'</td><td>1</td>';body.insertBefore(r,a);}counter.textContent='1 - '+n+' of '+n;}"
            + "function on(id,f){document.getElementById(id).addEventListener('click',f);}"
            + "on('reload-loading',function(){clear();loader.removeAttribute('hidden');setTimeout(function(){loader.setAttribute('hidden','');fill(" + rows + ");}," + delay + ");});"
            + "on('reload-pending',function(){clear();setTimeout(function(){fill(" + rows + ");}," + delay + ");});"
            + "on('reload-stuck',function(){clear();loader.removeAttribute('hidden');});"
            + "on('reload-empty',function(){clear();empty.removeAttribute('hidden');});"
            + "})();";
    }
}
