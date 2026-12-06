using System.Net;
using System.Text;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The frames lab: the pages that hold frames of every kind the frame command meets, the document of a frame, the
// redirect back to the top page and the document that never ends.
public sealed class FramesPageTests : IAsyncLifetime
{
    private FixtureServer _server = null!;
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        // Straight to the loopback server: a system proxy (Windows) must not stand in between. The redirect is read as
        // the server answers it.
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
    public void Paths_AreTheFramesLabAndItsPages()
    {
        Assert.Equal("/__frames", FixtureServer.FramesPath);
        Assert.Equal("/__frames/doc/", FixtureServer.FramesDocPath);
        Assert.Equal("/__frames/nest", FixtureServer.FramesNestPath);
        Assert.Equal("/__frames/outer", FixtureServer.FramesOuterPath);
        Assert.Equal("/__frames/twice", FixtureServer.FramesTwicePath);
        Assert.Equal("/__frames/far", FixtureServer.FramesFarPath);
        Assert.Equal("/__frames/late", FixtureServer.FramesLatePath);
        Assert.Equal("/__frames/slow", FixtureServer.FramesSlowPath);
        Assert.Equal("/__frames/hang", FixtureServer.FramesHangPath);
        Assert.Equal("/__frames/moved", FixtureServer.FramesMovedPath);
        Assert.Equal("/__frames/pushed", FixtureServer.FramesPushedPath);
        Assert.Equal("/__frames/race", FixtureServer.FramesRacePath);
        Assert.Equal("/__frames/race-new", FixtureServer.FramesRaceNewPath);
        Assert.Equal("/__frames/remount", FixtureServer.FramesRemountPath);
        Assert.Equal("/__frames/holders", FixtureServer.FramesHoldersPath);
        Assert.Equal("/__frames/holder", FixtureServer.FramesHolderPath);
        Assert.Equal("/__frames/scope", FixtureServer.FramesScopePath);
        Assert.Equal("/__frames/walled", FixtureServer.FramesWalledPath);
        Assert.Equal("/__frames/inherit", FixtureServer.FramesInheritPath);
        Assert.Equal("/__frames/hashed", FixtureServer.FramesHashedPath);
        Assert.Equal("/__frames/move", FixtureServer.FramesMovePath);
        Assert.Equal("/__frames/mover", FixtureServer.FramesMoverPath);
        Assert.Equal("/__frames/elsewhere", FixtureServer.FramesElsewherePath);
        Assert.Equal("/__frames/named", FixtureServer.FramesNamedPath);
        Assert.Equal("/__frames/rename", FixtureServer.FramesRenamePath);
        Assert.Equal("/__frames/busy", FixtureServer.FramesBusyPath);
        Assert.Equal("/__frames/busy-doc", FixtureServer.FramesBusyDocPath);
        Assert.Equal("/__frames/sandbox", FixtureServer.FramesSandboxPath);
        Assert.Equal("/__frames/csp", FixtureServer.FramesCspPath);
        Assert.Equal("/__frames/sandbox-holder", FixtureServer.FramesSandboxHolderPath);
        Assert.Equal("/__frames/embeds", FixtureServer.FramesEmbedsPath);
        Assert.Equal("/__frames/blank-holders", FixtureServer.FramesBlankHoldersPath);
        Assert.Equal("/__frames/blank-writer", FixtureServer.FramesBlankWriterPath);
        Assert.Equal("/__frames/blanked", FixtureServer.FramesBlankedPath);
        Assert.Equal("/__frames/blanking", FixtureServer.FramesBlankingPath);
        Assert.Equal("/__frames/turn", FixtureServer.FramesTurnPath);
        Assert.Equal("/__frames/turner", FixtureServer.FramesTurnerPath);
    }

    // The pages whose own script lies about the documents of their frames, and the page of frames whose documents never
    // load.
    [Fact]
    public void Paths_AreTheLyingPagesAndThePageOfUnloadedFrames()
    {
        Assert.Equal("/__frames/liar", FixtureServer.FramesLiarPath);
        Assert.Equal("/__frames/csp-holder", FixtureServer.FramesCspHolderPath);
        Assert.Equal("/__frames/liar-frames", FixtureServer.FramesLiarFramesPath);
        Assert.Equal("/__frames/liar-element", FixtureServer.FramesLiarElementPath);
        Assert.Equal("/__frames/liar-blank", FixtureServer.FramesLiarBlankPath);
        Assert.Equal("/__frames/unloaded", FixtureServer.FramesUnloadedPath);
        Assert.Equal("/__frames/self-lie", FixtureServer.FramesSelfLiePath);
        Assert.Equal("/__frames/self-liar", FixtureServer.FramesSelfLiarPath);
    }

