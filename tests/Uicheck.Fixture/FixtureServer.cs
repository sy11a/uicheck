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

    private readonly WebApplication _app;
    private readonly Lock _lock = new();
    private readonly HashSet<string> _sessions = new(StringComparer.Ordinal);
    private readonly List<string> _requested = [];
    private int _sessionCounter;
    private string _build = "b1";
    private int _counter = 1;
    private string? _pinnedBuild;
    private bool _saveBroken;

    private FixtureServer(WebApplication app)
    {
        _app = app;
        BaseAddress = new Uri("http://127.0.0.1:0");
    }

    public Uri BaseAddress { get; private set; }

    /// <summary>
    /// The paths of the requests the server has answered so far, in the order they came.
    /// </summary>
    public IReadOnlyList<string> RequestedPaths
    {
        get
        {
            lock (_lock)
            {
                return [.. _requested];
            }
        }
    }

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

    public static async Task<FixtureServer> StartAsync(CancellationToken ct = default) =>
        await StartAsync(0, [], ct).ConfigureAwait(false);

    /// <summary>
    /// Starts the site again on the address of a stopped one, with its login sessions: the
    /// site that went down and came back.
    /// </summary>
    /// <param name="previous">The stopped site.</param>
    /// <param name="ct">The token that stops the start.</param>
    /// <returns>The new site.</returns>
    public static async Task<FixtureServer> RestartAsync(FixtureServer previous, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(previous);
        string[] sessions;
        lock (previous._lock)
        {
            sessions = [.. previous._sessions];
        }

        return await StartAsync(previous.BaseAddress.Port, sessions, ct).ConfigureAwait(false);
    }

    private static async Task<FixtureServer> StartAsync(int port, string[] sessions, CancellationToken ct)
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
            lock (server._lock)
            {
                server._requested.Add(context.Request.Path.Value ?? "/");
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

            context.Response.Cookies.Append(LoginCookie, token, new CookieOptions { HttpOnly = true, Path = "/", SameSite = SameSiteMode.Lax });
            context.Response.Redirect(LoginPrefix + "home");
            return;
        }

        if (path is LoginPrefix + "invalidate")
        {
            InvalidateLoginSessions();
            await WriteTextAsync(context, 200, "invalidated", "text/plain; charset=utf-8", "no-store").ConfigureAwait(false);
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
            await WriteTextAsync(context, 200, body, "text/html; charset=utf-8", "no-store").ConfigureAwait(false);
            return;
        }

        await NotFoundAsync(context).ConfigureAwait(false);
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
    /// Unpins the shells and repairs the save; the build stays where it is.
    /// </summary>
    public Task ResetSwitchesAsync()
    {
        lock (_lock)
        {
            _pinnedBuild = null;
            _saveBroken = false;
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    [GeneratedRegex(@"^/Scripts/Screens/(?<id>[A-Z0-9]+)\.(?<hash>[0-9a-f]+)\.bundle\.js$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BundlePath { get; }

    private static async Task WriteTextAsync(HttpContext context, int status, string body, string contentType, string? cacheControl = null, string? etag = null)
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

        await response.WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task NotFoundAsync(HttpContext context) =>
        await WriteTextAsync(context, 404, "not found", "text/plain; charset=utf-8").ConfigureAwait(false);

    private static async Task ShellAsync(HttpContext context, string etag, string body)
    {
        if (context.Request.Headers.IfNoneMatch.ToString() == etag)
        {
            context.Response.StatusCode = 304;
            context.Response.Headers.CacheControl = "max-age=600";
            context.Response.Headers.ETag = etag;
            return;
        }

        await WriteTextAsync(context, 200, body, "text/html; charset=utf-8", "max-age=600", etag).ConfigureAwait(false);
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

            if (path is "/api/save")
            {
                await WriteTextAsync(context, 200, LabData.SavePayload(build), "application/json", "no-store").ConfigureAwait(false);
                return;
            }

            if (path is "/__deploy")
            {
                await WriteTextAsync(context, 200, "{\"build\":\"" + NextBuild() + "\"}", "application/json", "no-store").ConfigureAwait(false);
                return;
            }

            const string prefix = "/api/screen/";
            const string suffix = "/save";
            if (path.StartsWith(prefix, StringComparison.Ordinal) && path.EndsWith(suffix, StringComparison.Ordinal))
            {
                ScreenDef? screen = LabData.FindScreen(path[prefix.Length..^suffix.Length]);
                if (screen is not null)
                {
                    await WriteTextAsync(context, 200, screen.SavePayload(), "application/json", "no-store").ConfigureAwait(false);
                    return;
                }
            }
        }

        await NotFoundAsync(context).ConfigureAwait(false);
    }

    // The switches: /__stale, /__break-save, /__reset, and the 500 of a broken save on both save routes.
    private async Task<bool> HandleSwitchAsync(HttpContext context, string path, bool saveBroken)
    {
        if (path is "/__stale")
        {
            (string newBuild, string pinned) = await PinShellAsync().ConfigureAwait(false);
            await WriteTextAsync(context, 200, "{\"build\":\"" + newBuild + "\",\"pinned\":\"" + pinned + "\"}", "application/json", "no-store").ConfigureAwait(false);
            return true;
        }

        if (path is "/__break-save" or "/__reset")
        {
            await (path is "/__reset" ? ResetSwitchesAsync() : BreakSaveAsync()).ConfigureAwait(false);
            await WriteTextAsync(context, 200, "{}", "application/json", "no-store").ConfigureAwait(false);
            return true;
        }

        bool isSave = path is "/api/save" ||
            (path.StartsWith("/api/screen/", StringComparison.Ordinal) && path.EndsWith("/save", StringComparison.Ordinal) &&
                LabData.FindScreen(path["/api/screen/".Length..^"/save".Length]) is not null);
        if (!saveBroken || !isSave)
        {
            return false;
        }

        await WriteTextAsync(context, 500, "{\"status\":\"Error\"}", "application/json", "no-store").ConfigureAwait(false);
        return true;
    }

    private static async Task HandleGetAsync(HttpContext context, string path, string build, string shellBuild)
    {
        if (path is "/" or "/index.html")
        {
            string html = LabData.Resource("index.html")
                .Replace(BuildPlaceholder, shellBuild, StringComparison.Ordinal)
                .Replace("<!--NAV_LINKS-->", LabData.NavLinks(), StringComparison.Ordinal)
                .Replace("<!--GRID_ROWS-->", LabData.GridRows(), StringComparison.Ordinal);
            await ShellAsync(context, ShellETag, html).ConfigureAwait(false);
            return;
        }

        if (path is "/__build")
        {
            await WriteTextAsync(context, 200, "{\"build\":\"" + build + "\"}", "application/json", "no-store").ConfigureAwait(false);
            return;
        }

        if (path is "/__errors")
        {
            // A page that logs one console error and throws one page error, for the errors check.
            const string errorPage = "<!doctype html><html><head><title>errors lab</title></head><body><h1>errors lab</h1>" +
                "<script>console.error('lab-console-error');setTimeout(function(){throw new Error('lab-page-error');},0);</script>" +
                "</body></html>";
            await WriteTextAsync(context, 200, errorPage, "text/html; charset=utf-8", "no-store").ConfigureAwait(false);
            return;
        }

        if (path is "/__controls")
        {
            // A page with a select and a checkbox: the lab page has neither.
            const string controlsPage = "<!doctype html><html><head><title>controls lab</title></head><body><h1>controls lab</h1>" +
                "<label for=\"pick\">Pick</label><select id=\"pick\"><option value=\"a\">Alpha</option><option value=\"b\">Beta</option></select>" +
                "<label><input id=\"agree\" type=\"checkbox\"> Agree</label></body></html>";
            await WriteTextAsync(context, 200, controlsPage, "text/html; charset=utf-8", "no-store").ConfigureAwait(false);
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

    private static async Task HandleGetPrefixedAsync(HttpContext context, string path, string build)
    {
        const string appPrefix = "/static/app.";
        if (path.StartsWith(appPrefix, StringComparison.Ordinal) && path.EndsWith(".js", StringComparison.Ordinal))
        {
            string id = path[appPrefix.Length..^".js".Length];
            string js = LabData.Resource("app.js").Replace(BuildPlaceholder, id, StringComparison.Ordinal);
            await WriteTextAsync(context, 200, js, "text/javascript; charset=utf-8", "public, max-age=31536000, immutable").ConfigureAwait(false);
            return;
        }

        if (await HandleEdgeScreensAsync(context, path).ConfigureAwait(false))
        {
            return;
        }

        const string wrappers = "/ui/wrappers/";
        if (path.StartsWith(wrappers, StringComparison.Ordinal))
        {
            ScreenDef? screen = LabData.FindScreen(path[wrappers.Length..]);
            if (screen is null)
            {
                await NotFoundAsync(context).ConfigureAwait(false);
                return;
            }

            await WriteTextAsync(context, 200, screen.WrapperJson(), "application/json", "no-store").ConfigureAwait(false);
            return;
        }

        const string screenPrefix = "/screen/";
        if (path.StartsWith(screenPrefix, StringComparison.Ordinal))
        {
            ScreenDef? screen = LabData.FindScreen(path[screenPrefix.Length..]);
            if (screen is null)
            {
                await NotFoundAsync(context).ConfigureAwait(false);
                return;
            }

            await ShellAsync(context, ScreenETag, screen.PageHtml(build)).ConfigureAwait(false);
            return;
        }

        Match bundle = BundlePath.Match(path);
        if (bundle.Success && LabData.FindScreen(bundle.Groups["id"].Value) is not null)
        {
            // Any hash is served, so a page holding an old bundle url keeps running the old bundle.
            string js = LabData.Resource("screen.bundle.js").Replace(HashPlaceholder, bundle.Groups["hash"].Value, StringComparison.Ordinal);
            await WriteTextAsync(context, 200, js, "text/javascript; charset=utf-8", "public, max-age=31536000, immutable").ConfigureAwait(false);
            return;
        }

        await NotFoundAsync(context).ConfigureAwait(false);
    }

    // Edge screens of the wrapper fetch: NOWRAP01 has no wrapper (404), REDIR001 redirects its wrapper
    // to the wrapper of a real screen (another path), BIGWRAP1 serves a wrapper above 4 MB.
    private static async Task<bool> HandleEdgeScreensAsync(HttpContext context, string path)
    {
        if (path is "/screen/NOWRAP01" or "/screen/REDIR001" or "/screen/BIGWRAP1")
        {
            const string edgePage = "<!doctype html><html><head><title>edge lab</title></head><body><h1>edge lab</h1>" +
                "<p>Lonelytext</p></body></html>";
            await WriteTextAsync(context, 200, edgePage, "text/html; charset=utf-8", "no-store").ConfigureAwait(false);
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
        await WriteTextAsync(context, 200, "{\"containers\":[],\"pad\":\"" + padding + "\"}", "application/json", "no-store").ConfigureAwait(false);
        return true;
    }
}
