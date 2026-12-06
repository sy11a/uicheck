using System.Net;
using System.Text;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The tabs lab: the page whose links and buttons open, close and replace tabs, its pages of a new tab, and its ping.
public sealed class TabsPageTests : IAsyncLifetime
{
    private FixtureServer _server = null!;
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        // Straight to the loopback server: a system proxy (Windows) must not stand in between.
        _handler = new SocketsHttpHandler { UseProxy = false };
        _http = new HttpClient(_handler, disposeHandler: false) { BaseAddress = _server.BaseAddress };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        _handler.Dispose();
        await _server.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    [Fact]
    public void Paths_AreTheTabsLabAndItsPages()
    {
        Assert.Equal("/__tabs", FixtureServer.TabsPath);
        Assert.Equal("/__tabs/child", FixtureServer.TabsChildPath);
        Assert.Equal("/__tabs/closes", FixtureServer.TabsClosesPath);
        Assert.Equal("/__tabs/hang", FixtureServer.TabsHangPath);
        Assert.Equal("/__tabs/noisy", FixtureServer.TabsNoisyPath);
        Assert.Equal("/__tabs/redirect", FixtureServer.TabsRedirectPath);
        Assert.Equal("/__tabs/brief", FixtureServer.TabsBriefPath);
        Assert.Equal("/__tabs/ping", FixtureServer.TabsPingPath);
        Assert.Equal("/__tabs/slowclose", FixtureServer.TabsSlowClosePath);
        Assert.Equal("/__tabs/worker", FixtureServer.TabsWorkerPath);
        Assert.Equal("/__tabs/worker.js", FixtureServer.TabsWorkerScriptPath);
    }

