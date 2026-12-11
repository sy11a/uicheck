using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: CLSCompliant(false)]

namespace Uicheck.Fixture;

/// <summary>
/// The lab page plus a fake Modern UI screen, served by Kestrel on 127.0.0.1 with a free port.
/// </summary>
public sealed partial class FixtureServer : IAsyncDisposable
{
    // The shells carry constant ETags on purpose: a reload revalidates, gets 304 and keeps the old bundle.
    private const string ShellETag = "\"lab-shell-v1\"";
    private const string ScreenETag = "\"lab-screen-v1\"";

    // The placeholder must not be a prefix of the identifier the bundle publishes (window.__BUILD__).
    private const string BuildPlaceholder = "__BUILD_ID__";
    private const string HashPlaceholder = "__BUNDLE_HASH__";

    private const string LoginPrefix = "/__login/";
    private const string LoginCookie = "lab_session";

    /// <summary>
    /// The path a page of the big bodies (/__bigpage, /__hugepage) asks, with a 204 answer, once its fetch has read the
    /// whole body or given it up: from then on the browser has the whole answer. A test counts it in RequestedPaths.
    /// </summary>
    public const string BigBodyCamePath = "/__big-came";

    // The buttons of /__bigpage: 8 MiB + 1 is over the cap of a body, 8 MiB - 1 just under it, 17 000 000 over twice
    // the cap (the memory guard of a body without a length). The page reads the whole body, or the browser stops
    // the download of a body nobody reads and the request never ends; then it asks BigBodyCamePath.
    private const string BigPage =
        "<!doctype html><html><head><title>big lab</title></head><body><h1>big lab</h1>" +
        "<button id=\"over-length\" onclick=\"big('length/8388609')\">Over length</button>" +
        "<button id=\"over-chunked\" onclick=\"big('chunked/8388609')\">Over chunked</button>" +
        "<button id=\"twice-chunked\" onclick=\"big('chunked/17000000')\">Twice chunked</button>" +
        "<button id=\"under-length\" onclick=\"big('length/8388607')\">Under length</button>" +
        "<button id=\"under-chunked\" onclick=\"big('chunked/8388607')\">Under chunked</button>" +
        "<script>function came(){fetch('" + BigBodyCamePath + "');}" +
        "function big(p){fetch('/__big/'+p).then(function(r){return r.arrayBuffer();}).then(came,came);}</script>" +
        "</body></html>";

    // The region of /__settle: idle until the click, then a new text every 25 ms for two seconds, then settled.
    private const string SettlePage =
        "<!doctype html><html><head><title>settle lab</title></head><body><h1>settle lab</h1>" +
        "<button id=\"go\">Go</button><section id=\"late\" aria-label=\"Late\"><p id=\"late-text\">idle</p></section>" +
        "<script>document.getElementById('go').addEventListener('click',function(){var n=0;var t=setInterval(function(){" +
        "n++;var p=document.getElementById('late-text');if(n>=80){clearInterval(t);p.textContent='settled';}" +
        "else{p.textContent='tick '+n;}},25);});</script></body></html>";

    // The page of the net lab: #slow fetches /__slow (answered after SlowDelay with the number of the /__slow
    // requests so far), #drop fetches /__drop (the connection is cut, no answer), #abort fetches /__hold and aborts
    // it in the page after 100 ms, #refused fetches a port of the loopback that refuses connections, #late-abort
    // aborts /__hold after 1.5 s, #cut fetches /__cut (headers, then the connection is cut), #pair fetches /__pair twice
    // at once, the first healthy and the second aborted after 100 ms (#pair-reversed: the failing one first), #long
    // fetches /__long (a string and a number longer than an answer shows them) and reads it. Every URL holds a query
    // with a token: a query never reaches an answer.
    private const string NetPage =
        "<!doctype html><html><head><title>net lab</title></head><body><h1>net lab</h1>" +
        "<button id=\"slow\" onclick=\"fetch('/__slow?token=secret').then(function(r){return r.text();},function(){})\">Slow</button>" +
        "<button id=\"drop\" onclick=\"fetch('/__drop?token=secret').catch(function(){})\">Drop</button>" +
        "<button id=\"abort\" onclick=\"var c=new AbortController();fetch('/__hold?token=secret',{signal:c.signal}).catch(function(){});" +
        "setTimeout(function(){c.abort();},100)\">Abort</button>" +
        "<button id=\"refused\" onclick=\"fetch('http://127.0.0.1:1/__refused?token=secret',{mode:'no-cors'}).catch(function(){})\">Refused</button>" +
        "<button id=\"late-abort\" onclick=\"var c=new AbortController();fetch('/__hold?token=secret',{signal:c.signal}).catch(function(){});" +
        "setTimeout(function(){c.abort();},1500)\">Late abort</button>" +
        "<button id=\"cut\" onclick=\"fetch('/__cut?token=secret').then(function(r){return r.text();}).catch(function(){})\">Cut</button>" +
        "<button id=\"pair\" onclick=\"pair(false)\">Pair</button>" +
        "<button id=\"pair-reversed\" onclick=\"pair(true)\">Pair reversed</button>" +
        "<button id=\"long\" onclick=\"fetch('/__long?token=secret').then(function(r){return r.text();}).catch(function(){})\">Long</button>" +
        "<script>function pair(failFirst){function healthy(){fetch('/__pair?token=secret').then(function(r){return r.text();}).catch(function(){});}" +
        "function failing(){var c=new AbortController();fetch('/__pair?token=secret',{signal:c.signal}).catch(function(){});setTimeout(function(){c.abort();},100);}" +
        "if(failFirst){failing();healthy();}else{healthy();failing();}}</script>" +
        "</body></html>";

