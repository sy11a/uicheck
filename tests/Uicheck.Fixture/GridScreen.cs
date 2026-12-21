using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

// GR301000: a fake Modern UI screen whose grid has the markup of the stock qp-grid template (static, no
// Aurelia): the qp-grid element with the id of the grid, div.grid-top-bar, div.grid-header > div.grid-header-wrap >
// table.grid-header-table > thead > tr[role=rowheader] with th.row-selector and one th.col-header per shown column, the
// field name in its key; div.grid-content > div.grid-content-wrap > table.grid-content-table > tbody with a buffer row
// (no data-index) and the data rows tr[data-index] (0-based), each a td.row-selector and one td[role=gridcell] per shown
// column in the order of the header, the text in span.cell-content > span.text. No cell has a data-field.
//
// The grid RgLines (grid-RgLines) has 3 data rows. The wrapper lists its columns in another order than the header:
// - InventoryID, Description, Qty, Notes: header keys equal to the field names.
// - UOM: header key "uom" (the case differs).
// - LotSerialNbr: in the wrapper only; no header, no cell (a column the grid does not show).
// Header order: row selector, Description, InventoryID, uom, Qty, Notes.
// Row 2 is the active row in edit mode: its Description cell (td#grid-RgLines_Description_cell) holds an open inline
// editor (qp-inline-field with a text input).
// Two grids sit inside RgLines, each with its own header (keys Qty, Description, LotSerialNbr, InventoryID, in other
// places) and 4 data rows (data-index 0..3): RgFilters in the top bar, ahead of the header of RgLines, and RgSplits in
// the Notes cell of row 1. Neither is in the wrapper.
//
// Sizes (for shots): every column has its width in the colgroup (table-layout fixed, no padding, no border), every cell
// of RgLines is CellHeight high; the grids inside it are cut to a box lower than that.
//
// The page is at /screen/GR301000, its wrapper at /ui/wrappers/GR301000.
internal static class GridScreen
{
    public const string Id = "GR301000";
    public const string PagePath = "/screen/" + Id;
    public const string WrapperPath = "/ui/wrappers/" + Id;
    public const string GridId = "grid-RgLines";

    public const int Rows = 3;
    public const int NestedRows = 4;
    public const int RowSelectorWidth = 24;
    public const int CellHeight = 32;

    // The shown columns of RgLines in the order of the header: key, width, and the text of rows 1 to 3 (null: no text).
    private static readonly (string Key, int Width, string?[] Cells)[] _columns =
    [
        ("Description", 180, ["Widget, blue", "Gadget, red", "Cable, 2 m"]),
        ("InventoryID", 130, ["AACOMPUT01", "AALEGO500", "CABLE02"]),
        ("uom", 70, ["EA", "BOX", "M"]),
        ("Qty", 90, ["2.00", "12.00", "40.00"]),
        ("Notes", 210, [null, null, null]),
    ];

    // The columns of RgLines in the wrapper: field name and display name.
    private static readonly (string Field, string Display)[] _wrapperColumns =
    [
        ("InventoryID", "Inventory ID"),
        ("Description", "Description"),
        ("LotSerialNbr", "Lot/Serial Nbr."),
        ("UOM", "UOM"),
        ("Qty", "Quantity"),
        ("Notes", "Notes"),
    ];

    // The columns of the grids inside RgLines: the same keys as RgLines in other places, and the column RgLines hides.
    private static readonly string[] _nestedKeys = ["Qty", "LotSerialNbr", "Description", "InventoryID"];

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

