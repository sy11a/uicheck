namespace Uicheck.Acuui;

/// <summary>
/// The outcome of the parse of a text that is a widget address of the layer: the address, or
/// the reason it is refused. A text that is not one has no outcome.
/// </summary>
/// <param name="Address">The address; null when it is refused.</param>
/// <param name="Refusal">The reason of the refusal, a fixed text of the layer without the
/// address; null when the address is taken.</param>
internal sealed record WidgetParse(WidgetAddress? Address, string? Refusal);
