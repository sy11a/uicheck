namespace Uicheck.Acuui.Tests;

// The wrappers response in the documented shape (research R1 section 2): containers with fields, actions,
// and keys the layer does not know.
internal static class WrapperSample
{
    public const string Json = """
        {
          "containers": [
            {
              "id": "fsOrder", "name": "Order_fsOrder", "graphView": "Order", "controlType": "QP-FIELDSET",
              "isCollection": false, "containerPath": [],
              "fields": [
                { "id": "edOrder-Description", "fieldName": "Description", "viewName": "Order",
                  "displayName": "Description", "controlType": "qp-text-editor", "hasOptions": false },
                { "id": "edOrder-Status", "fieldName": "Status", "viewName": "Order",
                  "displayName": "Status", "controlType": "qp-drop-down" },
                { "id": "x\" onload=\"", "fieldName": "Evil", "viewName": "Order", "displayName": "Evil" },
                { "id": "a b", "fieldName": "Spaced", "viewName": "Order", "displayName": "Spaced" },
                { "id": "#a, body", "fieldName": "Selector", "viewName": "Order", "displayName": "Selector" }
              ]
            },
            {
              "id": "grid-Details", "name": "Details_grid-Details", "graphView": "Details",
              "controlType": "QP-GRID", "isCollection": true,
              "fields": [
                { "id": "grid-Details_Quantity_editor", "fieldName": "Quantity", "viewName": "Details",
                  "displayName": "Quantity" },
                { "id": "grid-Details_Bad col", "fieldName": "Bad", "viewName": "Details", "displayName": "Bad" }
              ]
            },
            { "id": "bad id", "graphView": "Lines", "isCollection": true, "fields": [] }
          ],
          "fields": [],
          "actions": [
            { "id": "save", "actionName": "Save", "displayName": "Save", "dialogResult": "None" },
            { "id": "release", "displayName": "Release Order" },
            { "id": "x\" onload=\"", "displayName": "Hostile" }
          ],
          "wrapperType": "screen"
        }
        """;
}
