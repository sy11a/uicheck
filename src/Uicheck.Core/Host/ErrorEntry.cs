namespace Uicheck.Core.Host;

/// <summary>
/// One error of the page: an error of the console or an error of the page itself
/// (decision 0002 B7).
/// </summary>
/// <param name="Kind">The kind of the error: <c>console</c> or <c>page</c>.</param>
/// <param name="Text">The text of the error, as the browser saw it.</param>
public sealed record ErrorEntry(string Kind, string Text);
