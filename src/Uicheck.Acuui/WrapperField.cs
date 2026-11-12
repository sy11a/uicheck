namespace Uicheck.Acuui;

/// <summary>
/// A field of a container of the wrapper of a screen.
/// </summary>
/// <param name="Id">The id of the element of the field.</param>
/// <param name="FieldName">The name of the field.</param>
/// <param name="ViewName">The name of the view of the field.</param>
/// <param name="DisplayName">The label of the field.</param>
internal sealed record WrapperField(string? Id, string? FieldName, string? ViewName, string? DisplayName);
