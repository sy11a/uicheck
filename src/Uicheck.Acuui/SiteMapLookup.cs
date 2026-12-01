namespace Uicheck.Acuui;

/// <summary>
/// The answer of a lookup of the site map.
/// </summary>
/// <param name="Kind">What the map holds for the id.</param>
/// <param name="Guid">The GUID of a dashboard; empty otherwise.</param>
/// <param name="Title">The title of a dashboard, cut to <see cref="SiteMap.MaxTitle"/>; null when it has none.</param>
/// <param name="Count">The number of the dashboard GUIDs of the id.</param>
internal readonly record struct SiteMapLookup(SiteMapKind Kind, Guid Guid, string? Title, int Count);