    [Theory]
    [InlineData(FixtureServer.TabsPath)]
    [InlineData(FixtureServer.TabsChildPath)]
    [InlineData(FixtureServer.TabsClosesPath)]
    [InlineData(FixtureServer.TabsNoisyPath)]
    [InlineData(FixtureServer.TabsRedirectPath)]
    [InlineData(FixtureServer.TabsBriefPath)]
    [InlineData(FixtureServer.TabsSlowClosePath)]
    [InlineData(FixtureServer.TabsWorkerPath)]
    public async Task Pages_AreServedUncachedAsHtmlAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    // Each element the tab tests use.
    [Theory]
    [InlineData("<p id=\"who\">main</p><p id=\"count\">0</p><p id=\"churned\">no</p>")]
    [InlineData("<a id=\"link-blank\" href=\"/__tabs/child?n=blank\" target=\"_blank\">Blank link</a>")]
    [InlineData("<a id=\"link-noopener\" href=\"/__tabs/child?n=noopener\" target=\"_blank\" rel=\"noopener\">Noopener link</a>")]
    [InlineData("<button id=\"bump\" type=\"button\">Bump</button>")]
    [InlineData("<button id=\"open\" type=\"button\">Open</button>")]
    [InlineData("<button id=\"named\" type=\"button\">Named</button>")]
    [InlineData("<button id=\"empty\" type=\"button\">Empty</button>")]
    [InlineData("<button id=\"self-closing\" type=\"button\">Self closing</button>")]
    [InlineData("<button id=\"close-me\" type=\"button\">Close me</button>")]
    [InlineData("<button id=\"hang\" type=\"button\">Hang</button>")]
    [InlineData("<button id=\"replace\" type=\"button\">Replace</button>")]
    [InlineData("<button id=\"ten\" type=\"button\">Ten</button>")]
    [InlineData("<button id=\"noisy\" type=\"button\">Noisy</button>")]
    [InlineData("<button id=\"ping\" type=\"button\">Ping</button>")]
    [InlineData("<button id=\"churn\" type=\"button\">Churn</button>")]
    [InlineData("<button id=\"slow\" type=\"button\">Slow</button>")]
    public async Task Page_HoldsTheElementsOfTheLabAsync(string element)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.TabsPath), Ct);

        Assert.Contains(element, html, StringComparison.Ordinal);
    }

    // What each button does.
    [Theory]
    [InlineData("on('open',function(){window.open('/__tabs/child?n=open');});")]
    [InlineData("on('named',function(){window.open('/__tabs/child?n=named','lab-popup');});")]
    [InlineData("on('empty',function(){window.open('');});")]
    [InlineData("on('self-closing',function(){window.open('/__tabs/closes');});")]
    [InlineData("on('close-me',function(){window.close();});")]
    [InlineData("on('hang',function(){window.open('/__tabs/hang');});")]
    [InlineData("on('replace',function(){location.replace('/__tabs/child?n=replaced');});")]
    [InlineData("on('ten',function(){for(var i=0;i<10;i++){window.open('/__tabs/child?n=p'+i);}});")]
    [InlineData("on('noisy',function(){window.open('/__tabs/noisy');});")]
    [InlineData("on('ping',function(){fetch('/__tabs/ping?from=main').then(function(r){return r.text();});});")]
    [InlineData("on('slow',function(){window.open('/__tabs/slowclose');});")]
    [InlineData("if(n>=24){clearInterval(t);setTimeout(sweep,250);return;}")]
    [InlineData("var w=window.open('/__tabs/brief?n=c'+n);if(w){ws.push(w);}if(n%2===0&&w){setTimeout(function(){w.close();},200);}},150);")]
    [InlineData("function sweep(){var open=0;for(var i=0;i<ws.length;i++){if(!ws[i].closed){open++;ws[i].close();}}")]
    [InlineData("if(open===0){document.getElementById('churned').textContent='done';return;}setTimeout(sweep,250);}});")]
    public async Task Page_HoldsTheScriptsOfTheLabAsync(string script)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.TabsPath), Ct);

        Assert.Contains(script, html, StringComparison.Ordinal);
    }

    // A page of a new tab shows its name: letters and digits, at most 16, in lower case; anything else is "x".
    [Theory]
    [InlineData("?n=open", "child open")]
    [InlineData("?n=P9", "child p9")]
    [InlineData("", "child x")]
    [InlineData("?n=%3Cscript%3E", "child x")]
    [InlineData("?n=abcdefghijklmnopq", "child x")]
    public async Task Child_ShowsItsNameAsync(string query, string who)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.TabsChildPath + query), Ct);

        Assert.Contains("<p id=\"who\">" + who + "</p>", html, StringComparison.Ordinal);
        Assert.Contains("<button id=\"close-me\" type=\"button\" onclick=\"window.close()\">Close me</button>", html, StringComparison.Ordinal);
        Assert.Contains("onclick=\"fetch('/__tabs/ping?from=child').then(function(r){return r.text();})\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FixtureServer.TabsClosesPath, "window.addEventListener('load',function(){window.close();});")]
    [InlineData(FixtureServer.TabsNoisyPath, "console.error('noisy popup error');")]
    [InlineData(FixtureServer.TabsNoisyPath, "fetch('/__tabs/ping?from=noisy').then(function(r){return r.text();}).then(function(){console.error('noisy popup late error');document.getElementById('pinged').textContent='yes';});")]
    [InlineData(FixtureServer.TabsRedirectPath, "<script>location.replace('/__tabs/child?n=replaced');</script>")]
    [InlineData(FixtureServer.TabsBriefPath + "?n=c3", "<p id=\"who\">brief c3</p>")]
    [InlineData(FixtureServer.TabsBriefPath, "setTimeout(function(){window.close();},300);")]
    [InlineData(FixtureServer.TabsSlowClosePath, "<button id=\"go\" type=\"button\" onclick=\"fetch('/__hold').catch(function(){});setTimeout(function(){window.close();},1500);\">Go</button>")]
    public async Task Popups_HoldTheirScriptsAsync(string path, string script)
    {
        string html = await _http.GetStringAsync(Rel(path), Ct);

        Assert.Contains(script, html, StringComparison.Ordinal);
        Assert.Equal(("noisy popup error", "noisy popup late error"), (FixtureServer.TabsNoisyError, FixtureServer.TabsNoisyLateError));
    }

    [Theory]
    [InlineData("?from=main", "{\"pong\":\"main\"}")]
    [InlineData("?from=noisy", "{\"pong\":\"noisy\"}")]
    [InlineData("?from=a%22b", "{\"pong\":\"x\"}")]
    [InlineData("", "{\"pong\":\"x\"}")]
    public async Task Ping_AnswersItsSenderAsJsonAsync(string query, string body)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(FixtureServer.TabsPingPath + query), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(body, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(body.Length, response.Content.Headers.ContentLength);
    }

    // The hanging popup: the headers and the start of its document come at once, the end does not come while the
    // client waits; the client that goes away ends it.
    [Fact]
    public async Task Hang_SendsTheStartOfItsDocumentAndHoldsTheRestAsync()
    {
        using HttpResponseMessage response = await _http
            .GetAsync(Rel(FixtureServer.TabsHangPath), HttpCompletionOption.ResponseHeadersRead, Ct)
            .WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, Ct);
        await using Stream body = await response.Content.ReadAsStreamAsync(Ct);
        StringBuilder text = new();
        byte[] buffer = new byte[4096];
        while (!text.ToString().EndsWith("<p id=\"who\">hang</p>", StringComparison.Ordinal))
        {
            int read = await body.ReadAsync(buffer, Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, Ct);
            Assert.True(read > 0, text.ToString());
            _ = text.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        // Nothing more comes while the client waits.
        Task<int> rest = body.ReadAsync(buffer, Ct).AsTask();
        Task done = await Task.WhenAny(rest, Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, Ct));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("<!doctype html>", text.ToString(), StringComparison.Ordinal);
        Assert.NotSame(rest, done);
    }

    // The worker page starts its worker, and the script of the worker asks the ping and tells the page.
    [Fact]
    public async Task Worker_ThePageStartsTheWorker_TheScriptAsksThePingAsync()
    {
        string page = await _http.GetStringAsync(Rel(FixtureServer.TabsWorkerPath), Ct);
        using HttpResponseMessage script = await _http.GetAsync(Rel(FixtureServer.TabsWorkerScriptPath), Ct);

        Assert.Contains("var w=new Worker('/__tabs/worker.js');w.onmessage=function(){document.getElementById('worked').textContent='yes';};", page, StringComparison.Ordinal);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType!.MediaType);
        Assert.Equal(
            "fetch('/__tabs/ping?from=worker').then(function(r){return r.text();}).then(function(){postMessage('done');});",
            await script.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Post_IsNotServedByTheLabAsync()
    {
        using StringContent content = new("{}");
        using HttpResponseMessage response = await _http.PostAsync(Rel(FixtureServer.TabsPath), content, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Paths_TheProbeAndTheFloodPages()
    {
        Assert.Equal("/__tabs/probe", FixtureServer.TabsProbePath);
        Assert.Equal("/__tabs/probepopup", FixtureServer.TabsProbePopupPath);
        Assert.Equal("/__tabs/probeseen", FixtureServer.TabsProbeSeenPath);
        Assert.Equal("/__tabs/probeloaded", FixtureServer.TabsProbeLoadedPath);
        Assert.Equal("/__tabs/flood", FixtureServer.TabsFloodPath);
        Assert.Equal((5010, 1003, 2), (FixtureServer.TabsFloodRequests, FixtureServer.TabsFloodConsoleErrors, FixtureServer.TabsFloodPageErrors));
    }

    [Theory]
    [InlineData(FixtureServer.TabsProbePath)]
    [InlineData(FixtureServer.TabsProbePopupPath + "?n=plain&r=1")]
    [InlineData(FixtureServer.TabsFloodPath)]
    public async Task ProbeAndFlood_AreServedUncachedAsHtmlAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    // The probe page opens its three popups at once with its run, the noopener one with the feature, asks which of its
    // run said their document loaded until all four did, and shows #signed-in only then; it has no #signed-in of its own.
    [Theory]
    [InlineData("var run=String(Date.now())+String(Math.floor(Math.random()*1000000));")]
    [InlineData("window.open('/__tabs/probepopup?n=plain&r='+run);")]
    [InlineData("window.open('/__tabs/probepopup?n=noopener&r='+run,'_blank','noopener');")]
    [InlineData("window.open('/__tabs/probepopup?n=parent&r='+run);")]
    [InlineData("fetch('/__tabs/probeseen?r='+run)")]
    [InlineData("if(t==='grand noopener parent plain'){show();}else{setTimeout(poll,50);}")]
    [InlineData("d.id='signed-in';")]
    [InlineData("<p id=\"seen\"></p>")]
    public async Task Probe_OpensItsPopupsAndSignsInOnceAllWereServedAsync(string script)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.TabsProbePath), Ct);

        Assert.Contains(script, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<div id=\"signed-in\">", html, StringComparison.Ordinal);
    }

    // A popup of the probe shows its name and tells the fixture its document loaded; the parent opens the grand popup of
    // its own run first.
    [Theory]
    [InlineData("?n=plain&r=12", "<p id=\"who\">probe plain</p><script>window.addEventListener('load',function(){fetch('/__tabs/probeloaded?n=plain&r=12');});</script></body>")]
    [InlineData("?n=noopener&r=12", "<p id=\"who\">probe noopener</p><script>window.addEventListener('load',function(){fetch('/__tabs/probeloaded?n=noopener&r=12');});</script></body>")]
    [InlineData("?n=parent&r=12", "<p id=\"who\">probe parent</p><script>window.open('/__tabs/probepopup?n=grand&r=12');window.addEventListener('load',function(){fetch('/__tabs/probeloaded?n=parent&r=12');});</script></body>")]
    [InlineData("?n=parent&r=1x", "<script>window.open('/__tabs/probepopup?n=grand&r=0');")]
    [InlineData("?n=%3Cb%3E", "<p id=\"who\">probe x</p><script>window.addEventListener('load',function(){fetch('/__tabs/probeloaded?n=x&r=0');});</script></body>")]
    public async Task ProbePopup_ShowsItsNameAsync(string query, string html)
    {
        string page = await _http.GetStringAsync(Rel(FixtureServer.TabsProbePopupPath + query), Ct);

        Assert.Contains(html, page, StringComparison.Ordinal);
    }

    // The fixture says which popups of a run told it their document loaded: sorted, each once, the popups of other runs
    // left out; a popup that was only served is not among them.
    [Fact]
    public async Task ProbeSeen_NamesThePopupsOfTheRunThatLoadedAsync()
    {
        string run = "9" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "07";
        string before = await _http.GetStringAsync(Rel(FixtureServer.TabsProbeSeenPath + "?r=" + run), Ct);
        _ = await _http.GetStringAsync(Rel(FixtureServer.TabsProbePopupPath + "?n=noopener&r=" + run), Ct);
        List<string> said = [];
        foreach (string query in new[] { "?n=plain&r=" + run, "?n=parent&r=" + run, "?n=plain&r=" + run, "?n=grand&r=" + run + "1" })
        {
            using HttpResponseMessage loaded = await _http.GetAsync(Rel(FixtureServer.TabsProbeLoadedPath + query), Ct);
            said.Add(loaded.Content.Headers.ContentType!.MediaType + " " + await loaded.Content.ReadAsStringAsync(Ct));
        }

        using HttpResponseMessage seen = await _http.GetAsync(Rel(FixtureServer.TabsProbeSeenPath + "?r=" + run), Ct);

        Assert.Equal(string.Empty, before);
        Assert.All(said, answer => Assert.Equal("text/plain ok", answer));
        Assert.Equal("text/plain", seen.Content.Headers.ContentType!.MediaType);
        Assert.True(seen.Headers.CacheControl!.NoStore);
        Assert.Equal("parent plain", await seen.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("<p id=\"flooded\">no</p><p id=\"errored\">no</p>")]
    [InlineData("<button id=\"requests\" type=\"button\">Requests</button><button id=\"errors\" type=\"button\">Errors</button>")]
    [InlineData("on('requests',function(){var total=5010,started=0,done=0;")]
    [InlineData("fetch('/__tabs/ping?from=flood')")]
    [InlineData("if(done===total){document.getElementById('flooded').textContent='done';}else{next();}")]
    [InlineData("for(var i=0;i<16;i++){next();}")]
    [InlineData("on('errors',function(){for(var i=0;i<1003;i++){console.error('flood error '+i);}")]
    [InlineData("for(var j=1;j<=2;j++){(function(k){setTimeout(function(){throw new Error('flood page error '+k);},0);})(j);}")]
    [InlineData("setTimeout(function(){document.getElementById('errored').textContent='done';},0);")]
    public async Task Flood_HoldsItsElementsAndScriptsAsync(string script)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.TabsFloodPath), Ct);

        Assert.Contains(script, html, StringComparison.Ordinal);
    }
}
