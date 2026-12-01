using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The dashboards of the lab (DashboardLab) at the root and in the virtual directory /AcuDemo:
// - GET <root>frameset/sitemap: the site map, to a signed-in client only; a client that is not signed in is redirected
//   to /__login/home, as a screen page of a lost login is. Its nodes carry the fields of a real site map (nodeID,
//   screenID, title, url, favorite, pinned, canAddNewRecord). At the root it is a flat array; in the virtual directory
//   it is a tree (folders with children, no url of their own), the same nodes in it.
// - GET <root>Scripts/Screens/Dashboard.html, any query: a static page (placeholder: the shell of a real dashboard is
//   not built here). Its query is never written into the page.
// - The page of a dashboard id itself, <root>Scripts/Screens/DB*.html, is no screen: it answers 404 through the routes
//   of the screens.
// Switches (POST, off again after /__reset):
// - /__sitemap-add: DBLATE01 is in the site map from the next read on.
// - /__sitemap-shadow: from the next read on, the site map lists SO301000, a screen the site serves, also as a dashboard.
// - /__sitemap-500: the site map answers 500.
// - /__sitemap-big: the site map is padded, with a node of its own, to 8 MiB + 1 byte, sent without a length (chunked).
internal sealed class DashboardScreen
{
    private const string VirtualDirectory = "/AcuDemo";
    private const string LoginHome = "/__login/home";

    private const string Page =
        "<!doctype html><html><head><title>dashboard lab</title></head><body><h1>dashboard lab</h1>" +
        "<div id=\"dashboard-container\"></div></body></html>";

    private readonly Lock _lock = new();
    private bool _lateAdded;
    private bool _shadowed;
    private bool _failing;
    private bool _big;

    public void AddLate()
    {
        lock (_lock)
        {
            _lateAdded = true;
        }
    }

    public void Shadow()
    {
        lock (_lock)
        {
            _shadowed = true;
        }
    }

    public void Fail()
    {
        lock (_lock)
        {
            _failing = true;
        }
    }

    public void Pad()
    {
        lock (_lock)
        {
            _big = true;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _lateAdded = false;
            _shadowed = false;
            _failing = false;
            _big = false;
        }
    }

