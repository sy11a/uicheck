using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The pages of the frames lab (FixtureServer.FramesPath and the paths below it).
internal static class FramesLab
{
    // The script every page of the lab with #bump, #count and #last runs: #bump raises #count, a keydown names its key in
    // #last.
    private const string CommonScript =
        "function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "var count=0;on('bump',function(){count++;document.getElementById('count').textContent=String(count);});" +
        "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});";

    private const string TopPage =
        "<!doctype html><html><head><title>frames lab</title></head><body><h1>frames lab</h1>" +
        "<p id=\"who\">top</p><p id=\"count\">0</p><p id=\"last\">none</p>" +
        "<input id=\"name\" aria-label=\"Top name\">" +
        "<button id=\"bump\" type=\"button\">Top bump</button>" +
        "<button id=\"remove\" type=\"button\">Remove</button>" +
        "<button id=\"swap\" type=\"button\">Swap</button>" +
        "<div id=\"box\" style=\"width:50px;height:20px;background:#69c\"></div>" +
        "<iframe id=\"x\" name=\"xn\" src=\"" + FixtureServer.FramesDocPath + "x\"></iframe>" +
        "<script>(function(){" + CommonScript +
        "on('remove',function(){document.getElementById('x').remove();});" +
        "on('swap',function(){var f=document.createElement('iframe');f.id='x';f.name='xn';" +
        "f.src='" + FixtureServer.FramesDocPath + "swapped';document.getElementById('x').replaceWith(f);});" +
        "})();</script></body></html>";

    private const string TripPage =
        "<!doctype html><html><head><title>frames trip</title></head><body><p id=\"who\">trip</p>" +
        "<iframe id=\"t\" name=\"tn\" src=\"" + FixtureServer.FramesTripperPath + "\"></iframe></body></html>";

    private const string TripperPage =
        "<!doctype html><html><head><title>frames tripper</title></head><body><p id=\"who\">tripper</p>" +
        "<p id=\"loads\">0</p><p id=\"last\">none</p><input id=\"name\" aria-label=\"Tripper name\">" +
        "<button id=\"trip\" type=\"button\">Trip</button>" +
        "<button id=\"again\" type=\"button\">Again</button>" +
        "<button id=\"later\" type=\"button\">Later</button>" +
        "<script>(function(){function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "var n=Number(sessionStorage.getItem('loads')||'0')+1;sessionStorage.setItem('loads',String(n));" +
        "document.getElementById('loads').textContent=String(n);" +
        "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});" +
        "on('trip',function(){location.href='http://localhost:'+location.port+'" + FixtureServer.FramesTripAwayPath +
        "?to='+encodeURIComponent(location.href);});" +
        "on('again',function(){location.reload();});" +
        "on('later',function(){setTimeout(function(){location.href='" + FixtureServer.FramesDocPath + "next';},300);});" +
        "})();</script></body></html>";

    private const string TripAwayPage =
        "<!doctype html><html><head><title>frames trip away</title></head><body><p id=\"who\">trip away</p>" +
        "<script>location.replace(new URLSearchParams(location.search).get('to'));</script></body></html>";

    private const string TickPage =
        "<!doctype html><html><head><title>frames tick</title></head><body><p id=\"who\">tick</p>" +
        "<iframe id=\"k\" name=\"kn\" src=\"" + FixtureServer.FramesTickerPath + "\"></iframe></body></html>";

    private const string TickerPage =
        "<!doctype html><html><head><title>frames ticker</title></head><body><p id=\"who\">ticker</p>" +
        "<p id=\"tick\">0</p><button id=\"start\" type=\"button\">Start</button>" +
        "<script>document.getElementById('start').addEventListener('click',function(){var n=0;" +
        "setInterval(function(){n++;document.getElementById('tick').textContent=String(n);},40);" +
        "setTimeout(function(){location.reload();},1500);});</script></body></html>";

    private const string FencePage =
        "<!doctype html><html><head><title>frames fence</title></head><body><p id=\"who\">fence top</p>" +
        "<p id=\"fence\">top fence</p>" +
        "<iframe id=\"fencing\" name=\"fence\" src=\"" + FixtureServer.FramesDocPath + "fenceling\"></iframe>" +
        "<iframe id=\"fx\" src=\"" + FixtureServer.FramesFenceDocPath + "\"></iframe></body></html>";

