using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The query drop lab: a page that removes its own query in place as soon as it loads, the way some sites hide the
// arguments they were opened with.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The path of the page that removes its own query in place (history.replaceState to its path) as it loads. It shows
    /// "with query" in #served when it was requested with a query and "bare" otherwise, followed by the fragment it was
    /// loaded with, if any ("with query #x"); #bare is a link to its bare path, #other a link to OtherQueryDropPath,
    /// #hash a link to the fragment #x of the page. RequestLog holds the query each request came with.
    /// </summary>
    public const string QueryDropPath = "/__dropquery";

    /// <summary>
    /// A page like the one at QueryDropPath that removes its own query in place for its path with the fragment #top
    /// (history.replaceState to its path and #top) as it loads; #served and #hash as there.
    /// </summary>
    public const string QueryDropFragmentPath = "/__dropquery/fragment";

    /// <summary>
    /// A plain page next to the query drop page: #served shows "other".
    /// </summary>
    public const string OtherQueryDropPath = "/__dropquery/other";

    // #served is written by the page itself from the URL it was loaded with, before the query is removed.
    private const string QueryDropPage =
        "<!doctype html><html><head><title>query drop lab</title></head><body><h1>query drop lab</h1>" +
        "<p id=\"served\"></p>" +
        "<a id=\"bare\" href=\"" + QueryDropPath + "\">Bare</a> " +
        "<a id=\"other\" href=\"" + OtherQueryDropPath + "\">Other</a> " +
        "<a id=\"hash\" href=\"#x\">Hash</a>" +
        "<script>document.getElementById('served').textContent=(location.search?'with query':'bare')+" +
        "(location.hash?' '+location.hash:'');" +
        "if(location.search){history.replaceState(null,'',location.pathname);}</script>" +
        "</body></html>";

    // The page at QueryDropPath, but the URL it leaves has the fragment #top.
    private const string QueryDropFragmentPage =
        "<!doctype html><html><head><title>query drop fragment</title></head><body><h1>query drop fragment</h1>" +
        "<p id=\"served\"></p>" +
        "<a id=\"hash\" href=\"#x\">Hash</a>" +
        "<script>document.getElementById('served').textContent=(location.search?'with query':'bare')+" +
        "(location.hash?' '+location.hash:'');" +
        "if(location.search){history.replaceState(null,'',location.pathname+'#top');}</script>" +
        "</body></html>";

    private const string OtherQueryDropPage =
        "<!doctype html><html><head><title>query drop other</title></head><body><h1>query drop other</h1>" +
        "<p id=\"served\">other</p></body></html>";

    // The pages of the query drop lab, and true; false for any other request.
    private static async Task<bool> HandleQueryDropAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        string? page = context.Request.Path.Value switch
        {
            QueryDropPath => QueryDropPage,
            OtherQueryDropPath => OtherQueryDropPage,
            QueryDropFragmentPath => QueryDropFragmentPage,
            _ => null,
        };
        if (page is null)
        {
            return false;
        }

        await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
