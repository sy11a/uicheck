using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The page of the reads lab (FixtureServer.ReadsPath).
internal static class ReadsLab
{
    private static readonly string _page =
        "<!doctype html><html><head><title>reads lab</title>" +
        "<style>body{font-size:16px;margin:8px}table{border-collapse:collapse}td{padding:0;border:0}tr{height:30px}</style>" +
        "</head><body><h1>reads lab</h1>" +
        "<table id=\"grid\"><tr id=\"row\"><td id=\"cell-inherit\">Inherited</td>" +
        "<td id=\"cell-styled\" style=\"font-size:14px\">Styled</td></tr></table>" +
        "<p id=\"hidden-el\" style=\"display:none\">Hidden one</p>" +
        "<ul><li class=\"m\">One</li><li class=\"m\">Two</li><li class=\"m\" style=\"display:none\">Three</li></ul>" +
        "<i class=\"k\" data-k=\"a@b\">Keyed</i>" +
        "<i class=\"t\" title='a\"@count'>Titled</i><i class=\"t\" title='a\"b'>Quoted</i>" +
        "<button id=\"at-btn\" type=\"button\">a@b</button>" +
        "<span data-testid=\"a@b\">AtB</span>" +
        "<span data-testid=\"a@count@b\">AtCountB</span>" +
        "<button id=\"appear\" type=\"button\">Appear</button>" +
        "<button id=\"slow\" type=\"button\">Slow</button>" +
        "<script>(function(){" +
        "function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "on('appear',function(){setTimeout(function(){var b=document.createElement('button');b.id='late-btn';" +
        "b.type='button';b.textContent='Latecomer';document.body.appendChild(b);}," +
        FixtureServer.ReadsAppearAfter.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + ");});" +
        "on('slow',function(){var t=Date.now();while(Date.now()-t<" +
        FixtureServer.ReadsSlow.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + "){}});" +
        "})();</script></body></html>";

    // The page of the lab, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Path.Value is not FixtureServer.ReadsPath)
        {
            return false;
        }

        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await response.WriteAsync(_page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
