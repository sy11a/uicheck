namespace Uicheck.Acuui;

/// <summary>
/// An action of the wrapper of a screen.
/// </summary>
/// <param name="Id">The id of the element of the action.</param>
/// <param name="DisplayName">The label of the action.</param>
internal sealed record WrapperAction(string? Id, string? DisplayName);
