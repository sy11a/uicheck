namespace Uicheck.Core;

/// <summary>
/// An element the page shows whose label the page does not tie to it: the element has no
/// accessible name that holds the text of a find, but the layer of the site knows its label
/// and names it by an address of its own (issue #143). The page is never changed to find it.
/// </summary>
/// <param name="Label">The label of the element as the layer knows it: text of the page or of
/// the site, untrusted.</param>
/// <param name="Address">The address of the layer that names the element: a word of letters,
/// digits, <c>_</c>, <c>-</c>, <c>.</c> and <c>@</c> the layer resolves itself; a match whose
/// address is anything else is dropped.</param>
public sealed record LabeledMatch(string Label, string Address);
