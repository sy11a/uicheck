namespace Uicheck.Core.Sites;

/// <summary>
/// The build of a site: how its version is told in the page, where the server keeps it
/// and which bundle of the page carries it (decision 0002 B7).
/// </summary>
public sealed record SiteBuild
{
    /// <summary>
    /// The marker of the build in the page: a JS expression (<c>js:</c>) or the name of a
    /// meta tag (<c>meta:</c>). Null when the page does not tell the build.
    /// </summary>
    public string? Page { get; init; }

    /// <summary>
    /// The URL of the build on the server: it stays on the origin of the site. Null when
    /// the server does not tell the build.
    /// </summary>
    public Uri? Server { get; init; }

    /// <summary>
    /// The dotted path of the build in the JSON of the server. Null when the build is
    /// not in the JSON of the server.
    /// </summary>
    public string? ServerJson { get; init; }

    /// <summary>
    /// The glob of the bundle of the site on the path of the URL. Null when the site has
    /// no bundle to name.
    /// </summary>
    public string? Bundle { get; init; }
}
