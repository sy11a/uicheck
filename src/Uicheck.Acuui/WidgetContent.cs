namespace Uicheck.Acuui;

/// <summary>
/// What a widget of a dashboard holds, as the layer reads it without knowing its type.
/// </summary>
internal enum WidgetContent
{
    /// <summary>
    /// No caption, no visible text and no table-like structure: an empty slot. It is never matched.
    /// </summary>
    Empty,

    /// <summary>
    /// Text and no table-like structure: a tile, a chart, a header.
    /// </summary>
    Text,

    /// <summary>
    /// A table-like structure: a stock grid, an HTML table or an ARIA grid or table.
    /// </summary>
    Rows,
}
