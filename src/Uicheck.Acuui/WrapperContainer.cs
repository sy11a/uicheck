namespace Uicheck.Acuui;

/// <summary>
/// A container of the wrapper of a screen: a form or a grid of a view.
/// </summary>
/// <param name="Id">The id of the element of the container.</param>
/// <param name="GraphView">The name of the view of the container.</param>
/// <param name="ControlType">The kind of the control.</param>
/// <param name="IsCollection">Tells whether the container is a grid.</param>
/// <param name="Fields">The fields of the container.</param>
internal sealed record WrapperContainer(
    string? Id,
    string? GraphView,
    string? ControlType,
    bool IsCollection,
    IReadOnlyList<WrapperField> Fields);
