namespace Uicheck.Acuui;

/// <summary>
/// The rows of a grid as the page shows them.
/// </summary>
/// <param name="State">ok, pending (no data row and no empty message yet), loading, hidden or missing.</param>
/// <param name="Rows">The number of the data rows.</param>
/// <param name="Counter">The record counter of the grid when it shows one: text of the page.</param>
/// <param name="Tab">The closed tab that holds a hidden grid.</param>
internal sealed record GridState(string State, int Rows, string? Counter, ClosedTab? Tab);