    [Theory]
    [InlineData(FixtureServer.FramesPath)]
    [InlineData(FixtureServer.FramesDocPath + "x")]
    [InlineData(FixtureServer.FramesNestPath)]
    [InlineData(FixtureServer.FramesOuterPath)]
    [InlineData(FixtureServer.FramesTwicePath)]
    [InlineData(FixtureServer.FramesFarPath)]
    [InlineData(FixtureServer.FramesLatePath)]
    [InlineData(FixtureServer.FramesSlowPath)]
    [InlineData(FixtureServer.FramesRacePath)]
    [InlineData(FixtureServer.FramesRaceNewPath)]
    [InlineData(FixtureServer.FramesRemountPath)]
    [InlineData(FixtureServer.FramesHoldersPath)]
    [InlineData(FixtureServer.FramesHolderPath)]
    [InlineData(FixtureServer.FramesScopePath)]
    [InlineData(FixtureServer.FramesWalledPath)]
    [InlineData(FixtureServer.FramesInheritPath)]
    [InlineData(FixtureServer.FramesHashedPath)]
    [InlineData(FixtureServer.FramesMovePath)]
    [InlineData(FixtureServer.FramesMoverPath)]
    [InlineData(FixtureServer.FramesElsewherePath)]
    [InlineData(FixtureServer.FramesNamedPath)]
    [InlineData(FixtureServer.FramesRenamePath)]
    [InlineData(FixtureServer.FramesBusyPath)]
    [InlineData(FixtureServer.FramesBusyDocPath)]
    [InlineData(FixtureServer.FramesSandboxPath)]
    [InlineData(FixtureServer.FramesCspPath)]
    [InlineData(FixtureServer.FramesSandboxHolderPath)]
    [InlineData(FixtureServer.FramesEmbedsPath)]
    [InlineData(FixtureServer.FramesBlankHoldersPath)]
    [InlineData(FixtureServer.FramesBlankWriterPath)]
    [InlineData(FixtureServer.FramesBlankedPath)]
    [InlineData(FixtureServer.FramesBlankingPath)]
    [InlineData(FixtureServer.FramesTurnPath)]
    [InlineData(FixtureServer.FramesTurnerPath)]
    [InlineData(FixtureServer.FramesLiarPath)]
    [InlineData(FixtureServer.FramesCspHolderPath)]
    [InlineData(FixtureServer.FramesLiarFramesPath)]
    [InlineData(FixtureServer.FramesLiarElementPath)]
    [InlineData(FixtureServer.FramesLiarBlankPath)]
    [InlineData(FixtureServer.FramesUnloadedPath)]
    [InlineData(FixtureServer.FramesSelfLiePath)]
    [InlineData(FixtureServer.FramesSelfLiarPath)]
    public async Task Pages_AreServedUncachedAsHtmlAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    // The elements and scripts of each page the frame tests use.
    [Theory]
    [InlineData(FixtureServer.FramesPath, "<p id=\"who\">top</p><p id=\"count\">0</p><p id=\"last\">none</p><input id=\"name\" aria-label=\"Top name\"><button id=\"bump\" type=\"button\">Top bump</button>")]
    [InlineData(FixtureServer.FramesPath, "<div id=\"box\" style=\"width:50px;height:20px;background:#69c\"></div><iframe id=\"x\" name=\"xn\" src=\"/__frames/doc/x\"></iframe>")]
    [InlineData(FixtureServer.FramesPath, "on('remove',function(){document.getElementById('x').remove();});")]
    [InlineData(FixtureServer.FramesPath, "f.id='x';f.name='xn';f.src='/__frames/doc/swapped';document.getElementById('x').replaceWith(f);")]
    [InlineData(FixtureServer.FramesPath, "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});")]
    [InlineData(FixtureServer.FramesNestPath, "<p id=\"who\">nest</p><iframe id=\"outer\" src=\"/__frames/outer\"></iframe><iframe src=\"/__frames/doc/anon\"></iframe>")]
    [InlineData(FixtureServer.FramesOuterPath, "<p id=\"who\">outer</p><iframe id=\"inner\" name=\"deep\" src=\"/__frames/doc/deep\"></iframe>")]
    [InlineData(FixtureServer.FramesTwicePath, "<iframe id=\"dup\" src=\"/__frames/doc/first\"></iframe><iframe id=\"dup\" src=\"/__frames/doc/second\"></iframe>")]
    [InlineData(FixtureServer.FramesTwicePath, "f.id='dup';f.src='/__frames/doc/third';document.body.insertBefore(f,document.body.firstChild);")]
    [InlineData(FixtureServer.FramesFarPath, "<iframe id=\"near\" src=\"/__frames/doc/near\"></iframe><iframe id=\"far\"></iframe>")]
    [InlineData(FixtureServer.FramesFarPath, "document.getElementById('far').src='http://localhost:'+location.port+'/__frames/doc/far';")]
    [InlineData(FixtureServer.FramesLatePath, "setTimeout(function(){var f=document.createElement('iframe');f.id='late';f.src='/__frames/doc/late';document.body.appendChild(f);},1500);")]
    [InlineData(FixtureServer.FramesSlowPath, "window.addEventListener('load',function(){var f=document.createElement('iframe');f.id='slow';f.src='/__frames/hang';document.body.appendChild(f);});")]
    [InlineData(FixtureServer.FramesRacePath, "<p id=\"who\">race old</p><button id=\"go\" type=\"button\">Go</button><iframe id=\"x\" name=\"xn\" src=\"/__frames/doc/old\"></iframe>")]
    [InlineData(FixtureServer.FramesRacePath, "location.href='/__frames/race-new'+location.search;")]
    [InlineData(FixtureServer.FramesRaceNewPath, "<p id=\"who\">race new</p><iframe id=\"x\" name=\"xn\" src=\"/__frames/doc/new\"></iframe>")]
    [InlineData(FixtureServer.FramesRemountPath, "<p id=\"who\">remount</p><button id=\"remount\" type=\"button\">Remount</button><button id=\"drop\" type=\"button\">Drop</button>")]
    [InlineData(FixtureServer.FramesRemountPath, "window.addEventListener('load',function(){var f=document.createElement('iframe');f.id='x';f.name='xn';f.src='/__frames/hang';document.body.appendChild(f);});")]
    [InlineData(FixtureServer.FramesRemountPath, "on('remount',function(){setTimeout(function(){var f=document.createElement('iframe');f.id='x';f.name='xn';f.src='/__frames/doc/remounted';document.getElementById('x').replaceWith(f);},1000);});")]
    [InlineData(FixtureServer.FramesRemountPath, "on('drop',function(){setTimeout(function(){document.getElementById('x').remove();},1000);});")]
    [InlineData(FixtureServer.FramesHoldersPath, "<p id=\"who\">holders</p><iframe id=\"h\" src=\"/__frames/holder\"")]
    [InlineData(FixtureServer.FramesHolderPath, "<object id=\"obj\" type=\"text/html\" tabindex=\"0\" data=\"/__frames/doc/object\"></object><embed id=\"emb\" type=\"text/html\" tabindex=\"0\" src=\"/__frames/doc/embed\">")]
    [InlineData(FixtureServer.FramesHolderPath, "on('focus-object',function(){document.getElementById('obj').focus();});on('focus-embed',function(){document.getElementById('emb').focus();});")]
    [InlineData(FixtureServer.FramesHolderPath, "<p id=\"last\">none</p>")]
    [InlineData(FixtureServer.FramesScopePath, "<p id=\"who\">scope</p><iframe id=\"dup\" src=\"/__frames/doc/mine\"></iframe><iframe id=\"walled\"></iframe>")]
    [InlineData(FixtureServer.FramesScopePath, "document.getElementById('walled').src='http://localhost:'+location.port+'/__frames/walled';")]
    [InlineData(FixtureServer.FramesWalledPath, "<iframe id=\"dup\" src=\"/__frames/doc/theirs\"></iframe><iframe id=\"only\" name=\"hidden\" src=\"/__frames/doc/only\"></iframe>")]
    [InlineData(FixtureServer.FramesWalledPath, "<iframe id=\"inblank\" srcdoc=\"<p id='who'>srcdoc</p>\"></iframe><iframe id=\"inempty\"></iframe>")]
    [InlineData(FixtureServer.FramesInheritPath, "<p id=\"who\">inherit</p><iframe id=\"blob\"></iframe>")]
    [InlineData(FixtureServer.FramesInheritPath, "var b=new Blob(['<p id=\"who\">blob</p>'],{type:'text/html'});document.getElementById('blob').src=URL.createObjectURL(b);")]
    [InlineData(FixtureServer.FramesHashedPath, "<p id=\"who\">hashed</p><iframe id=\"plain\" src=\"/__frames/doc/plain\"></iframe>")]
    [InlineData(FixtureServer.FramesHashedPath, "d.body.innerHTML='<p id=\"who\">blank</p>';")]
    [InlineData(FixtureServer.FramesHashedPath, "h.src='about:blank#x';document.body.appendChild(h);")]
    [InlineData(FixtureServer.FramesMovePath, "<p id=\"who\">move</p><iframe id=\"m\" name=\"mn\" src=\"/__frames/mover\"></iframe>")]
    [InlineData(FixtureServer.FramesMoverPath, "<p id=\"who\">mover</p><button id=\"later\" type=\"button\">Later</button>")]
    [InlineData(FixtureServer.FramesMoverPath, "setTimeout(function(){location.href='http://localhost:'+location.port+'/__frames/elsewhere';},1000);")]
    [InlineData(FixtureServer.FramesElsewherePath, "<p id=\"who\">elsewhere</p><p id=\"there\">there</p>")]
    [InlineData(FixtureServer.FramesNamedPath, "<iframe id=\"r\" name=\"rn\" src=\"/__frames/rename\"></iframe><iframe id=\"r2\" src=\"/__frames/rename\"></iframe>")]
    [InlineData(FixtureServer.FramesBusyPath, "<p id=\"who\">busy</p><iframe id=\"b\" src=\"/__frames/busy-doc\"></iframe>")]
    [InlineData(FixtureServer.FramesBusyDocPath, "<button id=\"block\" type=\"button\">Block</button><button id=\"freeze\" type=\"button\">Freeze</button><iframe id=\"inb\" src=\"/__frames/doc/inb\"></iframe>")]
    [InlineData(FixtureServer.FramesBusyDocPath, "function busy(ms){setTimeout(function(){var t=Date.now();while(Date.now()-t<ms){}},300);}")]
    [InlineData(FixtureServer.FramesBusyDocPath, "document.getElementById('block').addEventListener('click',function(){busy(3000);});")]
    [InlineData(FixtureServer.FramesBusyDocPath, "document.getElementById('freeze').addEventListener('click',function(){busy(8000);});")]
    [InlineData(FixtureServer.FramesRenamePath, "<script>window.name='self';location.replace('/__frames/doc/renamed');</script>")]
    [InlineData(FixtureServer.FramesSandboxPath, "<p id=\"who\">sandbox</p><iframe id=\"sbsrc\" sandbox srcdoc=\"<p id='who'>sandboxed srcdoc</p>\"></iframe>")]
    [InlineData(FixtureServer.FramesSandboxPath, "<iframe id=\"sbsame\" sandbox src=\"/__frames/doc/sbsame\"></iframe><iframe id=\"sbscript\" sandbox=\"allow-scripts\" src=\"/__frames/doc/sbscript\"></iframe>")]
    [InlineData(FixtureServer.FramesSandboxPath, "<iframe id=\"sballow\" sandbox=\"allow-same-origin\" src=\"/__frames/doc/sballow\"></iframe><iframe id=\"csp\" src=\"/__frames/csp\"></iframe>")]
    [InlineData(FixtureServer.FramesSandboxPath, "<iframe id=\"sbnest\" sandbox src=\"/__frames/outer\"></iframe><iframe id=\"holder\" src=\"/__frames/sandbox-holder\"></iframe>")]
    [InlineData(FixtureServer.FramesCspPath, "<p id=\"who\">doc csp</p><p id=\"count\">0</p>")]
    [InlineData(FixtureServer.FramesSandboxHolderPath, "<p id=\"who\">sandbox holder</p><iframe id=\"sbinner\" sandbox srcdoc=\"<p id='who'>inner srcdoc</p>\"></iframe><iframe id=\"plaininner\" src=\"/__frames/doc/plaininner\"></iframe>")]
    [InlineData(FixtureServer.FramesEmbedsPath, "<p id=\"who\">embeds</p><object id=\"hobj\" type=\"text/html\" data=\"/__frames/outer\"></object><embed id=\"hemb\" type=\"text/html\" src=\"/__frames/outer\">")]
    [InlineData(FixtureServer.FramesBlankHoldersPath, "o.id='bobj';o.type='text/html';o.data=far+'/__frames/blanking?n=obj';")]
    [InlineData(FixtureServer.FramesBlankHoldersPath, "e.id='bemb';e.type='text/html';e.src=far+'/__frames/blanking?n=emb';")]
    [InlineData(FixtureServer.FramesBlankHoldersPath, "w.id='writer';w.src=far+'/__frames/blank-writer';")]
    [InlineData(FixtureServer.FramesBlankWriterPath, "if(f===window||f.location.href!=='about:blank'){continue;}")]
    [InlineData(FixtureServer.FramesBlankWriterPath, "var n=f.name||String(k);d.body.innerHTML='<p id=\"who\">blank '+n+'</p><iframe id=\"in'+n+'\" name=\"inn'+n+'\"></iframe>';")]
    [InlineData(FixtureServer.FramesBlankedPath, "<p id=\"who\">blanked</p><iframe id=\"gone2blank\"></iframe>")]
    [InlineData(FixtureServer.FramesBlankedPath, "document.getElementById('gone2blank').src='http://localhost:'+location.port+'/__frames/blanking';")]
    [InlineData(FixtureServer.FramesBlankingPath, "<p id=\"who\">blanking</p><script>(function(){var n=/[?&]n=([a-z]+)/.exec(location.search);if(n){window.name=n[1];}")]
    [InlineData(FixtureServer.FramesBlankingPath, "window.addEventListener('load',function(){setTimeout(function(){location.href='about:blank';},500);});})();</script>")]
    [InlineData(FixtureServer.FramesTurnPath, "<p id=\"who\">turn</p><iframe id=\"t\" name=\"tn\" src=\"/__frames/turner\"></iframe>")]
    [InlineData(FixtureServer.FramesTurnerPath, "<p id=\"who\">turner</p><p id=\"last\">none</p><input id=\"name\" aria-label=\"Turner name\"><button id=\"seal\" type=\"button\">Seal</button><button id=\"fade\" type=\"button\">Fade</button>")]
    [InlineData(FixtureServer.FramesTurnerPath, "on('seal',function(){window.frameElement.setAttribute('sandbox','');location.href='/__frames/doc/sealed';});")]
    [InlineData(FixtureServer.FramesTurnerPath, "on('fade',function(){location.href='http://localhost:'+location.port+'/__frames/blanking';});")]
    [InlineData(FixtureServer.FramesLiarPath, "<head><title>frames liar</title><script>Object.defineProperty(HTMLIFrameElement.prototype,'contentDocument',{configurable:true,get:function(){return document;}});</script></head>")]
    [InlineData(FixtureServer.FramesLiarPath, "<p id=\"who\">liar</p><iframe id=\"liar\" sandbox src=\"/__frames/doc/liar\"></iframe><iframe id=\"truth\" src=\"/__frames/doc/truth\"></iframe>")]
    [InlineData(FixtureServer.FramesLiarPath, "<iframe id=\"plainsrc\" srcdoc=\"<p id='who'>plain srcdoc</p>\"></iframe>")]
    [InlineData(FixtureServer.FramesCspHolderPath, "<title>frames csp holder</title><script>Object.defineProperty(HTMLIFrameElement.prototype,'contentDocument',")]
    [InlineData(FixtureServer.FramesCspHolderPath, "<p id=\"who\">csp holder</p><iframe id=\"liar\" srcdoc=\"<p id='who'>liar srcdoc</p>\"></iframe>")]
    [InlineData(FixtureServer.FramesLiarFramesPath, "<p id=\"who\">liar frames</p><embed id=\"holder\" type=\"text/html\" src=\"/__frames/csp-holder\">")]
    [InlineData(FixtureServer.FramesLiarFramesPath, "var e=document.getElementById('holder');Object.defineProperty(window,'frames',{configurable:true,get:function(){return {length:1,0:{frameElement:e,document:document}};}});")]
    [InlineData(FixtureServer.FramesLiarElementPath, "<p id=\"who\">liar element</p><embed id=\"holder\" type=\"text/html\" src=\"/__frames/csp-holder\"><iframe id=\"decoy\" src=\"/__frames/doc/decoy\"></iframe>")]
    [InlineData(FixtureServer.FramesLiarElementPath, "Object.defineProperty(d.contentWindow,'frameElement',{configurable:true,get:function(){return document.getElementById('holder');}});")]
    [InlineData(FixtureServer.FramesLiarElementPath, "d.addEventListener('load',lie);lie();setInterval(lie,100);")]
    [InlineData(FixtureServer.FramesLiarBlankPath, "<head><title>frames liar blank</title><script>Object.defineProperty(HTMLIFrameElement.prototype,'contentDocument',")]
    [InlineData(FixtureServer.FramesLiarBlankPath, "<p id=\"who\">liar blank</p><iframe id=\"liar\"></iframe>")]
    [InlineData(FixtureServer.FramesLiarBlankPath, "document.getElementById('liar').src='http://localhost:'+location.port+'/__frames/blanking';")]
    [InlineData(FixtureServer.FramesUnloadedPath, "<p id=\"who\">unloaded</p><script>window.addEventListener('load',function(){")]
    [InlineData(FixtureServer.FramesUnloadedPath, "f.id='farhang';f.src='http://localhost:'+location.port+'/__frames/hang';document.body.appendChild(f);")]
    [InlineData(FixtureServer.FramesUnloadedPath, "s.id='sbhang';s.setAttribute('sandbox','');s.src='/__frames/hang';document.body.appendChild(s);")]
    [InlineData(FixtureServer.FramesSelfLiePath, "<p id=\"who\">self lie</p><iframe id=\"selfie\" src=\"/__frames/self-liar\"></iframe>")]
    [InlineData(FixtureServer.FramesSelfLiarPath, "<script>Object.defineProperty(window,'origin',{configurable:true,get:function(){return 'null';}});self={origin:'null'};</script>")]
    [InlineData(FixtureServer.FramesSelfLiarPath, "<p id=\"who\">self liar</p>")]
    public async Task Page_HoldsWhatTheTestsUseAsync(string path, string part)
    {
        string html = await _http.GetStringAsync(Rel(path), Ct);

        Assert.Contains(part, html, StringComparison.Ordinal);
    }

