using System.Globalization;
using System.Net;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The calls lab: the page whose main thread stops answering for a while after a click, and whose requests leave their
// answers unread; and its ping.
public sealed class CallsPageTests : IAsyncLifetime
{
    private FixtureServer _server = null!;
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        // Straight to the loopback server: a system proxy (Windows) must not stand in between.
        _handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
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
    public void Paths_AreTheCallsLabAndItsPing()
    {
        Assert.Equal("/__calls", FixtureServer.CallsPath);
        Assert.Equal("/__calls/ping", FixtureServer.CallsPingPath);
        Assert.Equal("/__calls/late", FixtureServer.CallsLatePath);
    }

    // The body of the late answer comes past the wait of one size (1 s) and well within the bound of a call (10 s); the
    // element of #appear comes while the page still answers, and the page stays busy past the wait of an element (5 s)
    // and the count after it (2 s).
    [Fact]
    public void Times_FitTheWaitsTheTestsMeet()
    {
        Assert.InRange(FixtureServer.CallsLateBody, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
        Assert.InRange(FixtureServer.CallsAppearAfter, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        Assert.InRange(FixtureServer.CallsAppearStall, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
    }

    // The stall is longer than the bound of a call into the page, 10 s, with room for a command to meet the bound first.
    [Fact]
    public void Stall_IsLongerThanTheBoundOfACallIntoThePage() =>
        Assert.InRange(FixtureServer.CallsStall, TimeSpan.FromSeconds(13), TimeSpan.FromSeconds(20));

    [Fact]
    public async Task Page_IsServedUncachedAsHtmlAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(FixtureServer.CallsPath), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    // The elements and scripts of the page the tests use.
    [Theory]
    [InlineData("<p id=\"who\">calls</p><p id=\"done\">no</p>")]
    [InlineData("<button id=\"stall\" type=\"button\">Stall</button><button id=\"read\" type=\"button\">Read</button>")]
    [InlineData("<button id=\"unread\" type=\"button\">Unread</button><button id=\"unread4\" type=\"button\">Unread four</button>")]
    [InlineData("function ask(n){fetch('/__calls/ping?n='+n).then(function(r){kept.push(r);});}")]
    [InlineData("on('stall',function(){setTimeout(function(){var t=Date.now();while(Date.now()-t<14000){}},300);});")]
    [InlineData("on('read',function(){fetch('/__calls/ping?n=read').then(function(r){return r.text();}).then(function(){document.getElementById('done').textContent='yes';});});")]
    [InlineData("on('unread',function(){ask('unread');});")]
    [InlineData("on('unread4',function(){for(var i=1;i<=4;i++){ask('u'+i);}});")]
    [InlineData("<p id=\"late-done\">no</p>")]
    [InlineData("<button id=\"late\" type=\"button\">Late</button><button id=\"appear\" type=\"button\">Appear</button>")]
    [InlineData("on('late',function(){fetch('/__calls/late?n=late').then(function(r){return r.text();}).then(function(){document.getElementById('late-done').textContent='yes';});});")]
    [InlineData("on('appear',function(){setTimeout(function(){var p=document.createElement('p');p.id='late-el';p.textContent='late';document.body.appendChild(p);var t=Date.now();while(Date.now()-t<12000){}},1500);});")]
    public async Task Page_HoldsWhatTheTestsUseAsync(string part)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.CallsPath), Ct);

        Assert.Contains(part, html, StringComparison.Ordinal);
    }

    // The ping answers its name as JSON, with its length, never cached: letters and digits, at most 16, in lower case;
    // anything else is "x".
    [Theory]
    [InlineData("read", "{\"pong\":\"read\"}")]
    [InlineData("U1", "{\"pong\":\"u1\"}")]
    [InlineData("", "{\"pong\":\"x\"}")]
    [InlineData("a%22b", "{\"pong\":\"x\"}")]
    [InlineData("abcdefghijklmnopq", "{\"pong\":\"x\"}")]
    public async Task Ping_AnswersItsNameAsJsonWithItsLengthAsync(string name, string body)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(FixtureServer.CallsPingPath + "?n=" + name), Ct);
        string text = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(body.Length, response.Content.Headers.ContentLength);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal(body, text);
    }

    // The late answer gives its head at once and its body, with its length, only after the wait of the lab. The server
    // gets the request only after the clock starts and waits CallsLateBody before the body, so a head read sooner than
    // CallsLateBody after the start came before the body was sent, however slowly a loaded machine runs.
    [Fact]
    public async Task Late_GivesItsHeadAtOnceAndItsBodyLaterAsync()
    {
        const string body = "{\"pong\":\"late\"}";
        long began = TimeProvider.System.GetTimestamp();

        using HttpResponseMessage response = await _http.GetAsync(
            Rel(FixtureServer.CallsLatePath + "?n=late"),
            HttpCompletionOption.ResponseHeadersRead,
            Ct);
        TimeSpan head = TimeProvider.System.GetElapsedTime(began);
        string text = await response.Content.ReadAsStringAsync(Ct);
        TimeSpan whole = TimeProvider.System.GetElapsedTime(began);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(body.Length, response.Content.Headers.ContentLength);
        Assert.Equal(body, text);
        Assert.True(head < FixtureServer.CallsLateBody, "the head came after " + head.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
        Assert.True(whole >= FixtureServer.CallsLateBody - TimeSpan.FromMilliseconds(100), "the body came after " + whole.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
    }
}
