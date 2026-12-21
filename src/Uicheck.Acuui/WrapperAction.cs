namespace Uicheck.Acuui;

/// <summary>
/// An action of the wrapper of a screen.
/// </summary>
/// <param name="Id">The id of the element of the action.</param>
/// <param name="ActionName">The name of the action: the command of its toolbar button (<c>data-cmd</c>).</param>
/// <param name="DisplayName">The label of the action.</param>
/// <param name="ParentActionName">The id of the action whose menu holds this one; null for an action of its own.</param>
internal sealed record WrapperAction(string? Id, string? ActionName, string? DisplayName, string? ParentActionName = null);
