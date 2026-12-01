namespace Uicheck.Acuui;

/// <summary>
/// The dashboard a page shows.
/// </summary>
/// <param name="Guid">The GUID of the dashboard.</param>
/// <param name="Screen">Its screen id; null when neither the open nor the site map gave one.</param>
/// <param name="Title">Its title from the site map, cut as the map cuts it; null when none.</param>
internal sealed record DashboardIdentity(Guid Guid, string? Screen, string? Title);
