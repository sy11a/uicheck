using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The pages of the tabs lab (FixtureServer.TabsPath and the paths below it) and its ping.
internal static class TabsLab
{
    // The popups of each run of a probe page that said their document loaded, by the run (a number the page draws): the
    // page asks for them.
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> _probeRuns = new(StringComparer.Ordinal);

    private const string TabsPage =
        "<!doctype html><html><head><title>tabs lab</title></head><body><h1>tabs lab</h1>" +
        "<p id=\"who\">main</p><p id=\"count\">0</p><p id=\"churned\">no</p>" +
        "<button id=\"bump\" type=\"button\">Bump</button>" +
        "<a id=\"link-blank\" href=\"" + FixtureServer.TabsChildPath + "?n=blank\" target=\"_blank\">Blank link</a>" +
        "<a id=\"link-noopener\" href=\"" + FixtureServer.TabsChildPath + "?n=noopener\" target=\"_blank\" rel=\"noopener\">Noopener link</a>" +
        "<button id=\"open\" type=\"button\">Open</button>" +
        "<button id=\"named\" type=\"button\">Named</button>" +
        "<button id=\"empty\" type=\"button\">Empty</button>" +
        "<button id=\"self-closing\" type=\"button\">Self closing</button>" +
        "<button id=\"close-me\" type=\"button\">Close me</button>" +
        "<button id=\"hang\" type=\"button\">Hang</button>" +
        "<button id=\"replace\" type=\"button\">Replace</button>" +
        "<button id=\"ten\" type=\"button\">Ten</button>" +
        "<button id=\"noisy\" type=\"button\">Noisy</button>" +
        "<button id=\"ping\" type=\"button\">Ping</button>" +
        "<button id=\"slow\" type=\"button\">Slow</button>" +
        "<button id=\"churn\" type=\"button\">Churn</button>" +
        "<script>(function(){var count=0;" +
        "function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "on('bump',function(){count++;document.getElementById('count').textContent=String(count);});" +
        "on('open',function(){window.open('" + FixtureServer.TabsChildPath + "?n=open');});" +
        "on('named',function(){window.open('" + FixtureServer.TabsChildPath + "?n=named','lab-popup');});" +
        "on('empty',function(){window.open('');});" +
        "on('self-closing',function(){window.open('" + FixtureServer.TabsClosesPath + "');});" +
        "on('close-me',function(){window.close();});" +
        "on('hang',function(){window.open('" + FixtureServer.TabsHangPath + "');});" +
        "on('replace',function(){location.replace('" + FixtureServer.TabsChildPath + "?n=replaced');});" +
        "on('ten',function(){for(var i=0;i<10;i++){window.open('" + FixtureServer.TabsChildPath + "?n=p'+i);}});" +
        "on('noisy',function(){window.open('" + FixtureServer.TabsNoisyPath + "');});" +
        "on('ping',function(){fetch('" + FixtureServer.TabsPingPath + "?from=main').then(function(r){return r.text();});});" +
        "on('slow',function(){window.open('" + FixtureServer.TabsSlowClosePath + "');});" +
        // The churn: a popup every 150 ms, every other one closed by this page 200 ms after it opened it, the rest closing
        // themselves. After the last one the page sweeps every 250 ms: it closes any popup that is still open (one whose
        // own close was lost) and says "done" only once every popup reports closed.
        "on('churn',function(){var n=0;var ws=[];var t=setInterval(function(){if(n>=24){clearInterval(t);" +
        "setTimeout(sweep,250);return;}n++;" +
        "var w=window.open('" + FixtureServer.TabsBriefPath + "?n=c'+n);if(w){ws.push(w);}" +
        "if(n%2===0&&w){setTimeout(function(){w.close();},200);}},150);" +
        "function sweep(){var open=0;for(var i=0;i<ws.length;i++){if(!ws[i].closed){open++;ws[i].close();}}" +
        "if(open===0){document.getElementById('churned').textContent='done';return;}setTimeout(sweep,250);}});" +
        "})();</script></body></html>";

    private const string TabsClosesPage =
        "<!doctype html><html><head><title>tabs closes</title></head><body><p id=\"who\">closes</p>" +
        "<script>window.addEventListener('load',function(){window.close();});</script></body></html>";

    private const string TabsHangStart =
        "<!doctype html><html><head><title>tabs hang</title></head><body><p id=\"who\">hang</p>";

    private const string TabsNoisyPage =
        "<!doctype html><html><head><title>tabs noisy</title></head><body><p id=\"who\">noisy</p><p id=\"pinged\">no</p>" +
        "<script>console.error('" + FixtureServer.TabsNoisyError + "');" +
        "fetch('" + FixtureServer.TabsPingPath + "?from=noisy').then(function(r){return r.text();}).then(function(){" +
        "console.error('" + FixtureServer.TabsNoisyLateError + "');document.getElementById('pinged').textContent='yes';});</script>" +
        "</body></html>";

