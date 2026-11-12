using Uicheck.Core.Output;

namespace Uicheck.Core.Sites;

/// <summary>
/// The address of a site: the part of its URL that may reach an answer (decision 0002
/// B4). The rest of a URL may carry tokens, and it never leaves the process.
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

        // The left part of the authority holds the brackets of an IPv6 host and the
        // port when it is not the default of the scheme.
        string authority = uri.GetLeftPart(UriPartial.Authority);
        int credentials = authority.LastIndexOf('@');
        if (credentials >= 0)
        {
            // The credentials of a URL are tokens: they never leave the process.
            authority = authority[(credentials + 1)..];
        }

        return authority;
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
    /// The answer of a site that is not there: the name of the host, and nothing else.
    /// </summary>
    /// <param name="uri">The URL of the site.</param>
    /// <returns>The answer of the caller.</returns>
    internal static Answer Unavailable(Uri uri) =>
        new("site unavailable: " + Origin(uri), ExitCode.Unavailable);
}