    // The page of the trap: the tag of each element with data-fail is read by a getter of the page itself that throws
    // an Error with the text of data-fail. Only a script of the page (the main world) sees the getter.
    private const string TrapPage =
        "<!doctype html><html><head><title>trap lab</title></head><body><h1>trap lab</h1>" +
        "<p id=\"closed\" data-fail=\"closed\">closed</p>" +
        "<p id=\"target\" data-fail=\"Target page, context or browser has been closed\">target</p>" +
        "<p id=\"crashed\" data-fail=\"crashed\">crashed</p>" +
        "<p id=\"neterr\" data-fail=\"net::ERR_CONNECTION_REFUSED at http://127.0.0.1:1/\">neterr</p>" +
        "<p id=\"plain\">plain</p>" +
        "<script>document.querySelectorAll('[data-fail]').forEach(function(e){Object.defineProperty(e,'tagName'," +
        "{get:function(){throw new Error(e.getAttribute('data-fail'));}});});</script>" +
        "</body></html>";

    private readonly WebApplication _app;
    private int _slowCount;

    // The raw route: a Content-Length of 30 digits, which Kestrel refuses to send.
    private readonly RawLengthRoute _raw = new();
    private readonly Lock _lock = new();
    private readonly HashSet<string> _sessions = [with(StringComparer.Ordinal)];
    private readonly RequestRecord _requested = new();
    private int _sessionCounter;
    private string _build = "b1";
    private int _counter = 1;
    private string? _pinnedBuild;
    private bool _saveBroken;
    private int _flakyCount;
    private long _screenBuildDelayTicks = TimeSpan.FromMilliseconds(1500).Ticks;
    private readonly FaultSwitches _faults;

    private FixtureServer(WebApplication app)
    {
        _app = app;
        _faults = new FaultSwitches(this);
        BaseAddress = new Uri("http://127.0.0.1:0");
    }

    public Uri BaseAddress { get; private set; }