    // The frame whose document will not tell where its focus is: its paths, served uncached as HTML, the frame, the
    // elements of its document and the hasFocus that throws.
    [Theory]
    [InlineData(FixtureServer.FramesOddPath, "/__frames/odd", "<p id=\"who\">odd</p><iframe id=\"o\" src=\"/__frames/odd-doc\"></iframe>")]
    [InlineData(FixtureServer.FramesOddDocPath, "/__frames/odd-doc", "<p id=\"who\">odd doc</p><p id=\"last\">none</p><input id=\"name\" aria-label=\"Odd name\">")]
    [InlineData(FixtureServer.FramesOddDocPath, "/__frames/odd-doc", "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});")]
    [InlineData(FixtureServer.FramesOddDocPath, "/__frames/odd-doc", "document.hasFocus=function(){throw new Error('focus unread');};")]
    public async Task Odd_IsServedAndHoldsWhatTheTestsUseAsync(string path, string expected, string part)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(expected, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains(part, html, StringComparison.Ordinal);
    }

    // The document "csp" comes with a sandbox from the server; the other pages of the lab come without a policy.
    [Theory]
    [InlineData(FixtureServer.FramesCspPath, "sandbox allow-scripts")]
    [InlineData(FixtureServer.FramesDocPath + "csp", null)]
    [InlineData(FixtureServer.FramesSandboxPath, null)]
    [InlineData(FixtureServer.FramesCspHolderPath, "sandbox allow-scripts")]
    [InlineData(FixtureServer.FramesLiarFramesPath, null)]
    [InlineData(FixtureServer.FramesLiarElementPath, null)]
    public async Task Csp_IsSentOnlyWithTheSandboxedDocumentAsync(string path, string? policy)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);

        string? sent = response.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? values) ? string.Join(',', values) : null;
        Assert.Equal(policy, sent);
    }

    // The document a frame moves away from has no #there: an address of it is found only once the frame moved.
    [Fact]
    public async Task Mover_HasNoThereAsync()
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.FramesMoverPath), Ct);

        Assert.DoesNotContain("id=\"there\"", html, StringComparison.Ordinal);
    }

    // The document of a frame shows its name: letters and digits, at most 16, in lower case; anything else is "x".
    [Theory]
    [InlineData("x", "doc x")]
    [InlineData("Deep", "doc deep")]
    [InlineData("", "doc x")]
    [InlineData("a%22b", "doc x")]
    [InlineData("abcdefghijklmnopq", "doc x")]
    public async Task Doc_ShowsItsNameAndItsElementsAsync(string name, string who)
    {
        string html = await _http.GetStringAsync(Rel(FixtureServer.FramesDocPath + name), Ct);

        Assert.Contains("<p id=\"who\">" + who + "</p><p id=\"count\">0</p><p id=\"last\">none</p>", html, StringComparison.Ordinal);
        Assert.Contains("<input id=\"name\" aria-label=\"Doc name\"><button id=\"bump\" type=\"button\">Doc bump</button>", html, StringComparison.Ordinal);
        Assert.Contains("<div id=\"box\" style=\"width:123px;height:45px;background:#9c6\"></div>", html, StringComparison.Ordinal);
        Assert.Contains("on('next',function(){location.href='/__frames/doc/next';});", html, StringComparison.Ordinal);
        Assert.Contains("on('away',function(){location.href='http://localhost:'+location.port+'/__frames/doc/away';});", html, StringComparison.Ordinal);
        Assert.Contains("on('leave',function(){setTimeout(function(){var f=window.frameElement;if(f){f.remove();}},2000);});", html, StringComparison.Ordinal);
        Assert.Contains("on('push',function(){parent.history.pushState(null,'','/__frames/pushed');});", html, StringComparison.Ordinal);
        Assert.Contains("on('reload',function(){parent.location.reload();});", html, StringComparison.Ordinal);
        Assert.Contains("on('go',function(){parent.location.assign('/__frames/moved');});", html, StringComparison.Ordinal);
        Assert.Contains("on('jump',function(){parent.location.assign('/__frames?jumped');});", html, StringComparison.Ordinal);
    }

    // The new document of the race is held back the milliseconds of its query, at most 3 s.
    [Theory]
    [InlineData("?s=1200", 1.1, 10)]
    [InlineData("?s=99999", 2.9, 12)]
    [InlineData("", 0, 2)]
    [InlineData("?s=-5", 0, 2)]
    public async Task RaceNew_IsHeldBackTheTimeOfItsQueryAsync(string query, double least, double most)
    {
        long began = TimeProvider.System.GetTimestamp();

        string html = await _http.GetStringAsync(Rel(FixtureServer.FramesRaceNewPath + query), Ct);
        TimeSpan took = TimeProvider.System.GetElapsedTime(began);

        Assert.Contains("<p id=\"who\">race new</p>", html, StringComparison.Ordinal);
        Assert.InRange(took, TimeSpan.FromSeconds(least), TimeSpan.FromSeconds(most));
    }

    [Fact]
    public async Task Moved_RedirectsToTheTopPageAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(FixtureServer.FramesMovedPath), Ct);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/__frames", response.Headers.Location!.OriginalString);
    }

    // The document that never ends: its start comes at once, nothing more while the client waits.
    [Fact]
    public async Task Hang_SendsTheStartOfItsDocumentAndHoldsTheRestAsync()
    {
        using HttpResponseMessage response = await _http
            .GetAsync(Rel(FixtureServer.FramesHangPath), HttpCompletionOption.ResponseHeadersRead, Ct)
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

        Task<int> rest = body.ReadAsync(buffer, Ct).AsTask();
        Task done = await Task.WhenAny(rest, Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, Ct));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("<!doctype html>", text.ToString(), StringComparison.Ordinal);
        Assert.NotSame(rest, done);
    }

    // The pushed URL, any other path of the lab and a POST are not served by the lab.
    [Theory]
    [InlineData("GET", FixtureServer.FramesPushedPath)]
    [InlineData("GET", FixtureServer.FramesPath + "/nothing")]
    [InlineData("POST", FixtureServer.FramesPath)]
    public async Task Others_AreNotServedByTheLabAsync(string method, string path)
    {
        using HttpRequestMessage request = new(new HttpMethod(method), Rel(path));
        using HttpResponseMessage response = await _http.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
