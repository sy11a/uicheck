namespace Uicheck.Core;

/// <summary>
/// An element of the page whose name holds the text of a find but that the page does not
/// show: the layer of the site names it, and the tab that holds it, so that the agent opens
/// the right tab in one step instead of guessing (issue #125). The page is never changed to
/// find it.
/// </summary>
/// <param name="Name">The name of the element: text of the page.</param>
/// <param name="Tab">The caption of the closed tab that holds the element: text of the page;
/// null when no closed tab holds it.</param>
/// <param name="Act">The address of the layer that opens the tab with <c>act</c>: a word of
/// letters, digits, <c>_</c>, <c>-</c>, <c>.</c> and <c>@</c> the layer resolves itself; null
/// when the layer has no address that opens it (its header is not shown).</param>
public sealed record HiddenMatch(string Name, string? Tab, string? Act);
