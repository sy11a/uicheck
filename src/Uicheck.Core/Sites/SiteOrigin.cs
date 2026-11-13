using System.Globalization;

namespace Uicheck.Core.Sites;

/// <summary>
/// The origin of a URL: the scheme, the host in its ASCII form and the port (decision 0002
/// B4). Every origin check of the core and of the layers goes through it: the userinfo and
/// the Unicode form of a host never make two URLs of one site differ.
/// </summary>
public static class SiteOrigin
{
    /// <summary>
    /// Tells whether two absolute URLs are on the same origin: both http or https with a
    /// host, the same scheme, the same host in its ASCII form, compared ordinal in lower
    /// case, and the same port.
    /// </summary>
    /// <param name="left">The one URL.</param>
    /// <param name="right">The other URL.</param>
    /// <returns>True when both URLs are on the same origin.</returns>
    public static bool Same(Uri left, Uri right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return IsWeb(left)
            && IsWeb(right)
            && string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Host(left), Host(right), StringComparison.Ordinal)
            && left.Port == right.Port;
    }

    /// <summary>
    /// The origin of an absolute URL as text: the scheme, the host in its ASCII form and
    /// the port when it is not the default of the scheme. The userinfo never is in it.
    /// </summary>
    /// <param name="uri">The URL.</param>
    /// <returns>The origin of the URL.</returns>
    public static string Of(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string host = Host(uri);
        if (uri.HostNameType is UriHostNameType.IPv6 && !host.StartsWith('['))
        {
            host = "[" + host + "]";
        }

        string origin = uri.Scheme.ToLowerInvariant() + "://" + host;
        return uri.IsDefaultPort ? origin : origin + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
    }

    // Tells whether the URL is an absolute http or https URL with a host.
    private static bool IsWeb(Uri uri)
    {
        return uri.IsAbsoluteUri
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && uri.IdnHost.Length > 0;
    }

    // The host of a URL in its ASCII form, in lower case.
    private static string Host(Uri uri) => uri.IdnHost.ToLowerInvariant();
}
