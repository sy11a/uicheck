namespace Uicheck.Acuui;

/// <summary>
/// The widgets of a dashboard in the order of the page, at most the bound of the read, and the
/// number of the widget elements whose id holds no GUID, which were skipped.
/// </summary>
/// <param name="Widgets">The widgets.</param>
/// <param name="Skipped">The number of the widget elements skipped.</param>
internal sealed record DashboardWidgetList(IReadOnlyList<DashboardWidget> Widgets, int Skipped);
