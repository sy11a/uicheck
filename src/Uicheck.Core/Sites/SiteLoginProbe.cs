namespace Uicheck.Core.Sites;

/// <summary>
/// The probe that tells whether the login of a site is alive: the page that shows the
/// menu of the user and the element of it that is there only for a user that is signed in
/// (decision 0002 B4).
/// </summary>
public sealed record SiteLoginProbe
{
    /// <summary>
    /// The URL of the probe: the page of the site that is looked at.
    /// </summary>
    public required Uri Url { get; init; }

    /// <summary>
    /// The selector of the element that tells that the login is alive.
    /// </summary>
    public required string Selector { get; init; }
}