    // The control routes of the switches (POST): true when the path is one of them.
    public async Task<bool> HandleSwitchAsync(HttpContext context, string path)
    {
        Action? change = path switch
        {
            "/__sitemap-add" => () => AddLate(),
            "/__sitemap-shadow" => () => Shadow(),
            "/__sitemap-500" => () => Fail(),
            "/__sitemap-big" => () => Pad(),
            _ => null,
        };
        if (change is null)
        {
            return false;
        }

        change();
        await Respond(context, 200, "application/json").WriteAsync("{}", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The site map and the page of the dashboards (GET): true when the path is one of them. signedIn tells whether the
    // request carries a valid login.
    public async Task<bool> HandleAsync(HttpContext context, bool signedIn)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        string path = context.Request.Path.Value ?? "/";
        bool virtualDirectory = path.StartsWith(VirtualDirectory + "/", StringComparison.Ordinal);
        string root = virtualDirectory ? VirtualDirectory + "/" : "/";
        string rest = path[root.Length..];

        if (string.Equals(rest, DashboardLab.PagePath, StringComparison.Ordinal))
        {
            await Respond(context, 200, "text/html; charset=utf-8").WriteAsync(Page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (!string.Equals(rest, DashboardLab.SiteMapPath, StringComparison.Ordinal))
        {
            return false;
        }

        if (!signedIn)
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect(LoginHome);
            return true;
        }

        bool late;
        bool shadowed;
        bool failing;
        bool big;
        lock (_lock)
        {
            late = _lateAdded;
            shadowed = _shadowed;
            failing = _failing;
            big = _big;
        }

        if (failing)
        {
            await Respond(context, 500, "text/html; charset=utf-8").WriteAsync("<h1>Server Error</h1>", Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        int port = context.Request.Host.Port ?? 80;
        byte[] body = SiteMap(root, port, late, tree: virtualDirectory, shadowed);
        if (big)
        {
            await WriteChunkedAsync(context, Padded(body)).ConfigureAwait(false);
            return true;
        }

        HttpResponse response = Respond(context, 200, "application/json; charset=utf-8");
        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The site map of a root: the nodes of DashboardLab, flat or in a tree of folders; shadowed adds a dashboard node for
    // the screen id of DashboardLab.ScreenId.
    internal static byte[] SiteMap(string root, int port, bool late, bool tree, bool shadowed = false)
    {
        string dashboard = root + DashboardLab.PagePath + "?id=";
        string offOrigin = "http://localhost:" + port.ToString(CultureInfo.InvariantCulture) + dashboard;
        List<Dictionary<string, object>> dashboards =
        [
            Node(1, DashboardLab.CustomerViewId, DashboardLab.CustomerViewTitle, dashboard + DashboardLab.CustomerViewGuid),
            Node(2, DashboardLab.SecondId, DashboardLab.SecondTitle, dashboard + DashboardLab.SecondGuid),
            Node(3, DashboardLab.OffOriginId, "Off Origin", offOrigin + DashboardLab.SecondGuid),
            Node(4, DashboardLab.BadGuidId, "Bad Guid", dashboard + "not-a-guid"),
            Node(5, DashboardLab.DuplicateId, "Duplicate One", dashboard + DashboardLab.DuplicateGuidOne),
            Node(6, DashboardLab.DuplicateId, "Duplicate Two", dashboard + DashboardLab.DuplicateGuidTwo),
            Node(7, DashboardLab.LongTitleId, DashboardLab.LongTitle, dashboard + DashboardLab.LongTitleGuid),
            Node(8, DashboardLab.FieldTitleId, DashboardLab.FieldTitle, dashboard + DashboardLab.FieldTitleGuid),

            // Not a screen id: the node is skipped, whatever its URL.
            Node(9, "Dashboards", "Not An Id", dashboard + DashboardLab.SecondGuid),
        ];
        if (late)
        {
            dashboards.Add(Node(10, DashboardLab.LateId, DashboardLab.LateTitle, dashboard + DashboardLab.LateGuid));
        }

        if (shadowed)
        {
            dashboards.Add(Node(11, DashboardLab.ScreenId, DashboardLab.ShadowTitle, dashboard + DashboardLab.ShadowGuid));
        }

        List<Dictionary<string, object>> screens =
        [
            Node(20, DashboardLab.ScreenId, "Sales Orders", root + "Main?ScreenId=" + DashboardLab.ScreenId),
        ];

        object map = tree
            ? new object[]
            {
                Folder(100, "Dashboards", [Folder(101, "Finance", dashboards)]),
                Folder(200, "Distribution", screens),
            }
            : [.. dashboards, .. screens];
        return JsonSerializer.SerializeToUtf8Bytes(map);
    }

    // The site map padded with a node of its own to DashboardLab.BigSiteMapBytes: still JSON, only too large.
    internal static byte[] Padded(byte[] body)
    {
        byte[] head = Encoding.ASCII.GetBytes(",{\"pad\":\"");
        byte[] tail = Encoding.ASCII.GetBytes("\"}]");

        // The body ends with the ']' of its array; the pad goes in front of it.
        int keep = body.Length - 1;
        int fill = DashboardLab.BigSiteMapBytes - keep - head.Length - tail.Length;
        byte[] padded = new byte[DashboardLab.BigSiteMapBytes];
        body.AsSpan(0, keep).CopyTo(padded);
        head.CopyTo(padded, keep);
        padded.AsSpan(keep + head.Length, fill).Fill((byte)'x');
        tail.CopyTo(padded, keep + head.Length + fill);
        return padded;
    }

    private static Dictionary<string, object> Node(int id, string screen, string title, string url)
    {
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["nodeID"] = "00000000-0000-0000-0000-" + id.ToString("000000000000", CultureInfo.InvariantCulture),
            ["screenID"] = screen,
            ["title"] = title,
            ["url"] = url,
            ["favorite"] = false,
            ["pinned"] = id % 2 is 0,
            ["canAddNewRecord"] = false,
        };
    }

    private static Dictionary<string, object> Folder(int id, string title, List<Dictionary<string, object>> children)
    {
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["nodeID"] = "00000000-0000-0000-0000-" + id.ToString("000000000000", CultureInfo.InvariantCulture),
            ["title"] = title,
            ["children"] = children,
        };
    }

    // The body in flushed pieces without a length, which Kestrel sends chunked.
    private static async Task WriteChunkedAsync(HttpContext context, byte[] body)
    {
        HttpResponse response = Respond(context, 200, "application/json; charset=utf-8");
        const int piece = 64 * 1024;
        for (int offset = 0; offset < body.Length; offset += piece)
        {
            await response.Body.WriteAsync(body.AsMemory(offset, Math.Min(piece, body.Length - offset)), context.RequestAborted).ConfigureAwait(false);
            await response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
        }
    }

    // The head of an answer: the status, the type, no-store.
    private static HttpResponse Respond(HttpContext context, int status, string contentType)
    {
        HttpResponse response = context.Response;
        response.StatusCode = status;
        response.ContentType = contentType;
        response.Headers.CacheControl = "no-store";
        return response;
    }
}
