namespace Uicheck.Core.Sites;

/// <summary>
/// A site: where it is, which layer reads it, which browser opens it, how one signs in
/// to it and how long its host stays up without a request.
/// </summary>
public sealed record SiteProfile
{
    /// <summary>
    /// The name of the site: the name of the directory of its state.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The base URL of the site: the address every other URL of the site belongs to.
    /// </summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>
    /// The layer of the site: the name of the layer that reads it. Null when the site has
    /// no layer. The layer must be one of the layers that are compiled into the program.
    /// </summary>
    public string? Layer { get; init; }

    /// <summary>
    /// The browser channel of the site: the browser of the system that opens it. Null
    /// when the bundled browser opens it.
    /// </summary>
    public string? Channel { get; init; }

    /// <summary>
    /// The URL of the login of the site: the page where the user signs in. Null when the
    /// base URL of the site is that page.
    /// </summary>
    public Uri? LoginUrl { get; init; }

    /// <summary>
    /// The probe that tells whether the login of the site is alive.
    /// </summary>
    public required SiteLoginProbe LoginProbe { get; init; }

    /// <summary>
    /// The idle timeout of the host of the site, in minutes. Null when the timeout of the
    /// command line is the timeout of the host.
    /// </summary>
    public int? IdleMinutes { get; init; }

    /// <summary>
    /// The build of the site: how its version is told. Null when the profile does not
    /// name a build.
    /// </summary>
    public SiteBuild? Build { get; init; }

    /// <summary>
    /// The directory where the tests of the site are parked: a rooted path without control
    /// characters. Null when the profile does not name one. The reader does not look
    /// whether it exists: the guard of the park does.
    /// </summary>
    public string? ParkDir { get; init; }

    /// <summary>
    /// Tells whether a plan run of the site files an ask for a step whose address missed.
    /// False when the profile does not say.
    /// </summary>
    public bool Ask { get; init; }

    /// <summary>
    /// Tells whether the screens of the site live inside a shell page: an open of one of them
    /// opens the shell page and the commands read the screen in its frame, unless the open
    /// itself asks for the screen alone. False when the profile does not say.
    /// </summary>
    public bool OpenShell { get; init; }
}
