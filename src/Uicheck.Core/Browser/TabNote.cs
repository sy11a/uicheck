namespace Uicheck.Core.Browser;

/// <summary>
/// What happened to the tabs since the last answer: a tab came, or a tab went (closed by the
/// site, crashed, closed over the cap, or closed because the layer could not follow it), or
/// tabs of a browser the session replaced are lost. The next answer says it once.
/// </summary>
/// <param name="Tab">The tab; null for the tabs lost with a replaced browser.</param>
/// <param name="Opened">True when the tab came, false when it went.</param>
/// <param name="Why">Why the tab went (<c>crashed</c>, <c>cap</c>, <c>unfollowed</c>); null when the site closed it.</param>
/// <param name="Lost">The number of the tabs lost with a replaced browser; 0 otherwise.</param>
internal sealed record TabNote(Tab? Tab, bool Opened, string? Why, int Lost = 0);
