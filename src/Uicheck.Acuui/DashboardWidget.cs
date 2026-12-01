namespace Uicheck.Acuui;

/// <summary>
/// A widget of a dashboard as the page shows it: its shell, read the same way for every widget.
/// Every text comes from the page and is untrusted: it reaches an answer only quoted.
/// </summary>
/// <param name="Id">The GUID of the widget as the page writes it in the id of its element; it
/// passed <see cref="WidgetAddress.IsGuidText"/>, so it may reach a selector.</param>
/// <param name="Guid">The GUID of the widget.</param>
/// <param name="Caption">The caption of the widget (the title of its caption element), at most
/// 256 characters; null when it has none.</param>
/// <param name="Shown">Whether the page shows the widget.</param>
/// <param name="Token">The type token of the widget, or <c>-</c> when it has none that passes the
/// rule of the tokens: data, never switched on.</param>
/// <param name="Content">What the widget holds.</param>
/// <param name="Text">The visible text of the widget without its caption, in its visible form,
/// cut to the bound of the read.</param>
internal sealed record DashboardWidget(
    string Id,
    Guid Guid,
    string? Caption,
    bool Shown,
    string Token,
    WidgetContent Content,
    string Text);
