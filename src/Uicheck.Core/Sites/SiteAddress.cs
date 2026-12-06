using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The address of a site: the part of its URL that may reach an answer.
/// The rest of a URL may carry tokens, and it never leaves the process.
/// </summary>
internal static class SiteAddress
{
    /// <summary>
    /// The origin of a URL: the scheme, the host and the port.
    /// </summary>
    /// <param name="uri">The URL of the site.</param>
    /// <returns>The origin of the URL.</returns>
    internal static string Origin(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        // The credentials of a URL are tokens: the origin never holds them.
        return SiteOrigin.Of(uri);
    }

    /// <summary>
    /// The URL as it may reach an answer: the scheme, the host, the port and the path.
    /// The query, the fragment and the userinfo never reach an answer.
    /// </summary>
    /// <param name="uri">The URL of the site.</param>
    /// <returns>The shown part of the URL.</returns>
    internal static string Shown(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        // The origin holds the scheme, the host and the port, and it never holds the
        // userinfo.
        return Origin(uri) + uri.AbsolutePath;
    }

    /// <summary>
    /// Tells whether a URL is the URL a document was loaded with minus its query: the same
    /// scheme, userinfo, host, port and path, and no query, while the loaded URL has a query.
    /// The fragments of both URLs are not compared: a page that removes its own query in place
    /// gives such a URL whether it keeps, changes, adds or drops its fragment, and so does a
    /// page that changes its fragment after it removed its query.
    /// </summary>
    /// <param name="loaded">The URL the document was loaded with.</param>
    /// <param name="url">The URL the page has now.</param>
    /// <returns>True when the URL is the loaded one with its query dropped.</returns>
    internal static bool QueryDropped(Uri loaded, Uri url)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(url);

        if (!loaded.IsAbsoluteUri
            || !url.IsAbsoluteUri
            || string.IsNullOrEmpty(loaded.Query)
            || !string.IsNullOrEmpty(url.Query))
        {
            return false;
        }

        const UriComponents Place = UriComponents.Scheme
            | UriComponents.UserInfo
            | UriComponents.Host
            | UriComponents.Port
            | UriComponents.Path;
        return string.Equals(
            loaded.GetComponents(Place, UriFormat.UriEscaped),
            url.GetComponents(Place, UriFormat.UriEscaped),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The URL a page is reopened on after it changed its URL within its document: when the
    /// change only dropped the query of the loaded URL (<see cref="QueryDropped"/>), the loaded
    /// URL up to its query with the fragment the page has now, so a page that routes by its
    /// fragment comes back on its current view with the query it was loaded with; any other
    /// change gives the URL the page has now.
    /// </summary>
    /// <param name="loaded">The URL the document was loaded with.</param>
    /// <param name="url">The URL the page has now.</param>
    /// <returns>The URL a reopen of the page goes to.</returns>
    internal static Uri QueryKept(Uri loaded, Uri url)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(url);

        if (!QueryDropped(loaded, url))
        {
            return url;
        }

        // Both parts are escaped already: the fragment of the page follows the query of the
        // loaded URL as it is. A URL that cannot be made of them keeps the loaded URL, which
        // still holds its query.
        return Uri.TryCreate(loaded.GetLeftPart(UriPartial.Query) + url.Fragment, UriKind.Absolute, out Uri? kept)
            ? kept
            : loaded;
    }

    /// <summary>
    /// The answer of a site that is not there: the name of the host, and nothing else.
    /// </summary>
    /// <param name="uri">The URL of the site.</param>
    /// <returns>The answer of the caller.</returns>
    internal static Answer Unavailable(Uri uri) =>
        new("site unavailable: " + Origin(uri), ExitCode.Unavailable);

    /// <summary>
    /// The answer of a site whose page did not come in time: the name of the host, and
    /// nothing else. A slow site may answer the next try.
    /// </summary>
    /// <param name="uri">The URL of the site.</param>
    /// <returns>The answer of the caller.</returns>
    internal static Answer TimedOut(Uri uri) =>
        new("site timeout: " + Origin(uri), ExitCode.Timeout);
}
