using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The page of the shots lab (FixtureServer.ShotsPath).
internal static class ShotsLab
{
    private const string Page =
        "<!doctype html><html><head><title>shots lab</title>" +
        "<style>html,body{margin:0;padding:0}body{position:relative;width:800px;height:700px;font:14px sans-serif}" +
        "#panel{position:absolute;left:100px;top:100px;width:300px;height:200px;box-sizing:border-box;border:1px solid #888;background:#eef}" +
        "#inner{position:absolute;left:10px;top:10px;width:80px;height:30px;margin:0;padding:0}" +
        "#empty{position:absolute;left:150px;top:100px;width:0;height:0}" +
        "#corner{position:absolute;left:0;top:0;width:20px;height:20px;background:#a33}" +
        "#outside{position:absolute;left:500px;top:400px;width:60px;height:20px;background:#3a3}" +
        "</style></head><body>" +
        "<div id=\"corner\"></div>" +
        "<div id=\"panel\" aria-label=\"Panel\"><button id=\"inner\" type=\"button\">Inner</button><div id=\"empty\"></div></div>" +
        "<div id=\"outside\"></div>" +
        "<p id=\"hidden\" style=\"display:none\">Hidden one</p>" +
        "</body></html>";

    // The page of the lab, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Path.Value is not FixtureServer.ShotsPath)
        {
            return false;
        }

        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await response.WriteAsync(Page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
