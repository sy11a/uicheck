using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uicheck.Fixture;

internal sealed record ScreenDef(string Id, string View, string GridId, ScreenField[] Fields, ScreenField[] Columns)
{
    public string FormId => "fs" + View;

    public string GridContainerId => "grid-" + GridId;

    public static string ActionId => "save";

    public string FieldId(ScreenField field) => $"ed{View}-{field.Name}";

    public string ColumnId(ScreenField column) => $"{GridContainerId}_{column.Name}_editor";

    public string WrapperJson()
    {
        object form = new
        {
            id = FormId,
            name = $"{View}_{FormId}",
            graphView = View,
            controlType = "QP-FIELDSET",
            isCollection = false,
            fields = Fields.Select(f => new
            {
                id = FieldId(f),
                fieldName = f.Name,
                viewName = View,
                displayName = f.DisplayName,
                controlType = f.ControlType,
                dataType = f.DataType,
                containerPath = new[] { FormId },
                supportLocalizationPanel = false,
                hasOptions = false,
            }).ToArray(),
            actions = Array.Empty<object>(),
        };
        object grid = new
        {
            id = GridContainerId,
            name = $"{GridId}_{GridContainerId}",
            graphView = GridId,
            controlType = "QP-GRID",
            isCollection = true,
            containerPath = Array.Empty<string>(),
            fields = Columns.Select(c => new
            {
                id = ColumnId(c),
                fieldName = c.Name,
                viewName = GridId,
                displayName = c.DisplayName,
                controlType = c.ControlType,
                dataType = c.DataType,
                supportLocalizationPanel = false,
            }).ToArray(),
            actions = Array.Empty<object>(),
        };
        object save = new
        {
            id = ActionId,
            actionName = "Save",
            displayName = "Save",
            controlType = "QP-BUTTON",
            dialogResult = "None",
            mergeWithScreenActions = false,
            isSystemControlAction = false,
            nonScreenAction = false,
        };
        return JsonSerializer.Serialize(new
        {
            containers = new[] { form, grid },
            fields = Array.Empty<object>(),
            actions = new[] { save },
            wrapperType = "screen",
        });
    }

    public string PageHtml(string build)
    {
        return Resource("screen.html")
            .Replace("<!--FIELDS-->", FieldsHtml(), StringComparison.Ordinal)
            .Replace("<!--HEADERS-->", HeadersHtml(), StringComparison.Ordinal)
            .Replace("<!--ROWS-->", RowsHtml(), StringComparison.Ordinal)
            .Replace("__SCREEN_ID__", Id, StringComparison.Ordinal)
            .Replace("__FORM_ID__", FormId, StringComparison.Ordinal)
            .Replace("__GRID_ID__", GridContainerId, StringComparison.Ordinal)
            .Replace("__ACTION_ID__", ActionId, StringComparison.Ordinal)
            .Replace("__HASH__", LabData.ScreenHash(Id, build), StringComparison.Ordinal);
    }

    // The labelled inputs of the form, one div per field.
    public string FieldsHtml()
    {
        StringBuilder fields = new();
        foreach (ScreenField f in Fields)
        {
            string id = Html(FieldId(f));
            string input = IsLabelOnly(f)
                ? $"<div><label>{Html(f.DisplayName)} <input type=\"text\" value=\"{Html(f.Value)}\"></label></div>\n"
                : $"<div><label for=\"{id}\">{Html(f.DisplayName)}</label><input id=\"{id}\" type=\"text\" value=\"{Html(f.Value)}\"></div>\n";
            fields.Append(input);
        }

        return fields.ToString();
    }

    // The header cells of the grid.
    public string HeadersHtml()
    {
        StringBuilder headers = new();
        foreach (ScreenField c in Columns)
        {
            headers.Append("<th>").Append(Html(c.DisplayName)).Append("</th>");
        }

        return headers.ToString();
    }

    // The 25 rows of the grid.
    public string RowsHtml()
    {
        StringBuilder rows = new();
        for (int r = 1; r <= 25; r++)
        {
            rows.Append("<tr>");
            foreach (ScreenField c in Columns)
            {
                rows.Append(CultureInfo.InvariantCulture,
                    $"<td data-field=\"{Html(ColumnId(c))}\">{Html(CellValue(c, r))}</td>");
            }

            rows.Append("</tr>\n");
        }

        return rows.ToString();
    }

    public string SavePayload()
    {
        SplitMix64 rnd = new((ulong)(Id.Sum(ch => ch) + 7));
        List<Dictionary<string, object>> rows = [];
        for (int r = 1; r <= 300; r++)
        {
            Dictionary<string, object> row = new(StringComparer.Ordinal) { ["row"] = r };
            foreach (ScreenField c in Columns)
            {
                row[c.Name] = CellValue(c, r) + (c.DataType is "String" ? " / " + rnd.NextInt(100000, 999999).ToString(CultureInfo.InvariantCulture) : string.Empty);
            }

            row["memo"] = "Line " + r.ToString(CultureInfo.InvariantCulture);
            rows.Add(row);
        }

        return JsonSerializer.Serialize(new { status = "Saved", screen = Id, rows });
    }

    // A field the page shows with its input nested in the label and no id: the wrapper still lists its id
    // (the label-fallback tests).
    private bool IsLabelOnly(ScreenField field) =>
        (Id is "AR301000" && field.Name is "DocDesc") || (Id is "UT100000" && field.Name is "Memo");

    private static string CellValue(ScreenField column, int row)
    {
        return column.DataType switch
        {
            "Decimal" => (row * 12.5).ToString("0.00", CultureInfo.InvariantCulture),
            _ => string.Create(CultureInfo.InvariantCulture, $"{column.Name}-{row:000}"),
        };
    }

    private static string Html(string value) => LabData.Html(value);

    private static string Resource(string name) => LabData.Resource(name);
}
