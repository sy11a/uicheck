using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The pages of the calls lab (FixtureServer.CallsPath) and its ping.
internal static class CallsLab
{
    private static readonly string _callsPage =
        "<!doctype html><html><head><title>calls lab</title></head><body><h1>calls lab</h1>" +
        "<p id=\"who\">calls</p><p id=\"done\">no</p><p id=\"late-done\">no</p>" +
        "<button id=\"stall\" type=\"button\">Stall</button>" +
        "<button id=\"read\" type=\"button\">Read</button>" +
        "<button id=\"unread\" type=\"button\">Unread</button>" +
        "<button id=\"unread4\" type=\"button\">Unread four</button>" +
        "<button id=\"late\" type=\"button\">Late</button>" +
        "<button id=\"appear\" type=\"button\">Appear</button>" +
        "<script>(function(){var kept=[];" +
        "function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "function ask(n){fetch('" + FixtureServer.CallsPingPath + "?n='+n).then(function(r){kept.push(r);});}" +
        "on('stall',function(){setTimeout(function(){var t=Date.now();while(Date.now()-t<" +
        FixtureServer.CallsStall.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + "){}},300);});" +
        "on('read',function(){fetch('" + FixtureServer.CallsPingPath + "?n=read').then(function(r){return r.text();})" +
        ".then(function(){document.getElementById('done').textContent='yes';});});" +
        "on('unread',function(){ask('unread');});" +
        "on('unread4',function(){for(var i=1;i<=4;i++){ask('u'+i);}});" +
        "on('late',function(){fetch('" + FixtureServer.CallsLatePath + "?n=late').then(function(r){return r.text();})" +
        ".then(function(){document.getElementById('late-done').textContent='yes';});});" +
        "on('appear',function(){setTimeout(function(){var p=document.createElement('p');p.id='late-el';p.textContent='late';" +
        "document.body.appendChild(p);var t=Date.now();while(Date.now()-t<" +
        FixtureServer.CallsAppearStall.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + "){}}," +
        FixtureServer.CallsAppearAfter.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + ");});" +
        "})();</script></body></html>";

    // The page of the lab and its ping, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        switch (context.Request.Path.Value)
        {
            case FixtureServer.CallsPath:
                {
                    await Respond(context, "text/html; charset=utf-8").WriteAsync(_callsPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.CallsPingPath:
                {
                    string body = "{\"pong\":\"" + Name(context.Request.Query["n"].ToString()) + "\"}";
                    context.Response.ContentLength = Encoding.UTF8.GetByteCount(body);
                    await Respond(context, "application/json").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.CallsLatePath:
                {
                    await LateAsync(context).ConfigureAwait(false);
                    return true;
                }

            default:
                {
                    return false;
                }
        }
    }

    // The head of the answer at once, its body CallsLateBody later; nothing more once the browser went away.
    private static async Task LateAsync(HttpContext context)
    {
        string body = "{\"pong\":\"" + Name(context.Request.Query["n"].ToString()) + "\"}";
        context.Response.ContentLength = Encoding.UTF8.GetByteCount(body);
        HttpResponse response = Respond(context, "application/json");
        try
        {
            await response.StartAsync(context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            await Task.Delay(FixtureServer.CallsLateBody, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            await response.WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The browser went away before the body.
            context.Abort();
        }
    }

    // A name of the query of the lab: letters and digits, at most 16; "x" otherwise.
    private static string Name(string value)
    {
        bool plain = value.Length is > 0 and <= 16 && value.All(character => char.IsAsciiLetterOrDigit(character));
        return plain ? value.ToLowerInvariant() : "x";
    }

    // The head of an answer that is never cached: status 200 and the type.
    private static HttpResponse Respond(HttpContext context, string contentType)
    {
        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = contentType;
        response.Headers.CacheControl = "no-store";
        return response;
    }
}
