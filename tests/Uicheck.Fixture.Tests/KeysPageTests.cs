using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The keyboard lab: the page the press command is tried on, and the page its form leads to.
public sealed partial class KeysPageTests : IAsyncLifetime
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

    [GeneratedRegex("<button id=\"hostile\" type=\"button\" aria-label=\"(?<label>[^\"]*)\">", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex HostileLabel { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    [Fact]
    public void Paths_AreTheKeyboardLabAndItsSentPage()
    {
        Assert.Equal("/__keys", FixtureServer.KeysPath);
        Assert.Equal("/__keys/sent", FixtureServer.KeysSentPath);
    }

    [Fact]
    public async Task Page_IsServedUncachedAsHtmlAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(FixtureServer.KeysPath), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal([FixtureServer.KeysPath], _server.RequestedPaths);
    }

    // Each element the press tests address, with what names it for the description of the focus.
    [Theory]
    [InlineData("<label for=\"name\">Customer name</label><input id=\"name\">")]
    [InlineData("<button id=\"go\" type=\"button\">Go</button>")]
    [InlineData("<div id=\"plain\" tabindex=\"0\">Plain target</div>")]
    [InlineData("<div id=\"grid\" role=\"grid\" aria-label=\"Order lines\" tabindex=\"0\">")]
    [InlineData("<div id=\"toolbar\" role=\"toolbar\" aria-label=\"Main toolbar\"><button id=\"save\" type=\"button\">Save</button></div>")]
    [InlineData("<input id=\"editor\" aria-label=\"Cell editor\"><span id=\"edit-state\">editing</span>")]
    [InlineData("<form id=\"search\" action=\"/__keys/sent\" method=\"get\"><input id=\"query\" name=\"q\" aria-label=\"Search text\">")]
    [InlineData("<button id=\"submit\" type=\"submit\">Search</button></form>")]
    [InlineData("<button id=\"twin-a\" type=\"button\">Twin left</button><button id=\"twin-b\" type=\"button\">Twin right</button>")]
    [InlineData("<p id=\"count\">0</p><p id=\"last\">none</p><p id=\"screen\">0 last=none</p><p id=\"saved\">0</p>")]
    public async Task Page_HoldsTheElementsOfTheLabAsync(string element)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.KeysPath), Ct);

        Assert.Contains(element, html, StringComparison.Ordinal);
    }

    // The listeners: the key log on the way down, the editor that stops its first Escape, the screen, the shortcut of
    // the toolbar that prevents the default, and the focus on the text field once loaded.
    [Theory]
    [InlineData("window.addEventListener('keydown',")]
    [InlineData("},true);")]
    [InlineData("if(e.key==='Escape'&&editing){editing=false;text('edit-state','done');e.stopPropagation();}")]
    [InlineData("document.addEventListener('keydown',function(e){screens++;")]
    [InlineData("e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey&&e.key==='s'")]
    [InlineData("e.preventDefault();saves++;")]
    [InlineData("document.getElementById('name').focus();")]
    [InlineData("var ms=e.key==='b'&&e.ctrlKey?30000:(e.key==='n'&&!e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey?12000:0);")]
    [InlineData("if(ms){var end=Date.now()+ms;while(Date.now()<end){}}")]
    public async Task Page_HoldsTheListenersOfTheLabAsync(string script)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.KeysPath), Ct);

        Assert.Contains(script, html, StringComparison.Ordinal);
    }

    // The elements below the logs, for the focus a press with an address needs, and their scripts: the calm field's
    // listener runs after the key log and before the keys that hang the page, the two shadow roots, the field whose
    // focus holds the page, the block whose focus throws and the element of a foreign namespace.
    [Theory]
    [InlineData("<div id=\"inert\">Inert block</div>")]
    [InlineData("<div id=\"notes\" contenteditable=\"true\" aria-label=\"Notes\"></div>")]
    [InlineData("<a id=\"link\" href=\"#linked\">Key link</a>")]
    [InlineData("<div id=\"box\"><button id=\"inbox\" type=\"button\">In box</button></div>")]
    [InlineData("<div id=\"shadow-host\"></div><div id=\"delegate\"></div>")]
    [InlineData("<input id=\"gone\" aria-label=\"Gone field\" style=\"display:none\">")]
    [InlineData("<input id=\"calm\" aria-label=\"Calm field\"><p id=\"calm-log\">none</p>")]
    [InlineData("target='+t);},true);window.addEventListener('keydown',function(e){if(e.target&&e.target.id==='calm'){")]
    [InlineData("text('calm-log','key='+e.key+' repeat='+flag(e.repeat));e.stopImmediatePropagation();}},true);window.addEventListener('keydown',function(e){var ms=")]
    [InlineData("attachShadow({mode:'open'}).innerHTML='<input id=\"inner\" aria-label=\"Inner field\">';")]
    [InlineData("<input id=\"slowfocus\" aria-label=\"Slow focus field\"><div id=\"throwy\" tabindex=\"0\">Throwing focus</div><div id=\"aliens\"></div>")]
    [InlineData("document.getElementById('slowfocus').addEventListener('focus',function(){var end=Date.now()+12000;while(Date.now()<end){}});")]
    [InlineData("document.getElementById('throwy').focus=function(){throw new Error('focus refused');};")]
    [InlineData("var alien=document.createElementNS('urn:uicheck:alien','thing');alien.id='alien';alien.textContent='Alien';document.getElementById('aliens').appendChild(alien);")]
    [InlineData("attachShadow({mode:'open',delegatesFocus:true}).innerHTML='<input id=\"delegated\" aria-label=\"Delegated field\">';")]
    public async Task Page_HoldsTheFocusTargetsOfTheLabAsync(string part)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.KeysPath), Ct);

        Assert.Contains(part, html, StringComparison.Ordinal);
    }

    // The name of #hostile, decoded as the browser decodes the attribute, is HostileName: longer than 60 characters,
    // with a quote, a line break, "; status=200" and a forged p".
    [Fact]
    public async Task Page_TheHostileButtonIsNamedHostileNameAsync()
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.KeysPath), Ct);

        Match match = HostileLabel.Match(html);
        Assert.True(match.Success);
        string name = WebUtility.HtmlDecode(match.Groups["label"].Value);
        Assert.Equal(FixtureServer.HostileName, name);
        Assert.Contains('"', name);
        Assert.Contains('\n', name);
        Assert.Contains("; status=200", name, StringComparison.Ordinal);
        Assert.Contains("p\"", name, StringComparison.Ordinal);
        Assert.Equal(106, name.Length);
    }

    [Fact]
    public async Task SentPage_ShowsSentWithAnyQueryAsync()
    {
        string bare = await _http.GetStringAsync(Rel(FixtureServer.KeysSentPath), Ct);
        string queried = await _http.GetStringAsync(Rel(FixtureServer.KeysSentPath + "?q=abc"), Ct);

        Assert.Contains("<p id=\"arrived\">sent</p>", bare, StringComparison.Ordinal);
        Assert.Equal(bare, queried);
        Assert.Equal([FixtureServer.KeysSentPath, FixtureServer.KeysSentPath], _server.RequestedPaths);
    }

    // The odd page changes String.prototype.slice(0, 100) for every script of the page, and has the focus on #name.
    [Fact]
    public async Task OddPage_ChangesSliceAndFocusesTheFieldAsync()
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.KeysOddPath), Ct);

        Assert.Equal("/__keys/odd", FixtureServer.KeysOddPath);
        Assert.Contains("<label for=\"name\">Customer name</label><input id=\"name\"><p id=\"last\">none</p>", html, StringComparison.Ordinal);
        Assert.Contains("String.prototype.slice=function(a,b){return a===0&&b===100?String(this)+'x'.repeat(300):slice.call(this,a,b);};", html, StringComparison.Ordinal);
        Assert.Contains("document.getElementById('name').focus();", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_IsNotServedByTheLabAsync()
    {
        using StringContent content = new("{}");
        using HttpResponseMessage response = await _http.PostAsync(Rel(FixtureServer.KeysPath), content, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