    /// <summary>
    /// The time /__slow takes before it answers.
    /// </summary>
    public static TimeSpan SlowDelay { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The time /__cut takes before it sends its headers and the start of its body.
    /// </summary>
    public static TimeSpan CutHeadersDelay { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The time /__cut waits after its headers before it cuts the connection.
    /// </summary>
    public static TimeSpan CutDelay { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The text of the string at <c>text</c> in the body of /__long: 100 characters, longer than an answer shows.
    /// </summary>
    public static string LongText { get; } = new('a', 100);

    /// <summary>
    /// The digits of the number at <c>big</c> in the body of /__long: 100 digits, longer than an answer shows.
    /// </summary>
    public static string LongNumber { get; } = string.Concat(Enumerable.Repeat("1234567890", 10));

    // The body of /__long: a string and a number longer than an answer shows them.
    private static string LongBody => "{\"text\":\"" + LongText + "\",\"big\":" + LongNumber + "}";

    /// <summary>
    /// The time /__pair takes before it answers.
    /// </summary>
    public static TimeSpan PairDelay { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The paths of the requests the server has answered so far, in the order they came.
    /// </summary>
    public IReadOnlyList<string> RequestedPaths => _requested.Paths;

    /// <summary>
    /// The requests the server has answered so far, in the order they came, each with its connection, its place on that
    /// connection (1: the first) and the click header a toolbar post carries.
    /// </summary>
    public IReadOnlyList<FixtureRequest> RequestLog => _requested.Requests;

    /// <summary>
    /// Empties RequestedPaths and RequestLog: from now on they hold the requests that come after. The place of a request
    /// on its connection still counts the ones before.
    /// </summary>
    public void ClearRequestLog() => _requested.Clear();

    /// <summary>
    /// The time a loading screen (LD301000, VD301000) takes to build itself after its page loaded: the splash shows
    /// until then, the empty containers come at half of it. 1.5 s unless a test sets it; a page holds the delay it was
    /// served with.
    /// </summary>
    public TimeSpan ScreenBuildDelay
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref _screenBuildDelayTicks));
        set => Interlocked.Exchange(ref _screenBuildDelayTicks, value.Ticks);
    }

    /// <summary>
    /// How many of the first requests of /__flaky are cut (the connection dropped, no answer) before it answers: 1.
    /// </summary>
    public int FlakyDrops { get; set; } = 1;

    /// <summary>
    /// When true, the requests of /__flaky after the cut ones are held as /__hold holds them (no answer for a minute,
    /// until the client goes away) instead of answered: a site whose first connection drops and whose next page does
    /// not come in time. False unless a test sets it.
    /// </summary>
    public bool FlakyHolds { get; set; }

    public string Build
    {
        get
        {
            lock (_lock)
            {
                return _build;
            }
        }
    }

    /// <summary>
    /// The login sessions of the site, copied under its lock: a site started again on the same
    /// address with them keeps its logins.
    /// </summary>
    public IReadOnlyList<string> LoginSessions
    {
        get
        {
            lock (_lock)
            {
                return [.. _sessions];
            }
        }
    }

    /// <summary>
    /// Starts the site on the given port of 127.0.0.1 (0: a free port) with the login sessions given (none for a fresh site).
    /// </summary>
    public static async Task<FixtureServer> StartAsync(int port, IEnumerable<string> sessions, CancellationToken ct)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));
        _ = builder.Logging.ClearProviders();
        WebApplication app = builder.Build();

        FixtureServer server = new(app);
        foreach (string token in sessions)
        {
            _ = server._sessions.Add(token);
        }

        app.Run(async context =>
        {
            server._requested.Add(context);

            if (await server._raw.TryServePageAsync(context).ConfigureAwait(false))
            {
                return;
            }

            // A screen itself, the URL the acuui layer opens: /Scripts/Screens/<id>.html serves what
            // /screen/<id> serves, its query kept. RequestedPaths holds the path as it came.
            ScreenPagePath(context);

            if (await server._faults.HandleAsync(context).ConfigureAwait(false)
                || await server.HandleLoadingScreenAsync(context).ConfigureAwait(false)
                || await server.HandleNetLabAsync(context).ConfigureAwait(false)
                || await HandleQueryDropAsync(context).ConfigureAwait(false)
                || await HandleKeysAsync(context).ConfigureAwait(false)
                || await PageLabs.HandleAsync(context, server.ServesMainShell).ConfigureAwait(false)
                || await server.HandleNavLabAsync(context).ConfigureAwait(false))
            {
                return;
            }

            await server.HandleAsync(context).ConfigureAwait(false);
        });
        await app.StartAsync(ct).ConfigureAwait(false);

        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server.BaseAddress = new Uri(address);
        return server;
    }

    /// <summary>
    /// Ends every login session of the login area: a cookie that was valid is refused from now on.
    /// </summary>
    public void InvalidateLoginSessions()
    {
        lock (_lock)
        {
            _sessions.Clear();
        }
    }

    // The login area: /__login/auto signs in by itself (a cookie and a redirect), /__login/home shows
    // #signed-in only to a valid cookie, /__login/invalidate ends every session.
    private async Task HandleLoginAsync(HttpContext context, string path)
    {
        if (path is LoginPrefix + "auto")
        {
            string token;
            lock (_lock)
            {
                _sessionCounter++;
                token = "lab-session-" + _sessionCounter.ToString(CultureInfo.InvariantCulture);
                _ = _sessions.Add(token);
            }

            // A new login ends a lost login (LoseLoginAsync).
            _faults.NewLogin();

            context.Response.Cookies.Append(LoginCookie, token, new CookieOptions { HttpOnly = true, Path = "/", SameSite = SameSiteMode.Lax });
            context.Response.Redirect(LoginPrefix + "home");
            return;
        }

        if (path is LoginPrefix + "invalidate")
        {
            InvalidateLoginSessions();
            await Respond(context, 200, "text/plain; charset=utf-8", "no-store").WriteAsync("invalidated", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (path is LoginPrefix + "home")
        {
            string? cookie = context.Request.Cookies[LoginCookie];
            bool valid;
            lock (_lock)
            {
                valid = cookie is not null && _sessions.Contains(cookie);
            }

            string body = "<!doctype html><html><head><title>login lab</title></head><body><h1>login lab</h1>" +
                (valid ? "<div id=\"signed-in\">signed in</div>" : "<div id=\"signed-out\">signed out</div>") +
                "</body></html>";
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await Respond(context, 404, "text/plain; charset=utf-8").WriteAsync("not found", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
    }

    // Tells whether the request carries the cookie of a valid login session.
    internal bool SignedIn(HttpContext context)
    {
        string? cookie = context.Request.Cookies[LoginCookie];
        lock (_lock)
        {
            return cookie is not null && _sessions.Contains(cookie);
        }
    }

    public Task DeployAsync()
    {
        _ = NextBuild();
        return Task.CompletedTask;
    }

    /// <summary>
    /// A cache in front of the server that was not reset after a front-end rebuild: the shells as they are now
    /// are pinned, then the build moves on. A shell GET without Cache-Control no-cache or no-store answers the
    /// pinned body, one with it answers the current build. Returns the new build and the pinned one.
    /// </summary>
    public Task<(string Build, string Pinned)> PinShellAsync()
    {
        lock (_lock)
        {
            _pinnedBuild ??= _build;
            string pinned = _pinnedBuild;
            _counter++;
            _build = "b" + _counter.ToString(CultureInfo.InvariantCulture);
            return Task.FromResult((_build, pinned));
        }
    }

    /// <summary>
    /// From now on both save routes answer 500 with {"status":"Error"}.
    /// </summary>
    public Task BreakSaveAsync()
    {
        lock (_lock)
        {
            _saveBroken = true;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Unpins the shells, repairs the save and turns every fault switch off (FixtureServer.Faults); the build and the
    /// login sessions stay where they are.
    /// </summary>
    public Task ResetSwitchesAsync()
    {
        lock (_lock)
        {
            _pinnedBuild = null;
            _saveBroken = false;
        }

        _faults.Reset();

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _raw.Dispose();
        await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    [GeneratedRegex(@"^/Scripts/Screens/(?<id>[A-Z0-9]+)\.(?<hash>[0-9a-f]+)\.bundle\.js$", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex BundlePath { get; }

    [GeneratedRegex(@"^/Scripts/Screens/(?<id>[A-Z0-9]+)\.html$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ScreenPage { get; }

    // The page of a screen at the root, /Scripts/Screens/<id>.html, goes on as /screen/<id>, the route of every screen
    // of the lab; the old /screen/<id> stays for the records and tests that open it.
    private static void ScreenPagePath(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return;
        }

        Match page = ScreenPage.Match(context.Request.Path.Value ?? "/");
        if (!page.Success)
        {
            return;
        }

        context.Request.Path = "/screen/" + page.Groups["id"].Value;
    }

    [GeneratedRegex(@"^/__big/(?<kind>length|chunked)/(?<bytes>[0-9]{2,8})$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex BigBodyPath { get; }

    // The pages of the parked helpers: /__bigpage fetches a JSON body just over or just under 8 MB, with a
    // Content-Length or chunked; /__big/<length|chunked>/<bytes> serves it; BigBodyCamePath answers 204; /__settle
    // ticks a region for two seconds after a click and then stops on "settled"; /__bigtree holds a region of more than
    // 1 MB of text.
    private static async Task<bool> HandleParkedPagesAsync(HttpContext context, string path)
    {
        string? page = path switch
        {
            "/__bigpage" => BigPage,
            "/__settle" => SettlePage,
            "/__bigtree" => "<!doctype html><html><head><title>bigtree lab</title></head><body><h1>bigtree lab</h1>" +
                "<main id=\"bigtext\"><p>" + string.Concat(Enumerable.Repeat("word ", 220_000)) + "</p></main></body></html>",
            _ => null,
        };
        if (page is not null)
        {
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (path is BigBodyCamePath)
        {
            context.Response.StatusCode = 204;
            return true;
        }

        Match big = BigBodyPath.Match(path);
        if (!big.Success)
        {
            return false;
        }

        int bytes = int.Parse(big.Groups["bytes"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        await WriteBigBodyAsync(context, bytes, chunked: big.Groups["kind"].Value is "chunked").ConfigureAwait(false);
        return true;
    }

    // Exactly that many bytes of JSON whose status is "Big": with a Content-Length, or in flushed pieces without one,
    // which Kestrel sends chunked.
    private static async Task WriteBigBodyAsync(HttpContext context, int bytes, bool chunked)
    {
        byte[] head = Encoding.ASCII.GetBytes("{\"status\":\"Big\",\"pad\":\"");
        byte[] tail = Encoding.ASCII.GetBytes("\"}");
        byte[] body = new byte[Math.Max(bytes, head.Length + tail.Length)];
        head.CopyTo(body, 0);
        body.AsSpan(head.Length, body.Length - head.Length - tail.Length).Fill((byte)'x');
        tail.CopyTo(body, body.Length - tail.Length);

        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "application/json";
        response.Headers.CacheControl = "no-store";
        if (!chunked)
        {
            response.ContentLength = body.Length;
            await response.Body.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        const int piece = 64 * 1024;
        for (int offset = 0; offset < body.Length; offset += piece)
        {
            await response.Body.WriteAsync(body.AsMemory(offset, Math.Min(piece, body.Length - offset)), context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
        }
    }

    // The head of a text answer: the status, the type and the optional cache and etag headers.
    private static HttpResponse Respond(HttpContext context, int status, string contentType, string? cacheControl = null, string? etag = null)
    {
        HttpResponse response = context.Response;
        response.StatusCode = status;
        response.ContentType = contentType;
        if (cacheControl is not null)
        {
            response.Headers.CacheControl = cacheControl;
        }

        if (etag is not null)
        {
            response.Headers.ETag = etag;
        }

        return response;
    }

    // A shell the browser holds already: 304 with the cache and etag headers, and true.
    private static bool NotModified(HttpContext context, string etag)
    {
        if (context.Request.Headers.IfNoneMatch.ToString() != etag)
        {
            return false;
        }

        context.Response.StatusCode = 304;
        context.Response.Headers.CacheControl = "max-age=600";
        context.Response.Headers.ETag = etag;
        return true;
    }

    private string NextBuild()
    {
        lock (_lock)
        {
            _counter++;
            _build = "b" + _counter.ToString(CultureInfo.InvariantCulture);
            return _build;
        }
    }

    // The request body as text, or null when it is longer than maxBytes.
    internal static async Task<string?> ReadBoundedBodyAsync(HttpContext context, int maxBytes)
    {
        if (context.Request.ContentLength > maxBytes)
        {
            return null;
        }

        byte[] buffer = new byte[maxBytes + 1];
        int length = 0;
        int read;
        while (length < buffer.Length &&
            (read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), context.RequestAborted).ConfigureAwait(false)) > 0)
        {
            length += read;
        }

        return length > maxBytes ? null : Encoding.UTF8.GetString(buffer, 0, length);
    }

    // /api/save ignores the body; the SO301500 route echoes the posted edits of its fields (LargeScreen.SaveFor).
    private static async Task HandleSaveAsync(HttpContext context, string path, string build)
    {
        int status = 200;
        string json;
        if (path is LargeScreen.SaveRoute)
        {
            string? body = await ReadBoundedBodyAsync(context, LargeScreen.MaxSaveBodyBytes).ConfigureAwait(false);
            (status, json) = body is null ? (413, "{\"status\":\"Error\"}") : LargeScreen.SaveFor(body);
        }
        else
        {
            json = LabData.SavePayload(build);
        }

        await Respond(context, status, "application/json", "no-store").WriteAsync(json, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
    }

    private async Task HandleAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "/";
        string build;
        string? pinned;
        bool saveBroken;
        lock (_lock)
        {
            build = _build;
            pinned = _pinnedBuild;
            saveBroken = _saveBroken;
        }

        if (HttpMethods.IsGet(context.Request.Method))
        {
            if (path.StartsWith(LoginPrefix, StringComparison.Ordinal))
            {
                await HandleLoginAsync(context, path).ConfigureAwait(false);
                return;
            }

            string cacheControl = context.Request.Headers.CacheControl.ToString();
            bool bypass = cacheControl.Contains("no-cache", StringComparison.OrdinalIgnoreCase) ||
                cacheControl.Contains("no-store", StringComparison.OrdinalIgnoreCase);
            await HandleGetAsync(context, path, build, bypass ? build : pinned ?? build).ConfigureAwait(false);
            return;
        }

        if (HttpMethods.IsPost(context.Request.Method))
        {
            if (await HandleSwitchAsync(context, path, saveBroken).ConfigureAwait(false))
            {
                return;
            }

            if (path is "/api/save" or LargeScreen.SaveRoute)
            {
                await HandleSaveAsync(context, path, build).ConfigureAwait(false);
                return;
            }

            if (path is "/__deploy")
            {
                await Respond(context, 200, "application/json", "no-store").WriteAsync("{\"build\":\"" + NextBuild() + "\"}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            const string prefix = "/api/screen/";
            const string suffix = "/save";
            if (path.StartsWith(prefix, StringComparison.Ordinal) && path.EndsWith(suffix, StringComparison.Ordinal))
            {
                ScreenDef? screen = LabData.FindScreen(path[prefix.Length..^suffix.Length]);
                if (screen is not null)
                {
                    await Respond(context, 200, "application/json", "no-store").WriteAsync(screen.SavePayload(), Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return;
                }
            }
        }

        await Respond(context, 404, "text/plain; charset=utf-8").WriteAsync("not found", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
    }

    // The screens of their own classes (SideScreens): the loading screens, at the root and in the virtual directory,
    // and the screen with real-shaped actions with the routes its toolbar posts to.
    private async Task<bool> HandleLoadingScreenAsync(HttpContext context)
    {
        if (_faults.ServeSideScreen(context.Request.Method, context.Request.Path.Value ?? "/", RequestRecord.IsPageLoad(context.Request), ScreenBuildDelay)
            is not (int status, string body, string contentType))
        {
            return false;
        }

        await Respond(context, status, contentType, "no-store").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The net lab: its page, /__slow that answers {"n":<number of the /__slow requests so far>} after SlowDelay,
    // /__hold that answers after a minute unless the page aborts it first, /__drop that cuts the connection, /__pair that
    // answers {"ok":1} after PairDelay, /__cut that cuts the connection after its headers, and the trap page.
    private async Task<bool> HandleNetLabAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        switch (context.Request.Path.Value)
        {
            case "/__netpage":
                {
                    await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(NetPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case "/__slow":
                {
                    int n = Interlocked.Increment(ref _slowCount);
                    try
                    {
                        await Task.Delay(SlowDelay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
                        string body = "{\"n\":" + n.ToString(CultureInfo.InvariantCulture) + "}";

                        // A length, so the body is not chunked: the size the browser reports is the size of the body.
                        context.Response.ContentLength = Encoding.UTF8.GetByteCount(body);
                        await Respond(context, 200, "application/json", "no-store").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // The page went away before the answer.
                    }

                    return true;
                }

            case "/__hold":
                {
                    await HoldAsync(context).ConfigureAwait(false);
                    return true;
                }

            case "/__drop":
                {
                    context.Abort();
                    return true;
                }

            default:
                {
                    return await HandleCutLabAsync(context).ConfigureAwait(false);
                }
        }
    }

    // /__hold: the answer comes after a minute, unless the client goes away first.
    private static async Task HoldAsync(HttpContext context)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            await Respond(context, 200, "application/json", "no-store").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The page aborted the request: nobody reads an answer.
        }
    }

    // /__flaky: a site that has just started. The first FlakyDrops requests are cut (the connection dropped, and true),
    // the later ones are answered (held, when FlakyHolds is set).
    private bool FlakyDropped(HttpContext context)
    {
        if (Interlocked.Increment(ref _flakyCount) > FlakyDrops)
        {
            return false;
        }

        context.Abort();
        return true;
    }

    // The rest of the net lab: /__trap, /__pair, /__flaky, /__cut and /__long.
    private async Task<bool> HandleCutLabAsync(HttpContext context)
    {
        switch (context.Request.Path.Value)
        {
            case "/__trap":
                {
                    await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(TrapPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case "/__pair":
                {
                    try
                    {
                        await Task.Delay(PairDelay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
                        const string body = "{\"ok\":1}";
                        context.Response.ContentLength = body.Length;
                        await Respond(context, 200, "application/json", "no-store").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // The page aborted the request: nobody reads an answer.
                    }

                    return true;
                }

            case "/__flaky":
                {
                    if (FlakyDropped(context))
                    {
                        return true;
                    }

                    if (FlakyHolds)
                    {
                        await HoldAsync(context).ConfigureAwait(false);
                    }
                    else
                    {
                        await Respond(context, 200, "text/html; charset=utf-8", "no-store")
                            .WriteAsync("<!doctype html><html><head><title>flaky</title></head><body><h1 id=\"up\">up</h1></body></html>", Encoding.UTF8, context.RequestAborted)
                            .ConfigureAwait(false);
                    }

                    return true;
                }

            case "/__cut":
                {
                    await CutAsync(context).ConfigureAwait(false);
                    return true;
                }

            default:
                {
                    return context.Request.Path.Value is "/__long" && await LongAsync(context).ConfigureAwait(false);
                }
        }
    }

    // /__long: a string and a number longer than an answer shows them, with a length, so the body is not chunked.
    private static async Task<bool> LongAsync(HttpContext context)
    {
        context.Response.ContentLength = Encoding.UTF8.GetByteCount(LongBody);
        await Respond(context, 200, "application/json", "no-store").WriteAsync(LongBody, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // /__cut: after CutHeadersDelay the headers (a length of 64) and the first bytes of the body go out, and CutDelay
    // later the connection is cut: the request had its response, then it fails.
    private static async Task CutAsync(HttpContext context)
    {
        try
        {
            await Task.Delay(CutHeadersDelay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            HttpResponse response = context.Response;
            response.StatusCode = 200;
            response.ContentType = "application/json";
            response.Headers.CacheControl = "no-store";
            response.ContentLength = 64;
            await response.Body.WriteAsync(Encoding.UTF8.GetBytes("{\"a\":\"part"), context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            await Task.Delay(CutDelay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The page went away first.
        }

        context.Abort();
    }

    // The switches: /__stale, /__break-save, /__reset, the fault switches (FixtureServer.Faults), and the 500 of a broken
    // save on both save routes.
    private async Task<bool> HandleSwitchAsync(HttpContext context, string path, bool saveBroken)
    {
        if (await _faults.HandleSwitchAsync(context, path).ConfigureAwait(false))
        {
            return true;
        }

        if (path is "/__stale")
        {
            (string newBuild, string pinned) = await PinShellAsync().ConfigureAwait(false);
            await Respond(context, 200, "application/json", "no-store").WriteAsync("{\"build\":\"" + newBuild + "\",\"pinned\":\"" + pinned + "\"}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (path is "/__break-save" or "/__reset")
        {
            await (path is "/__reset" ? ResetSwitchesAsync() : BreakSaveAsync()).ConfigureAwait(false);
            await Respond(context, 200, "application/json", "no-store").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        bool isSave = path is "/api/save" or LargeScreen.SaveRoute ||
            (path.StartsWith("/api/screen/", StringComparison.Ordinal) && path.EndsWith("/save", StringComparison.Ordinal) &&
                LabData.FindScreen(path["/api/screen/".Length..^"/save".Length]) is not null);
        if (!saveBroken || !isSave)
        {
            return false;
        }

        await Respond(context, 500, "application/json", "no-store").WriteAsync("{\"status\":\"Error\"}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static async Task HandleGetAsync(HttpContext context, string path, string build, string shellBuild)
    {
        if (path is "/" or "/index.html")
        {
            if (!NotModified(context, ShellETag))
            {
                await Respond(context, 200, "text/html; charset=utf-8", "max-age=600", ShellETag)
                    .WriteAsync(ShellHtml(shellBuild), Encoding.UTF8, context.RequestAborted)
                    .ConfigureAwait(false);
            }
            return;
        }

        if (path is "/__build")
        {
            await Respond(context, 200, "application/json", "no-store").WriteAsync("{\"build\":\"" + build + "\"}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (path is "/__errors")
        {
            // A page that logs one console error and throws one page error, for the errors check.
            const string errorPage = "<!doctype html><html><head><title>errors lab</title></head><body><h1>errors lab</h1>" +
                "<script>console.error('lab-console-error');setTimeout(function(){throw new Error('lab-page-error');},0);</script>" +
                "</body></html>";
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(errorPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (path is "/__controls")
        {
            // A page with a select and a checkbox: the lab page has neither.
            const string controlsPage = "<!doctype html><html><head><title>controls lab</title></head><body><h1>controls lab</h1>" +
                "<label for=\"pick\">Pick</label><select id=\"pick\"><option value=\"a\">Alpha</option><option value=\"b\">Beta</option></select>" +
                "<label><input id=\"agree\" type=\"checkbox\"> Agree</label></body></html>";
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(controlsPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (path is "/__no-content")
        {
            // A 204: the browser aborts the navigation (net::ERR_ABORTED) and commits no error page.
            context.Response.StatusCode = 204;
            return;
        }

        if (await HandleParkedPagesAsync(context, path).ConfigureAwait(false))
        {
            return;
        }

        if (path is "/favicon.ico")
        {
            context.Response.ContentType = "image/png";
            context.Response.Headers.CacheControl = "public, max-age=86400";
            await context.Response.Body.WriteAsync(LabData.FaviconPng, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await HandleGetPrefixedAsync(context, path, shellBuild).ConfigureAwait(false);
    }

    // The lab page shell of the given build, with its nav links and grid rows.
    private static string ShellHtml(string shellBuild)
    {
        return LabData.Resource("index.html")
            .Replace(BuildPlaceholder, shellBuild, StringComparison.Ordinal)
            .Replace("<!--NAV_LINKS-->", LabData.NavLinks(), StringComparison.Ordinal)
            .Replace("<!--GRID_ROWS-->", LabData.GridRows(), StringComparison.Ordinal);
    }

    private static async Task HandleGetPrefixedAsync(HttpContext context, string path, string build)
    {
        const string appPrefix = "/static/app.";
        if (path.StartsWith(appPrefix, StringComparison.Ordinal) && path.EndsWith(".js", StringComparison.Ordinal))
        {
            string id = path[appPrefix.Length..^".js".Length];
            string js = LabData.Resource("app.js").Replace(BuildPlaceholder, id, StringComparison.Ordinal);
            await Respond(context, 200, "text/javascript; charset=utf-8", "public, max-age=31536000, immutable").WriteAsync(js, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (await HandleEdgeScreensAsync(context, path).ConfigureAwait(false)
            || await HandleWordScreensAsync(context, path).ConfigureAwait(false)
            || await HandleLargeScreenAsync(context, path, build).ConfigureAwait(false))
        {
            return;
        }

        const string wrappers = "/ui/wrappers/";
        if (path.StartsWith(wrappers, StringComparison.Ordinal))
        {
            ScreenDef? screen = LabData.FindScreen(path[wrappers.Length..]);
            if (screen is null)
            {
                await Respond(context, 404, "text/plain; charset=utf-8").WriteAsync("not found", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await Respond(context, 200, "application/json", "no-store").WriteAsync(screen.WrapperJson(), Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        const string screenPrefix = "/screen/";
        if (path.StartsWith(screenPrefix, StringComparison.Ordinal))
        {
            ScreenDef? screen = LabData.FindScreen(path[screenPrefix.Length..]);
            if (screen is null)
            {
                await Respond(context, 404, "text/plain; charset=utf-8").WriteAsync("not found", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (!NotModified(context, ScreenETag))
            {
                await Respond(context, 200, "text/html; charset=utf-8", "max-age=600", ScreenETag)
                    .WriteAsync(screen.PageHtml(build), Encoding.UTF8, context.RequestAborted)
                    .ConfigureAwait(false);
            }
            return;
        }

        Match bundle = BundlePath.Match(path);
        if (bundle.Success && (LabData.FindScreen(bundle.Groups["id"].Value) is not null || bundle.Groups["id"].Value is LargeScreen.Id))
        {
            // Any hash is served, so a page holding an old bundle url keeps running the old bundle.
            string js = LabData.Resource("screen.bundle.js").Replace(HashPlaceholder, bundle.Groups["hash"].Value, StringComparison.Ordinal);
            await Respond(context, 200, "text/javascript; charset=utf-8", "public, max-age=31536000, immutable").WriteAsync(js, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await Respond(context, 404, "text/plain; charset=utf-8").WriteAsync("not found", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
    }

    // Edge screens of the wrapper fetch: NOWRAP01 has no wrapper (404), REDIR001 redirects its wrapper
    // to the wrapper of a real screen (another path), BIGWRAP1 serves a wrapper above 4 MB.
    private static async Task<bool> HandleEdgeScreensAsync(HttpContext context, string path)
    {
        if (path is "/screen/NOWRAP01" or "/screen/REDIR001" or "/screen/BIGWRAP1")
        {
            const string edgePage = "<!doctype html><html><head><title>edge lab</title></head><body><h1>edge lab</h1>" +
                "<p>Lonelytext</p></body></html>";
            await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(edgePage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (path is "/ui/wrappers/REDIR001")
        {
            context.Response.Redirect("/ui/wrappers/SO301000");
            return true;
        }

        if (path is not "/ui/wrappers/BIGWRAP1")
        {
            return false;
        }

        string padding = new('x', 5 * 1024 * 1024);
        await Respond(context, 200, "application/json", "no-store").WriteAsync("{\"containers\":[],\"pad\":\"" + padding + "\"}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The Acumatica-sized screen SO301500 (LargeScreen): its page is a shell like the other screens, its wrapper
    // lists every container of the page. Its save route and bundle go with the others.
    private static async Task<bool> HandleLargeScreenAsync(HttpContext context, string path, string build)
    {
        if (path is LargeScreen.PagePath)
        {
            if (!NotModified(context, ScreenETag))
            {
                await Respond(context, 200, "text/html; charset=utf-8", "max-age=600", ScreenETag)
                    .WriteAsync(LargeScreen.PageHtml(build), Encoding.UTF8, context.RequestAborted)
                    .ConfigureAwait(false);
            }
            return true;
        }

        if (path is not LargeScreen.WrapperPath)
        {
            return false;
        }

        await Respond(context, 200, "application/json", "no-store").WriteAsync(LargeScreen.WrapperJson(), Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The word screen: the wrapper of SO301000 (its grid view Details), on a page with three rows of that
    // grid where the word Details shows once as text (WORDS001), so a find by the core would match it.
    private static async Task<bool> HandleWordScreensAsync(HttpContext context, string path)
    {
        const string Id = "WORDS001";
        if (path == "/ui/wrappers/" + Id)
        {
            string wrapper = LabData.FindScreen("SO301000")!.WrapperJson();
            await Respond(context, 200, "application/json", "no-store").WriteAsync(wrapper, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (path != "/screen/" + Id)
        {
            return false;
        }

        const string Page = "<!doctype html><html><head><title>words lab</title></head><body><h2>Details</h2>" +
            "<table id=\"grid-Details\"><tbody><tr><td>r1</td></tr><tr><td>r2</td></tr><tr><td>r3</td></tr></tbody></table>" +
            "</body></html>";
        await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(Page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
