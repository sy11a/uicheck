using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

/// <summary>
/// The GETs the layer makes itself, through the context of a page: the options that follow no
/// redirect and bound the wait, and the body of an answer read only from a success on the
/// origin of the site, within a bound.
/// </summary>
internal static class SiteFetch
{
    // The wait of a GET of the layer.
    private const float FetchTimeoutMilliseconds = 10_000;

    // The options of a GET of the layer: no redirect is followed, and the wait is bounded. The
    // bound on the body is checked against Content-Length, which is the size on the wire, so the
    // layer asks for no compression (Accept-Encoding: identity).
    public static APIRequestContextOptions Options(bool noCache)
    {
        Dictionary<string, string> headers = new(StringComparer.Ordinal)
        {
            ["Accept-Encoding"] = "identity",
        };
        if (noCache)
        {
            headers["Cache-Control"] = "no-cache";
        }

        return new APIRequestContextOptions
        {
            MaxRedirects = 0,
            Timeout = FetchTimeoutMilliseconds,
            Headers = headers,
        };
    }

    // The body of a 2xx response from the origin of the site, or null: another origin, a
    // body above the limit, or an answer that is not a success.
    public static async Task<string?> BodyAsync(IAPIResponse response, Uri origin, int maxBytes)
    {
        byte[]? body = await BytesAsync(response, origin, maxBytes).ConfigureAwait(false);
        return body is null ? null : Encoding.UTF8.GetString(body);
    }

    // The bytes of the body of a 2xx response from the origin of the site, or null: another
    // origin, a body above the limit, or an answer that is not a success.
    public static async Task<byte[]?> BytesAsync(IAPIResponse response, Uri origin, int maxBytes)
    {
        if (!response.Ok
            || !Uri.TryCreate(response.Url, UriKind.Absolute, out Uri? url)
            || !SiteOrigin.Same(url, origin))
        {
            return null;
        }

        if (response.Headers.TryGetValue("content-length", out string? length)
            && (!long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out long declared)
                || declared > maxBytes))
        {
            return null;
        }

        byte[] body = await response.BodyAsync().ConfigureAwait(false);
        return body.Length > maxBytes ? null : body;
    }
}