    private static string BuildWrapper()
    {
        object[] containers =
        [
            new
            {
                id = GridId,
                name = "RgLines_" + GridId,
                graphView = "RgLines",
                controlType = "QP-GRID",
                isCollection = true,
                fields = _wrapperColumns.Select(c => new
                {
                    id = GridId + "_" + c.Field + "_editor",
                    fieldName = c.Field,
                    viewName = "RgLines",
                    displayName = c.Display,
                }).ToArray(),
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

    private static string BuildPage()
    {
        string height = CellHeight.ToString(CultureInfo.InvariantCulture);
        StringBuilder sb = new();
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>").Append(Id)
            .Append(" - fake Modern UI screen with a real-shaped grid</title><style>[hidden]{display:none !important}")
            .Append("body{margin:0;padding:8px}qp-grid{display:block}")
            .Append("table.grid-header-table,table.grid-content-table{table-layout:fixed;border-collapse:collapse;border-spacing:0}")
            .Append("th,td{padding:0;border:0;overflow:hidden;white-space:nowrap;text-align:left;vertical-align:top}")
            .Append('#').Append(GridId).Append(">.grid-content>.grid-content-wrap>table>tbody>tr>td{height:").Append(height).Append("px}")
            .Append(".nested-box{height:20px;overflow:hidden}")
            .Append("</style></head><body data-screen=\"").Append(Id).Append("\">\n");

        int total = RowSelectorWidth + _columns.Sum(c => c.Width);
        sb.Append(CultureInfo.InvariantCulture, $"<qp-grid id=\"{GridId}\" wg-container=\"RgLines_{GridId}\" class=\"grid\">");

        // The top bar, with a grid of its own ahead of the header of RgLines.
        sb.Append("<div class=\"grid-top-bar\"><div class=\"filter-bar-cont\"><div class=\"nested-box\">");
        AppendNested(sb, "RgFilters", "filter");
        sb.Append("</div></div></div>");

        string colgroup = ColGroup(RowSelectorWidth, _columns.Select(c => c.Width));
        sb.Append("<div class=\"grid-header\"><div class=\"grid-header-wrap\">")
            .Append(CultureInfo.InvariantCulture, $"<table class=\"grid-header-table\" style=\"width:{total}px\">")
            .Append(colgroup)
            .Append("<thead><tr role=\"rowheader\"><th class=\"row-selector\" role=\"columnheader\"></th>");
        foreach ((string key, _, _) in _columns)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<th class=\"col-header\" key=\"{key}\" role=\"columnheader\">")
                .Append("<div class=\"grid-header-text\">").Append(LabData.Html(key)).Append("</div></th>");
        }

        sb.Append("</tr></thead></table></div></div>");

        sb.Append("<div class=\"grid-content\"><div class=\"grid-content-wrap\" tabindex=\"0\">")
            .Append(CultureInfo.InvariantCulture, $"<table class=\"grid-content-table\" role=\"grid\" style=\"width:{total}px\">")
            .Append(colgroup)
            .Append("<tbody><tr class=\"buffer-row\" style=\"height:0\"></tr>");
        for (int r = 1; r <= Rows; r++)
        {
            AppendRow(sb, r);
        }

        sb.Append("<tr class=\"buffer-row\" style=\"height:0\"></tr></tbody></table></div></div>");
        sb.Append("</qp-grid>\n</body></html>");
        return sb.ToString();
    }

    private static string ColGroup(int selector, IEnumerable<int> widths)
    {
        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"<colgroup><col class=\"row-selector-col\" style=\"width:{selector}px\">");
        foreach (int width in widths)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<col style=\"width:{width}px\">");
        }

        return sb.Append("</colgroup>").ToString();
    }

    // A data row of RgLines: row 2 is the active row with the open editor of Description (its input carries an error), row 1
    // holds RgSplits in Notes, row 3 has a warning on Description.
    private static void AppendRow(StringBuilder sb, int row)
    {
        bool active = row is 2;
        string css = row % 2 is 0 ? "alt-row" : string.Empty;
        sb.Append(CultureInfo.InvariantCulture, $"<tr data-index=\"{row - 1}\" class=\"{css}\" role=\"row\">")
            .Append("<td class=\"row-selector\" role=\"gridcell\">&nbsp;</td>");
        foreach ((string key, _, string?[] cells) in _columns)
        {
            string id = active ? $" id=\"{GridId}_{key}_cell\"" : string.Empty;
            // The cell of Description in row 3 carries a warning.
            string warning = row is 3 && key is "Description" ? " title=\"Description is a duplicate\"" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<td{id} class=\"\" role=\"gridcell\"{warning}>");
            if (active && key is "Description")
            {
                sb.Append(CultureInfo.InvariantCulture, $"<qp-inline-field class=\"inline-editor\" control-id=\"{GridId}_{key}_editor\">")
                    .Append("<input type=\"text\" aria-invalid=\"true\" title=\"Description is too long\" value=\"").Append(LabData.Html(cells[row - 1] ?? string.Empty)).Append("\">")
                    .Append("</qp-inline-field>");
            }
            else if (row is 1 && key is "Notes")
            {
                sb.Append("<div class=\"nested-box\">");
                AppendNested(sb, "RgSplits", "split");
                sb.Append("</div>");
            }
            else
            {
                sb.Append("<span class=\"cell-content\">");
                if (cells[row - 1] is { } text)
                {
                    sb.Append("<span class=\"text ellipsis\">").Append(LabData.Html(text)).Append("</span>");
                }

                sb.Append("</span>");
            }

            sb.Append("</td>");
        }

        sb.Append("</tr>");
    }

    // A grid inside RgLines: its own header with the keys of RgLines in other places, its own content table with
    // NestedRows data rows; its cells read "<word> <key> <row>".
    private static void AppendNested(StringBuilder sb, string view, string word)
    {
        string id = "grid-" + view;
        sb.Append(CultureInfo.InvariantCulture, $"<qp-grid id=\"{id}\" wg-container=\"{view}_{id}\" class=\"grid\">")
            .Append("<div class=\"grid-header\"><div class=\"grid-header-wrap\"><table class=\"grid-header-table\"><thead><tr role=\"rowheader\">");
        foreach (string key in _nestedKeys)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<th class=\"col-header\" key=\"{key}\" role=\"columnheader\">{key}</th>");
        }

        sb.Append("</tr></thead></table></div></div>")
            .Append("<div class=\"grid-content\"><div class=\"grid-content-wrap\"><table class=\"grid-content-table\" role=\"grid\"><tbody>");
        for (int r = 0; r < NestedRows; r++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr data-index=\"{r}\" role=\"row\">");
            foreach (string key in _nestedKeys)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<td role=\"gridcell\"><span class=\"cell-content\"><span class=\"text\">{word} {key} {r + 1}</span></span></td>");
            }

            sb.Append("</tr>");
        }

        sb.Append("</tbody></table></div></div></qp-grid>");
    }
}
