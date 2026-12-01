using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The navigation lab: a page that keeps its query and whose buttons start a navigation of the main frame and change the
// URL of the old document in place while that navigation is on its way. The order is set by the server, not by time:
// the old document changes its URL only once the server has the request of the navigation, and a held navigation is
// answered only once the old document has said that it changed its URL.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the navigation lab. It keeps its query; #served shows "with query" when it was loaded with one and
    /// "bare" otherwise, and #state what its buttons did. #slow-same starts a navigation to the bare path that the server
    /// holds, changes the URL in place to the same path with the query and one more argument, then lets the
    /// navigation go on. #slow-bare does the same but changes the URL in place to the bare path itself. #nocontent starts
    /// a navigation answered 204 (it never comes), then drops the query in place and posts to NavReplacedPath. #redirect
    /// is a link
    /// whose two redirects end on the bare path. RequestLog holds the query each request came with.
    /// </summary>
    public const string NavPath = "/__nav";

    /// <summary>
    /// The route the old document of the navigation lab posts to once it changed its URL in place: a held navigation is
    /// answered after it.
    /// </summary>
    public const string NavReplacedPath = NavPath + "/replaced";

    /// <summary>
    /// The navigation of the navigation lab answered 204 No Content.
    /// </summary>
    public const string NavNoContentPath = NavPath + "/nocontent";

    /// <summary>
    /// The first hop of the redirects of the navigation lab; the second is NavHopPath, and the last answer is NavPath.
    /// </summary>
    public const string NavRedirectPath = NavPath + "/redirect";

    /// <summary>
    /// The second hop of the redirects of the navigation lab.
    /// </summary>
    public const string NavHopPath = NavPath + "/hop";

    private const string NavArmPath = NavPath + "/arm";
    private const string NavResetPath = NavPath + "/reset";
    private const string NavArrivedPath = NavPath + "/arrived";

    private const string NavPage =
        "<!doctype html><html><head><title>navigation lab</title></head><body><h1>navigation lab</h1>" +
        "<p id=\"served\"></p><p id=\"state\">idle</p>" +
        "<button id=\"slow-same\" onclick=\"slow(true)\">Slow same</button>" +
        "<button id=\"slow-bare\" onclick=\"slow(false)\">Slow bare</button>" +
        "<button id=\"nocontent\" onclick=\"noContent()\">No content</button>" +
        "<a id=\"redirect\" href=\"" + NavRedirectPath + "\">Redirect</a>" +
        "<script>document.getElementById('served').textContent=location.search?'with query':'bare';" +
        "function st(t){document.getElementById('state').textContent=t;}" +
        "function slow(keep){fetch('" + NavArmPath + "',{method:'POST'}).then(function(){" +
        "var arrived=fetch('" + NavArrivedPath + "');location.href=location.pathname;return arrived;}).then(function(){" +
        "history.replaceState(null,'',keep?location.pathname+location.search+'&step=2':location.pathname);st('replaced');" +
        "return fetch('" + NavReplacedPath + "',{method:'POST'});}).catch(function(){});}" +
        "function noContent(){fetch('" + NavResetPath + "',{method:'POST'}).then(function(){" +
        "var arrived=fetch('" + NavArrivedPath + "');location.href='" + NavNoContentPath + "';return arrived;}).then(function(){" +
        "history.replaceState(null,'',location.pathname);st('dropped');" +
        "return fetch('" + NavReplacedPath + "',{method:'POST'});}).catch(function(){});}" +
        "</script></body></html>";

    // The longest the server holds a request of the lab for the step of the other side.
    private static readonly TimeSpan _navHold = TimeSpan.FromSeconds(30);

    // The steps of the lab, each not zero once set: the next request of the bare path is held (NavArmed), a held or 204
    // navigation came (NavArrived), the old document changed its URL (NavReplaced).
    private const int NavArmed = 0;
    private const int NavArrived = 1;
    private const int NavReplaced = 2;
    private readonly int[] _nav = new int[3];

    // The routes of the navigation lab, and true; false for any other request.
    private async Task<bool> HandleNavLabAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "/";
        bool get = HttpMethods.IsGet(context.Request.Method);
        bool post = HttpMethods.IsPost(context.Request.Method);
        switch (path)
        {
            case NavPath when get:
                {
                    if (Interlocked.Exchange(ref _nav[NavArmed], 0) is not 0)
                    {
                        _ = Interlocked.Exchange(ref _nav[NavArrived], 1);
                        await NavWaitAsync(NavReplaced, context).ConfigureAwait(false);
                    }

                    await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(NavPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case NavArmPath or NavResetPath when post:
                {
                    _ = Interlocked.Exchange(ref _nav[NavArrived], 0);
                    _ = Interlocked.Exchange(ref _nav[NavReplaced], 0);
                    _ = Interlocked.Exchange(ref _nav[NavArmed], path is NavArmPath ? 1 : 0);
                    await Respond(context, 200, "application/json", "no-store").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case NavArrivedPath when get:
                {
                    await NavWaitAsync(NavArrived, context).ConfigureAwait(false);
                    await Respond(context, 200, "application/json", "no-store").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case NavReplacedPath when post:
                {
                    _ = Interlocked.Exchange(ref _nav[NavReplaced], 1);
                    await Respond(context, 200, "application/json", "no-store").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
                    return true;
                }

            case NavNoContentPath when get:
                {
                    _ = Interlocked.Exchange(ref _nav[NavArrived], 1);
                    context.Response.StatusCode = 204;
                    return true;
                }

            case NavRedirectPath or NavHopPath when get:
                {
                    context.Response.Redirect(path is NavRedirectPath ? NavHopPath : NavPath);
                    return true;
                }

            default:
                {
                    return false;
                }
        }
    }

    // Waits until the step of the other side came, at most _navHold, or the client went away.
    private async Task NavWaitAsync(int step, HttpContext context)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            if (Interlocked.CompareExchange(ref _nav[step], 0, 0) is not 0 || context.RequestAborted.IsCancellationRequested || TimeProvider.System.GetElapsedTime(start) >= _navHold)
            {
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The client went away: nobody reads an answer.
                return;
            }
        }
    }
}