    private const string TabsSlowClosePage =
        "<!doctype html><html><head><title>tabs slowclose</title></head><body><p id=\"who\">slowclose</p>" +
        "<button id=\"go\" type=\"button\" onclick=\"fetch('/__hold').catch(function(){});" +
        "setTimeout(function(){window.close();},1500);\">Go</button></body></html>";

    private const string TabsWorkerPage =
        "<!doctype html><html><head><title>tabs worker</title></head><body><p id=\"who\">worker</p><p id=\"worked\">no</p>" +
        "<script>var w=new Worker('" + FixtureServer.TabsWorkerScriptPath + "');" +
        "w.onmessage=function(){document.getElementById('worked').textContent='yes';};</script></body></html>";

    private const string TabsWorkerScript =
        "fetch('" + FixtureServer.TabsPingPath + "?from=worker').then(function(r){return r.text();}).then(function(){postMessage('done');});";

    private const string TabsRedirectPage =
        "<!doctype html><html><head><title>tabs redirect</title></head><body><p id=\"who\">redirect</p>" +
        "<script>location.replace('" + FixtureServer.TabsChildPath + "?n=replaced');</script></body></html>";

    private const string TabsProbePage =
        "<!doctype html><html><head><title>tabs probe</title></head><body><h1>tabs probe</h1><p id=\"who\">probe</p><p id=\"seen\"></p>" +
        "<script>(function(){var run=String(Date.now())+String(Math.floor(Math.random()*1000000));" +
        "function show(){var d=document.createElement('div');d.id='signed-in';d.textContent='signed in';document.body.appendChild(d);}" +
        "function poll(){fetch('" + FixtureServer.TabsProbeSeenPath + "?r='+run).then(function(r){return r.text();}).then(function(t){" +
        "document.getElementById('seen').textContent=t;" +
        "if(t==='grand noopener parent plain'){show();}else{setTimeout(poll,50);}});}" +
        "window.open('" + FixtureServer.TabsProbePopupPath + "?n=plain&r='+run);" +
        "window.open('" + FixtureServer.TabsProbePopupPath + "?n=noopener&r='+run,'_blank','noopener');" +
        "window.open('" + FixtureServer.TabsProbePopupPath + "?n=parent&r='+run);" +
        "poll();})();</script></body></html>";

    // The counts of the flood page, as the text of its script (FixtureServer.TabsFlood*).
    private const string FloodRequests = "5010";
    private const string FloodConsoleErrors = "1003";
    private const string FloodPageErrors = "2";

