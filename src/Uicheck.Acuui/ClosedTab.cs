namespace Uicheck.Acuui;

/// <summary>
/// A closed tab of the screen.
/// </summary>
/// <param name="Id">The id of the tab; null when it is not safe.</param>
/// <param name="Caption">The caption of the tab: text of the page.</param>
/// <param name="HeaderShown">Tells whether the header of the tab is shown.</param>
internal sealed record ClosedTab(string? Id, string Caption, bool HeaderShown);
