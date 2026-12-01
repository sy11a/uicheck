namespace Uicheck.Acuui;

/// <summary>
/// What the site map holds for a screen id.
/// </summary>
internal enum SiteMapKind
{
    /// <summary>
    /// The map does not list the id.
    /// </summary>
    Absent,

    /// <summary>
    /// The id is a screen that is not a dashboard.
    /// </summary>
    Screen,

    /// <summary>
    /// The id is one dashboard.
    /// </summary>
    Dashboard,

    /// <summary>
    /// A node of the id names the page of the dashboards but fails the trust rules.
    /// </summary>
    Refused,

    /// <summary>
    /// The id is listed with more than one dashboard GUID.
    /// </summary>
    Duplicate,
}
