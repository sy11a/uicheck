namespace Uicheck.Acuui;

/// <summary>
/// A hidden element of the screen.
/// </summary>
/// <param name="Name">The text of the element: text of the page.</param>
/// <param name="Tab">The closed tab that holds it; null when no closed tab does.</param>
internal sealed record HiddenElement(string Name, ClosedTab? Tab);