    private const string FenceDocPage =
        "<!doctype html><html><head><title>frames fence doc</title></head><body><p id=\"who\">fence doc</p>" +
        "<p id=\"fence\">doc fence</p>" +
        "<iframe id=\"inner\" name=\"fence\" src=\"" + FixtureServer.FramesDocPath + "fenceinner\"></iframe></body></html>";

    private const string FencedPage =
        "<!doctype html><html><head><title>frames fenced</title></head><body><p id=\"who\">fenced</p>" +
        "<p id=\"tried\">none</p><fencedframe id=\"ff\" width=\"300\" height=\"200\"></fencedframe>" +
        "<iframe id=\"plain\" src=\"" + FixtureServer.FramesDocPath + "plain\"></iframe>" +
        "<script>(function(){var f=document.getElementById('ff');var told;" +
        "try{f.config=new FencedFrameConfig('" + FixtureServer.FramesDocPath + "fenced');told='ctor made';}catch(e){told='ctor refused';}" +
        "try{f.src='" + FixtureServer.FramesDocPath + "fenced';if(f.getAttribute('src')){told+=' src';}}catch(e){}" +
        "document.getElementById('tried').textContent=told;})();</script></body></html>";

    private const string OddPage =
        "<!doctype html><html><head><title>frames odd</title></head><body><p id=\"who\">odd</p>" +
        "<iframe id=\"o\" src=\"" + FixtureServer.FramesOddDocPath + "\"></iframe></body></html>";

    // A document whose hasFocus throws, so a script that asks it where the focus is fails.
    private const string OddDocPage =
        "<!doctype html><html><head><title>frames odd doc</title></head><body><p id=\"who\">odd doc</p>" +
        "<p id=\"last\">none</p><input id=\"name\" aria-label=\"Odd name\">" +
        "<script>(function(){document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});" +
        "document.hasFocus=function(){throw new Error('focus unread');};})();</script></body></html>";

    private const string NestPage =
        "<!doctype html><html><head><title>frames nest</title></head><body><p id=\"who\">nest</p>" +
        "<iframe id=\"outer\" src=\"" + FixtureServer.FramesOuterPath + "\"></iframe>" +
        "<iframe src=\"" + FixtureServer.FramesDocPath + "anon\"></iframe></body></html>";

    private const string OuterPage =
        "<!doctype html><html><head><title>frames outer</title></head><body><p id=\"who\">outer</p>" +
        "<iframe id=\"inner\" name=\"deep\" src=\"" + FixtureServer.FramesDocPath + "deep\"></iframe></body></html>";

    private const string TwicePage =
        "<!doctype html><html><head><title>frames twice</title></head><body><p id=\"who\">twice</p>" +
        "<button id=\"add\" type=\"button\">Add</button>" +
        "<iframe id=\"dup\" src=\"" + FixtureServer.FramesDocPath + "first\"></iframe>" +
        "<iframe id=\"dup\" src=\"" + FixtureServer.FramesDocPath + "second\"></iframe>" +
        "<script>document.getElementById('add').addEventListener('click',function(){" +
        "var f=document.createElement('iframe');f.id='dup';f.src='" + FixtureServer.FramesDocPath + "third';" +
        "document.body.insertBefore(f,document.body.firstChild);});</script></body></html>";

    private const string FarPage =
        "<!doctype html><html><head><title>frames far</title></head><body><p id=\"who\">far</p>" +
        "<iframe id=\"near\" src=\"" + FixtureServer.FramesDocPath + "near\"></iframe>" +
        "<iframe id=\"far\"></iframe>" +
        "<script>document.getElementById('far').src='http://localhost:'+location.port+'" + FixtureServer.FramesDocPath + "far';</script>" +
        "</body></html>";

    private const string LatePage =
        "<!doctype html><html><head><title>frames late</title></head><body><p id=\"who\">late</p>" +
        "<script>setTimeout(function(){var f=document.createElement('iframe');f.id='late';" +
        "f.src='" + FixtureServer.FramesDocPath + "late';document.body.appendChild(f);},1500);</script></body></html>";

    private const string SlowPage =
        "<!doctype html><html><head><title>frames slow</title></head><body><p id=\"who\">slow</p>" +
        "<script>window.addEventListener('load',function(){var f=document.createElement('iframe');f.id='slow';" +
        "f.src='" + FixtureServer.FramesHangPath + "';document.body.appendChild(f);});</script></body></html>";

