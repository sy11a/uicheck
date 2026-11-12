namespace Uicheck.Acuui;

/// <summary>
/// The address of the layer as the agent typed it: a view, the row of a grid of it and a
/// field of it.
/// </summary>
/// <param name="View">The name of the view.</param>
/// <param name="Row">The row of the grid, from 1; null when the address names no row.</param>
/// <param name="Field">The name of the field; null for a bare word.</param>
internal sealed record LayerAddress(string View, int? Row, string? Field);