    private const string TabsFloodPage =
        "<!doctype html><html><head><title>tabs flood</title></head><body><p id=\"who\">flood</p>" +
        "<p id=\"flooded\">no</p><p id=\"errored\">no</p>" +
        "<button id=\"requests\" type=\"button\">Requests</button><button id=\"errors\" type=\"button\">Errors</button>" +
        "<script>(function(){function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "on('requests',function(){var total=" + FloodRequests + ",started=0,done=0;" +
        "function next(){if(started>=total){return;}started++;" +
        "fetch('" + FixtureServer.TabsPingPath + "?from=flood').then(function(r){return r.text();}).catch(function(){})" +
        ".then(function(){done++;if(done===total){document.getElementById('flooded').textContent='done';}else{next();}});}" +
        "for(var i=0;i<16;i++){next();}});" +
        "on('errors',function(){for(var i=0;i<" + FloodConsoleErrors + ";i++){console.error('flood error '+i);}" +
        "for(var j=1;j<=" + FloodPageErrors + ";j++){(function(k){setTimeout(function(){throw new Error('flood page error '+k);},0);})(j);}" +
        "setTimeout(function(){document.getElementById('errored').textContent='done';},0);});" +
        "})();</script></body></html>";

    // The tabs lab: its pages and its ping, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        if (await ProbeAsync(context).ConfigureAwait(false))
        {
            return true;
        }

        string name = TabsName(context.Request.Query["n"].ToString());
        string? page = context.Request.Path.Value switch
        {
            FixtureServer.TabsPath => TabsPage,
            FixtureServer.TabsChildPath => ChildPage(name),
            FixtureServer.TabsClosesPath => TabsClosesPage,
            FixtureServer.TabsNoisyPath => TabsNoisyPage,
            FixtureServer.TabsRedirectPath => TabsRedirectPage,
            FixtureServer.TabsSlowClosePath => TabsSlowClosePage,
            FixtureServer.TabsWorkerPath => TabsWorkerPage,
            FixtureServer.TabsBriefPath => BriefPage(name),
            FixtureServer.TabsProbePath => TabsProbePage,
            FixtureServer.TabsProbePopupPath => ProbePopupPage(name, ProbeRun(context.Request.Query["r"].ToString())),
            FixtureServer.TabsFloodPath => TabsFloodPage,
            _ => null,
        };
        if (page is not null)
        {
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        switch (context.Request.Path.Value)
        {
            case FixtureServer.TabsPingPath:
                {
                    string body = "{\"pong\":\"" + TabsName(context.Request.Query["from"].ToString()) + "\"}";
                    context.Response.ContentLength = Encoding.UTF8.GetByteCount(body);
                    await Respond(context, 200, "application/json", "no-store").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.TabsWorkerScriptPath:
                {
                    await Respond(context, 200, "text/javascript; charset=utf-8", "no-store").WriteAsync(TabsWorkerScript, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.TabsHangPath:
                {
                    await HangAsync(context).ConfigureAwait(false);
                    return true;
                }

            default:
                {
                    return false;
                }
        }
    }

    // The start of a document, then nothing for a minute at most, or until the browser goes away.
    private static async Task HangAsync(HttpContext context)
    {
        try
        {
            HttpResponse response = Respond(context, 200, "text/html; charset=utf-8", "no-store");
            await response.WriteAsync(TabsHangStart, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMinutes(1), TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The browser went away before the end.
        }

        context.Abort();
    }

    // The page of a new tab of the given name.
    private static string ChildPage(string name)
    {
        return "<!doctype html><html><head><title>tabs child</title></head><body><p id=\"who\">child " + name + "</p>" +
            "<button id=\"close-me\" type=\"button\" onclick=\"window.close()\">Close me</button>" +
            "<button id=\"ping\" type=\"button\" onclick=\"fetch('" + FixtureServer.TabsPingPath + "?from=child').then(function(r){return r.text();})\">Ping</button>" +
            "</body></html>";
    }

    // A popup of the churn: it closes itself 300 ms after it loaded.
    private static string BriefPage(string name)
    {
        return "<!doctype html><html><head><title>tabs brief</title></head><body><p id=\"who\">brief " + name + "</p>" +
            "<script>window.addEventListener('load',function(){setTimeout(function(){window.close();},300);});</script>" +
            "</body></html>";
    }

    // A popup of the probe page: once its document loaded it tells the fixture so, with its name and its run; the parent
    // opens the grand popup of the same run first.
    private static string ProbePopupPage(string name, string run)
    {
        string opens = name is "parent" ? "window.open('" + FixtureServer.TabsProbePopupPath + "?n=grand&r=" + run + "');" : string.Empty;
        return "<!doctype html><html><head><title>tabs probe popup</title></head><body><p id=\"who\">probe " + name + "</p><script>" + opens +
            "window.addEventListener('load',function(){fetch('" + FixtureServer.TabsProbeLoadedPath + "?n=" + name + "&r=" + run + "');});" +
            "</script></body></html>";
    }

    // The run of a probe page as its query names it: digits, at most 20; "0" otherwise.
    private static string ProbeRun(string value)
    {
        bool plain = value.Length is > 0 and <= 20 && value.All(character => char.IsAsciiDigit(character));
        return plain ? value : "0";
    }

    // Notes a popup of a probe run as loaded.
    private static void ProbeLoaded(string run, string name) =>
        _ = _probeRuns.GetOrAdd(run, _ => new ConcurrentDictionary<string, bool>(StringComparer.Ordinal)).TryAdd(name, value: true);

    // The word of a popup of a probe run that its document loaded (noted, answered "ok"), or the popups of a run that said
    // so (as plain text), and true; false for any other request.
    private static async Task<bool> ProbeAsync(HttpContext context)
    {
        string run = ProbeRun(context.Request.Query["r"].ToString());
        string answer;
        switch (context.Request.Path.Value)
        {
            case FixtureServer.TabsProbeLoadedPath:
                {
                    ProbeLoaded(run, TabsName(context.Request.Query["n"].ToString()));
                    answer = "ok";
                    break;
                }

            case FixtureServer.TabsProbeSeenPath:
                {
                    answer = ProbeSeen(run);
                    break;
                }

            default:
                {
                    return false;
                }
        }

        await Respond(context, 200, "text/plain; charset=utf-8", "no-store").WriteAsync(answer, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The names of the popups of a probe run that said their document loaded, sorted, each once, joined by spaces.
    private static string ProbeSeen(string run)
    {
        return _probeRuns.TryGetValue(run, out ConcurrentDictionary<string, bool>? names)
            ? string.Join(' ', names.Keys.Order(StringComparer.Ordinal))
            : string.Empty;
    }

    // A name of the query of the lab: letters and digits, at most 16; "x" otherwise.
    private static string TabsName(string value)
    {
        bool plain = value.Length is > 0 and <= 16 && value.All(character => char.IsAsciiLetterOrDigit(character));
        return plain ? value.ToLowerInvariant() : "x";
    }

    // The head of an answer: the status, the type and the cache header.
    private static HttpResponse Respond(HttpContext context, int status, string contentType, string cacheControl)
    {
        HttpResponse response = context.Response;
        response.StatusCode = status;
        response.ContentType = contentType;
        response.Headers.CacheControl = cacheControl;
        return response;
    }
}