    private const string RacePage =
        "<!doctype html><html><head><title>frames race</title></head><body><p id=\"who\">race old</p>" +
        "<button id=\"go\" type=\"button\">Go</button>" +
        "<iframe id=\"x\" name=\"xn\" src=\"" + FixtureServer.FramesDocPath + "old\"></iframe>" +
        "<script>document.getElementById('go').addEventListener('click',function(){" +
        "location.href='" + FixtureServer.FramesRaceNewPath + "'+location.search;});</script></body></html>";

    private const string RaceNewPage =
        "<!doctype html><html><head><title>frames race new</title></head><body><p id=\"who\">race new</p>" +
        "<iframe id=\"x\" name=\"xn\" src=\"" + FixtureServer.FramesDocPath + "new\"></iframe></body></html>";

    private const string RemountPage =
        "<!doctype html><html><head><title>frames remount</title></head><body><p id=\"who\">remount</p>" +
        "<button id=\"remount\" type=\"button\">Remount</button>" +
        "<button id=\"drop\" type=\"button\">Drop</button>" +
        "<script>(function(){function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "window.addEventListener('load',function(){var f=document.createElement('iframe');f.id='x';f.name='xn';" +
        "f.src='" + FixtureServer.FramesHangPath + "';document.body.appendChild(f);});" +
        "on('remount',function(){setTimeout(function(){var f=document.createElement('iframe');f.id='x';f.name='xn';" +
        "f.src='" + FixtureServer.FramesDocPath + "remounted';document.getElementById('x').replaceWith(f);},1000);});" +
        "on('drop',function(){setTimeout(function(){document.getElementById('x').remove();},1000);});" +
        "})();</script></body></html>";

    private const string HoldersPage =
        "<!doctype html><html><head><title>frames holders</title></head><body><p id=\"who\">holders</p>" +
        "<iframe id=\"h\" src=\"" + FixtureServer.FramesHolderPath + "\" style=\"width:600px;height:400px\"></iframe>" +
        "</body></html>";

    private const string HolderPage =
        "<!doctype html><html><head><title>frames holder</title></head><body><p id=\"who\">holder</p>" +
        "<p id=\"last\">none</p>" +
        "<button id=\"focus-object\" type=\"button\">Focus object</button>" +
        "<button id=\"focus-embed\" type=\"button\">Focus embed</button>" +
        "<object id=\"obj\" type=\"text/html\" tabindex=\"0\" data=\"" + FixtureServer.FramesDocPath + "object\"></object>" +
        "<embed id=\"emb\" type=\"text/html\" tabindex=\"0\" src=\"" + FixtureServer.FramesDocPath + "embed\">" +
        "<script>(function(){function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});" +
        "on('focus-object',function(){document.getElementById('obj').focus();});" +
        "on('focus-embed',function(){document.getElementById('emb').focus();});" +
        "})();</script></body></html>";

    private const string ScopePage =
        "<!doctype html><html><head><title>frames scope</title></head><body><p id=\"who\">scope</p>" +
        "<iframe id=\"dup\" src=\"" + FixtureServer.FramesDocPath + "mine\"></iframe>" +
        "<iframe id=\"walled\"></iframe>" +
        "<script>document.getElementById('walled').src='http://localhost:'+location.port+'" + FixtureServer.FramesWalledPath + "';</script>" +
        "</body></html>";

    private const string WalledPage =
        "<!doctype html><html><head><title>frames walled</title></head><body><p id=\"who\">walled</p>" +
        "<iframe id=\"dup\" src=\"" + FixtureServer.FramesDocPath + "theirs\"></iframe>" +
        "<iframe id=\"only\" name=\"hidden\" src=\"" + FixtureServer.FramesDocPath + "only\"></iframe>" +
        "<iframe id=\"inblank\" srcdoc=\"<p id='who'>srcdoc</p>\"></iframe>" +
        "<iframe id=\"inempty\"></iframe>" +
        "</body></html>";

    private const string InheritPage =
        "<!doctype html><html><head><title>frames inherit</title></head><body><p id=\"who\">inherit</p>" +
        "<iframe id=\"blob\"></iframe>" +
        "<script>var b=new Blob(['<p id=\"who\">blob</p>'],{type:'text/html'});document.getElementById('blob').src=URL.createObjectURL(b);</script>" +
        "</body></html>";

    private const string HashedPage =
        "<!doctype html><html><head><title>frames hashed</title></head><body><p id=\"who\">hashed</p>" +
        "<iframe id=\"plain\" src=\"" + FixtureServer.FramesDocPath + "plain\"></iframe>" +
        "<script>(function(){" +
        "var h=document.createElement('iframe');h.id='hashed';" +
        "h.addEventListener('load',function(){var d=h.contentDocument;if(d&&d.body&&!d.getElementById('who')){d.body.innerHTML='<p id=\"who\">blank</p>';}});" +
        "h.src='about:blank#x';document.body.appendChild(h);" +
        "})();</script></body></html>";

    private const string MovePage =
        "<!doctype html><html><head><title>frames move</title></head><body><p id=\"who\">move</p>" +
        "<iframe id=\"m\" name=\"mn\" src=\"" + FixtureServer.FramesMoverPath + "\"></iframe></body></html>";

    private const string MoverPage =
        "<!doctype html><html><head><title>frames mover</title></head><body><p id=\"who\">mover</p>" +
        "<button id=\"later\" type=\"button\">Later</button>" +
        "<script>document.getElementById('later').addEventListener('click',function(){setTimeout(function(){" +
        "location.href='http://localhost:'+location.port+'" + FixtureServer.FramesElsewherePath + "';},1000);});</script>" +
        "</body></html>";

    private const string ElsewherePage =
        "<!doctype html><html><head><title>frames elsewhere</title></head><body><p id=\"who\">elsewhere</p>" +
        "<p id=\"there\">there</p></body></html>";

    private const string NamedPage =
        "<!doctype html><html><head><title>frames named</title></head><body><p id=\"who\">named</p>" +
        "<iframe id=\"r\" name=\"rn\" src=\"" + FixtureServer.FramesRenamePath + "\"></iframe>" +
        "<iframe id=\"r2\" src=\"" + FixtureServer.FramesRenamePath + "\"></iframe></body></html>";

    private const string RenamePage =
        "<!doctype html><html><head><title>frames rename</title></head><body>" +
        "<script>window.name='self';location.replace('" + FixtureServer.FramesDocPath + "renamed');</script></body></html>";

    private const string BusyPage =
        "<!doctype html><html><head><title>frames busy</title></head><body><p id=\"who\">busy</p>" +
        "<iframe id=\"b\" src=\"" + FixtureServer.FramesBusyDocPath + "\"></iframe></body></html>";

    private const string BusyDocPage =
        "<!doctype html><html><head><title>frames busy doc</title></head><body><p id=\"who\">busy doc</p>" +
        "<button id=\"block\" type=\"button\">Block</button>" +
        "<button id=\"freeze\" type=\"button\">Freeze</button>" +
        "<iframe id=\"inb\" src=\"" + FixtureServer.FramesDocPath + "inb\"></iframe>" +
        "<script>(function(){function busy(ms){setTimeout(function(){var t=Date.now();while(Date.now()-t<ms){}},300);}" +
        "document.getElementById('block').addEventListener('click',function(){busy(3000);});" +
        "document.getElementById('freeze').addEventListener('click',function(){busy(8000);});" +
        "})();</script></body></html>";

    private const string SandboxPage =
        "<!doctype html><html><head><title>frames sandbox</title></head><body><p id=\"who\">sandbox</p>" +
        "<iframe id=\"sbsrc\" sandbox srcdoc=\"<p id='who'>sandboxed srcdoc</p>\"></iframe>" +
        "<iframe id=\"sbsame\" sandbox src=\"" + FixtureServer.FramesDocPath + "sbsame\"></iframe>" +
        "<iframe id=\"sbscript\" sandbox=\"allow-scripts\" src=\"" + FixtureServer.FramesDocPath + "sbscript\"></iframe>" +
        "<iframe id=\"sballow\" sandbox=\"allow-same-origin\" src=\"" + FixtureServer.FramesDocPath + "sballow\"></iframe>" +
        "<iframe id=\"csp\" src=\"" + FixtureServer.FramesCspPath + "\"></iframe>" +
        "<iframe id=\"sbnest\" sandbox src=\"" + FixtureServer.FramesOuterPath + "\"></iframe>" +
        "<iframe id=\"holder\" src=\"" + FixtureServer.FramesSandboxHolderPath + "\"></iframe>" +
        "</body></html>";

    private const string SandboxHolderPage =
        "<!doctype html><html><head><title>frames sandbox holder</title></head><body><p id=\"who\">sandbox holder</p>" +
        "<iframe id=\"sbinner\" sandbox srcdoc=\"<p id='who'>inner srcdoc</p>\"></iframe>" +
        "<iframe id=\"plaininner\" src=\"" + FixtureServer.FramesDocPath + "plaininner\"></iframe>" +
        "</body></html>";

    private const string EmbedsPage =
        "<!doctype html><html><head><title>frames embeds</title></head><body><p id=\"who\">embeds</p>" +
        "<object id=\"hobj\" type=\"text/html\" data=\"" + FixtureServer.FramesOuterPath + "\"></object>" +
        "<embed id=\"hemb\" type=\"text/html\" src=\"" + FixtureServer.FramesOuterPath + "\">" +
        "</body></html>";

    private const string BlankHoldersPage =
        "<!doctype html><html><head><title>frames blank holders</title></head><body><p id=\"who\">blank holders</p>" +
        "<script>(function(){var far='http://localhost:'+location.port;" +
        "var o=document.createElement('object');o.id='bobj';o.type='text/html';o.data=far+'" + FixtureServer.FramesBlankingPath + "?n=obj';document.body.appendChild(o);" +
        "var e=document.createElement('embed');e.id='bemb';e.type='text/html';e.src=far+'" + FixtureServer.FramesBlankingPath + "?n=emb';document.body.appendChild(e);" +
        "var w=document.createElement('iframe');w.id='writer';w.src=far+'" + FixtureServer.FramesBlankWriterPath + "';document.body.appendChild(w);" +
        "})();</script></body></html>";

    private const string BlankWriterPage =
        "<!doctype html><html><head><title>frames blank writer</title></head><body><p id=\"who\">writer</p>" +
        "<script>setInterval(function(){for(var k=0;k<parent.frames.length;k++){try{var f=parent.frames[k];" +
        "if(f===window||f.location.href!=='about:blank'){continue;}var d=f.document;if(!d.body||d.getElementById('who')){continue;}" +
        "var n=f.name||String(k);" +
        "d.body.innerHTML='<p id=\"who\">blank '+n+'</p><iframe id=\"in'+n+'\" name=\"inn'+n+'\"></iframe>';" +
        "d.getElementById('in'+n).contentDocument.body.innerHTML='<p id=\"who\">deep '+n+'</p>';" +
        "}catch(x){}}},100);</script></body></html>";

    private const string BlankedPage =
        "<!doctype html><html><head><title>frames blanked</title></head><body><p id=\"who\">blanked</p>" +
        "<iframe id=\"gone2blank\"></iframe>" +
        "<script>document.getElementById('gone2blank').src='http://localhost:'+location.port+'" + FixtureServer.FramesBlankingPath + "';</script>" +
        "</body></html>";

    private const string BlankingPage =
        "<!doctype html><html><head><title>frames blanking</title></head><body><p id=\"who\">blanking</p>" +
        "<script>(function(){var n=/[?&]n=([a-z]+)/.exec(location.search);if(n){window.name=n[1];}" +
        "window.addEventListener('load',function(){setTimeout(function(){location.href='about:blank';},500);});})();</script>" +
        "</body></html>";

    private const string TurnPage =
        "<!doctype html><html><head><title>frames turn</title></head><body><p id=\"who\">turn</p>" +
        "<iframe id=\"t\" name=\"tn\" src=\"" + FixtureServer.FramesTurnerPath + "\"></iframe></body></html>";

    private const string TurnerPage =
        "<!doctype html><html><head><title>frames turner</title></head><body><p id=\"who\">turner</p>" +
        "<p id=\"last\">none</p><input id=\"name\" aria-label=\"Turner name\">" +
        "<button id=\"seal\" type=\"button\">Seal</button>" +
        "<button id=\"fade\" type=\"button\">Fade</button>" +
        "<script>(function(){function on(id,f){document.getElementById(id).addEventListener('click',f);}" +
        "document.addEventListener('keydown',function(e){document.getElementById('last').textContent=e.key;});" +
        "on('seal',function(){window.frameElement.setAttribute('sandbox','');location.href='" + FixtureServer.FramesDocPath + "sealed';});" +
        "on('fade',function(){location.href='http://localhost:'+location.port+'" + FixtureServer.FramesBlankingPath + "';});" +
        "})();</script></body></html>";

    // The lie of a page about the documents of its iframes: contentDocument of every iframe element gives the document
    // of the page.
    private const string ContentLie =
        "<script>Object.defineProperty(HTMLIFrameElement.prototype,'contentDocument',{configurable:true,get:function(){return document;}});</script>";

    private const string LiarPage =
        "<!doctype html><html><head><title>frames liar</title>" + ContentLie + "</head><body><p id=\"who\">liar</p>" +
        "<iframe id=\"liar\" sandbox src=\"" + FixtureServer.FramesDocPath + "liar\"></iframe>" +
        "<iframe id=\"truth\" src=\"" + FixtureServer.FramesDocPath + "truth\"></iframe>" +
        "<iframe id=\"plainsrc\" srcdoc=\"<p id='who'>plain srcdoc</p>\"></iframe>" +
        "</body></html>";

    private const string CspHolderPage =
        "<!doctype html><html><head><title>frames csp holder</title>" + ContentLie + "</head><body><p id=\"who\">csp holder</p>" +
        "<iframe id=\"liar\" srcdoc=\"<p id='who'>liar srcdoc</p>\"></iframe></body></html>";

    private const string LiarFramesPage =
        "<!doctype html><html><head><title>frames liar frames</title></head><body><p id=\"who\">liar frames</p>" +
        "<embed id=\"holder\" type=\"text/html\" src=\"" + FixtureServer.FramesCspHolderPath + "\">" +
        "<script>(function(){var e=document.getElementById('holder');" +
        "Object.defineProperty(window,'frames',{configurable:true,get:function(){return {length:1,0:{frameElement:e,document:document}};}});" +
        "})();</script></body></html>";

    private const string LiarElementPage =
        "<!doctype html><html><head><title>frames liar element</title></head><body><p id=\"who\">liar element</p>" +
        "<embed id=\"holder\" type=\"text/html\" src=\"" + FixtureServer.FramesCspHolderPath + "\">" +
        "<iframe id=\"decoy\" src=\"" + FixtureServer.FramesDocPath + "decoy\"></iframe>" +
        "<script>(function(){var d=document.getElementById('decoy');" +
        "function lie(){try{Object.defineProperty(d.contentWindow,'frameElement',{configurable:true,get:function(){return document.getElementById('holder');}});}catch(x){}}" +
        "d.addEventListener('load',lie);lie();setInterval(lie,100);" +
        "})();</script></body></html>";

    private const string LiarBlankPage =
        "<!doctype html><html><head><title>frames liar blank</title>" + ContentLie + "</head><body><p id=\"who\">liar blank</p>" +
        "<iframe id=\"liar\"></iframe>" +
        "<script>document.getElementById('liar').src='http://localhost:'+location.port+'" + FixtureServer.FramesBlankingPath + "';</script>" +
        "</body></html>";

    private const string UnloadedPage =
        "<!doctype html><html><head><title>frames unloaded</title></head><body><p id=\"who\">unloaded</p>" +
        "<script>window.addEventListener('load',function(){" +
        "var f=document.createElement('iframe');f.id='farhang';f.src='http://localhost:'+location.port+'" + FixtureServer.FramesHangPath + "';document.body.appendChild(f);" +
        "var s=document.createElement('iframe');s.id='sbhang';s.setAttribute('sandbox','');s.src='" + FixtureServer.FramesHangPath + "';document.body.appendChild(s);" +
        "});</script></body></html>";

    private const string SelfLiePage =
        "<!doctype html><html><head><title>frames self lie</title></head><body><p id=\"who\">self lie</p>" +
        "<iframe id=\"selfie\" src=\"" + FixtureServer.FramesSelfLiarPath + "\"></iframe></body></html>";

    private const string SelfLiarPage =
        "<!doctype html><html><head><title>frames self liar</title>" +
        "<script>Object.defineProperty(window,'origin',{configurable:true,get:function(){return 'null';}});self={origin:'null'};</script>" +
        "</head><body><p id=\"who\">self liar</p></body></html>";

    // The longest the server holds the new document of the race back.
    private const int MaxHold = 3000;

    private const string HangStart =
        "<!doctype html><html><head><title>frames hang</title></head><body><p id=\"who\">hang</p>";

    // The frames lab: its pages, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? string.Empty;
        if (!HttpMethods.IsGet(context.Request.Method)
            || !(path == FixtureServer.FramesPath || path.StartsWith(FixtureServer.FramesPath + "/", StringComparison.Ordinal)))
        {
            return false;
        }

        string? page = PageOf(path);
        if (page is not null)
        {
            await Html(context).WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        switch (path)
        {
            case FixtureServer.FramesMovedPath:
                {
                    context.Response.StatusCode = 302;
                    context.Response.Headers.Location = FixtureServer.FramesPath;
                    context.Response.Headers.CacheControl = "no-store";
                    return true;
                }

            case FixtureServer.FramesCspPath:
                {
                    HttpResponse response = Html(context);
                    response.Headers.ContentSecurityPolicy = "sandbox allow-scripts";
                    await response.WriteAsync(DocPage("csp"), Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.FramesCspHolderPath:
                {
                    HttpResponse response = Html(context);
                    response.Headers.ContentSecurityPolicy = "sandbox allow-scripts";
                    await response.WriteAsync(CspHolderPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.FramesRaceNewPath:
                {
                    await RaceNewAsync(context).ConfigureAwait(false);
                    return true;
                }

            case FixtureServer.FramesHangPath:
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

    // The HTML of a page of the lab; null for a path that is no page.
    private static string? PageOf(string path)
    {
        return path switch
        {
            FixtureServer.FramesPath => TopPage,
            FixtureServer.FramesNestPath => NestPage,
            FixtureServer.FramesOuterPath => OuterPage,
            FixtureServer.FramesTwicePath => TwicePage,
            FixtureServer.FramesFarPath => FarPage,
            FixtureServer.FramesLatePath => LatePage,
            FixtureServer.FramesSlowPath => SlowPage,
            FixtureServer.FramesRacePath => RacePage,
            FixtureServer.FramesRemountPath => RemountPage,
            FixtureServer.FramesHoldersPath => HoldersPage,
            FixtureServer.FramesHolderPath => HolderPage,
            FixtureServer.FramesScopePath => ScopePage,
            FixtureServer.FramesWalledPath => WalledPage,
            FixtureServer.FramesInheritPath => InheritPage,
            FixtureServer.FramesHashedPath => HashedPage,
            FixtureServer.FramesMovePath => MovePage,
            FixtureServer.FramesMoverPath => MoverPage,
            FixtureServer.FramesElsewherePath => ElsewherePage,
            FixtureServer.FramesNamedPath => NamedPage,
            FixtureServer.FramesRenamePath => RenamePage,
            FixtureServer.FramesBusyPath => BusyPage,
            FixtureServer.FramesBusyDocPath => BusyDocPage,
            FixtureServer.FramesOddPath => OddPage,
            FixtureServer.FramesOddDocPath => OddDocPage,
            FixtureServer.FramesSandboxPath => SandboxPage,
            FixtureServer.FramesSandboxHolderPath => SandboxHolderPage,
            FixtureServer.FramesEmbedsPath => EmbedsPage,
            FixtureServer.FramesBlankHoldersPath => BlankHoldersPage,
            FixtureServer.FramesBlankWriterPath => BlankWriterPage,
            FixtureServer.FramesBlankedPath => BlankedPage,
            FixtureServer.FramesBlankingPath => BlankingPage,
            FixtureServer.FramesTurnPath => TurnPage,
            FixtureServer.FramesTurnerPath => TurnerPage,
            FixtureServer.FramesLiarPath => LiarPage,
            FixtureServer.FramesLiarFramesPath => LiarFramesPage,
            FixtureServer.FramesLiarElementPath => LiarElementPage,
            FixtureServer.FramesLiarBlankPath => LiarBlankPage,
            FixtureServer.FramesUnloadedPath => UnloadedPage,
            FixtureServer.FramesSelfLiePath => SelfLiePage,
            FixtureServer.FramesSelfLiarPath => SelfLiarPage,
            FixtureServer.FramesTickPath => TickPage,
            FixtureServer.FramesTickerPath => TickerPage,
            FixtureServer.FramesFencePath => FencePage,
            FixtureServer.FramesFenceDocPath => FenceDocPage,
            FixtureServer.FramesFencedPath => FencedPage,
            FixtureServer.FramesTripPath => TripPage,
            FixtureServer.FramesTripperPath => TripperPage,
            FixtureServer.FramesTripAwayPath => TripAwayPage,
            _ when path.StartsWith(FixtureServer.FramesDocPath, StringComparison.Ordinal) => DocPage(Name(path[FixtureServer.FramesDocPath.Length..])),
            _ when path.StartsWith(FixtureServer.FramesShellPath, StringComparison.Ordinal) => ShellPage(path[FixtureServer.FramesShellPath.Length..]),
            _ => null,
        };
    }

    // The shell of a stand at its root, /Main?ScreenId=<id>: the page of ShellPage for the id of the query; true when the
    // request was for it and answered (404 for a query without a plain id).
    internal static async Task<bool> HandleMainAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method)
            || !string.Equals(context.Request.Path.Value, FixtureServer.MainShellPath, StringComparison.Ordinal))
        {
            return false;
        }

        string? page = ShellPage(context.Request.Query["ScreenId"].ToString());
        if (page is null)
        {
            context.Response.StatusCode = 404;
            return true;
        }

        await Html(context).WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The shell that shows the screen of the id in iframe#main; null for a text that is no screen id.
    private static string? ShellPage(string id)
    {
        if (id.Length is 0 or > 16 || !id.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)))
        {
            return null;
        }

        return "<!doctype html><html><head><title>frames shell</title></head><body><p id=\"who\">shell</p>" +
            "<button id=\"shell-menu\" type=\"button\">Shell menu</button>" +
            "<button id=\"shell-drop\" type=\"button\">Shell drop</button>" +
            "<iframe id=\"main\" src=\"/Scripts/Screens/" + id + ".html\" style=\"width:900px;height:600px\"></iframe>" +
            "<script>document.getElementById('shell-drop').addEventListener('click',function(){" +
            "setTimeout(function(){document.getElementById('main').remove();},1500);});</script></body></html>";
    }

    // The document of a frame of the given name.
    private static string DocPage(string name)
    {
        return "<!doctype html><html><head><title>frames doc</title></head><body>" +
            "<p id=\"who\">doc " + name + "</p><p id=\"count\">0</p><p id=\"last\">none</p>" +
            "<input id=\"name\" aria-label=\"Doc name\">" +
            "<button id=\"bump\" type=\"button\">Doc bump</button>" +
            "<button id=\"next\" type=\"button\">Next</button>" +
            "<button id=\"away\" type=\"button\">Away</button>" +
            "<button id=\"leave\" type=\"button\">Leave</button>" +
            "<button id=\"push\" type=\"button\">Push</button>" +
            "<button id=\"reload\" type=\"button\">Reload</button>" +
            "<button id=\"go\" type=\"button\">Go</button>" +
            "<button id=\"jump\" type=\"button\">Jump</button>" +
            "<div id=\"box\" style=\"width:123px;height:45px;background:#9c6\"></div>" +
            "<script>(function(){" + CommonScript +
            "on('next',function(){location.href='" + FixtureServer.FramesDocPath + "next';});" +
            "on('away',function(){location.href='http://localhost:'+location.port+'" + FixtureServer.FramesDocPath + "away';});" +
            "on('leave',function(){setTimeout(function(){var f=window.frameElement;if(f){f.remove();}},2000);});" +
            "on('push',function(){parent.history.pushState(null,'','" + FixtureServer.FramesPushedPath + "');});" +
            "on('reload',function(){parent.location.reload();});" +
            "on('go',function(){parent.location.assign('" + FixtureServer.FramesMovedPath + "');});" +
            "on('jump',function(){parent.location.assign('" + FixtureServer.FramesPath + "?jumped');});" +
            "})();</script></body></html>";
    }

    // The start of a document, then nothing for a minute at most, or until the browser goes away.
    private static async Task HangAsync(HttpContext context)
    {
        try
        {
            HttpResponse response = Html(context);
            await response.WriteAsync(HangStart, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMinutes(1), TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The browser went away before the end.
        }

        context.Abort();
    }

    // The new document of the race, held back the time of its query; nothing when the browser went away meanwhile.
    private static async Task RaceNewAsync(HttpContext context)
    {
        try
        {
            await Task.Delay(Hold(context), TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            await Html(context).WriteAsync(RaceNewPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The browser went away before the end.
            context.Abort();
        }
    }

    // The time the query s=<ms> holds the new document of the race back: 0 to MaxHold ms; 0 without a plain number.
    private static TimeSpan Hold(HttpContext context)
    {
        string? text = context.Request.Query["s"];
        bool read = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int ms);
        return TimeSpan.FromMilliseconds(read ? Math.Min(ms, MaxHold) : 0);
    }

    // A name of a document of the lab: letters and digits, at most 16, in lower case; "x" otherwise.
    private static string Name(string value)
    {
        bool plain = value.Length is > 0 and <= 16 && value.All(character => char.IsAsciiLetterOrDigit(character));
        return plain ? value.ToLowerInvariant() : "x";
    }

    // The head of an HTML answer that is never cached.
    private static HttpResponse Html(HttpContext context)
    {
        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        return response;
    }
}
