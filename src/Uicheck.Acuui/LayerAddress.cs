namespace Uicheck.Acuui;

/// <summary>
/// The address of the layer as the agent typed it: a view, the row of a grid of it and a
/// field of it, with the read of the message of the field when the address asks for one.
/// </summary>
/// <param name="View">The name of the view.</param>
/// <param name="Row">The row of the grid, from 1; null when the address names no row.</param>
/// <param name="Field">The name of the field; null for a bare word.</param>
/// <param name="Message">True when the address asks for the message of the field
/// (<c>View.Field@message</c>): the warning or the error the field shows, read without a
/// hover.</param>
internal sealed record LayerAddress(string View, int? Row, string? Field, bool Message = false);
