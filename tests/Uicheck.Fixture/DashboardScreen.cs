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
// - GET <root>Scripts/Screens/Dashboard.html, any query: the static page of DashboardShell, which builds the shell of
//   a dashboard by its script. Its query is never written into the page. The widgets of DB000031 the widget reads use
//   (their captions, texts and GUIDs) are static in that page; DashboardShell lists them.
// - GET <root>ui/dashboards/<GUID>/structure: the kind of the dashboard of the GUID for the page (a for DB000031, b for
//   DB000032, empty for DashboardLab.EmptyGuid, plain for any other GUID), the links of its widgets, the fill time of a
//   timer-filled grid and the sizes of the bursts. POST <root>ui/dashboards/<GUID> answers {} at once.
// - POST <root>ui/dashboard/<GUID>/grid (the rows of Open Orders) and /refresh answer after the data delay
//   (DashboardLab.DataDelayMs unless set); stuck, they never answer (held until the page goes away).
// - POST <root>ui/dashboard/<GUID>/burst?b=<token>: every request of one burst (one token) is held until 1 s after the
//   first of them came, then answered; later ones of the burst at once. A token that starts with hold- is held until
//   the page aborts it.
// - POST <root>ui/dashboard/<GUID>/early answers at once, for DashboardLab.SlowGuid after the data delay; /forget at
//   once; /held never (held until the page goes away). GET <root>__long-poll never answers either.
// - GET <root>__late-total: {"total":"1,200"} after the late total delay (DashboardLab.LateTotalMs unless set).
// - The page of a dashboard id itself, <root>Scripts/Screens/DB*.html, is no screen: it answers 404 through the routes
//   of the screens.
// Switches (POST, off again after /__reset):
// - /__sitemap-add: DBLATE01 is in the site map from the next read on.
// - /__sitemap-shadow: from the next read on, the site map lists SO301000, a screen the site serves, also as a dashboard.
// - /__sitemap-500: the site map answers 500.
// - /__sitemap-big: the site map is padded, with a node of its own, to 8 MiB + 1 byte, sent without a length (chunked).
// - /__dashboard-delay?ms=N: the data answers take N ms (0 to 600000); a bad N answers 400.
// - /__dashboard-stuck: the data answers never come.
// - /__late-total-ms?ms=N: GET <root>__late-total takes N ms (0 to 600000); a bad N answers 400.
internal sealed class DashboardScreen
{
    private const string VirtualDirectory = "/AcuDemo";
    private const string LoginHome = "/__login/home";

    private const string ManyPrefix = "ui/dashboards/";
    private const string OnePrefix = "ui/dashboard/";
    private const string LateTotalPath = "__late-total";
    private const string LongPollPath = "__long-poll";
    private const int MaxSwitchMs = 600_000;

    // The longest a data answer of a stuck dashboard is held when the page never goes away.
    private static readonly TimeSpan _stuckHold = TimeSpan.FromMinutes(2);

    // The hold of a burst, from its first request on.
    private static readonly TimeSpan _burstHold = TimeSpan.FromSeconds(1);

    // The bursts whose release times are kept: the oldest goes first.
    private const int MaxBursts = 16;

    // The start of the token of a burst whose requests are held until the page aborts them.
    private const string HeldBurst = "hold-";

    private static readonly Guid _slow = Guid.ParseExact(DashboardLab.SlowGuid, "D");

    // The kinds of the dashboards that are not plain.
    private static readonly Dictionary<Guid, string> _kinds = new()
    {
        [Guid.ParseExact(DashboardLab.CustomerViewGuid, "D")] = "a",
        [Guid.ParseExact(DashboardLab.SecondGuid, "D")] = "b",
        [Guid.ParseExact(DashboardLab.EmptyGuid, "D")] = "empty",
        [_slow] = "slow",
        [Guid.ParseExact(DashboardLab.ForgetGuid, "D")] = "forget",
        [Guid.ParseExact(DashboardLab.PollGuid, "D")] = "poll",
    };

    // The rows of Open Orders: 3 of 5.
    private static readonly string[][] _rowTexts =
    [
        ["SO000101", "Open", "1,250.00"],
        ["SO000102", "On Hold", "980.50"],
        ["SO000103", "Open", "12.00"],
    ];

    private static readonly string _rows = JsonSerializer.Serialize(new { rows = _rowTexts, total = 5 });

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _bursts = [with(StringComparer.Ordinal)];
    private readonly Queue<string> _burstOrder = new();
    private bool _lateAdded;
    private bool _shadowed;
    private bool _failing;
    private bool _big;
    private TimeSpan _dataDelay = TimeSpan.FromMilliseconds(DashboardLab.DataDelayMs);
    private TimeSpan _lateTotal = TimeSpan.FromMilliseconds(DashboardLab.LateTotalMs);
    private bool _stuck;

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

    public void SetDataDelay(TimeSpan delay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        lock (_lock)
        {
            _dataDelay = delay;
        }
    }

    public void Stick()
    {
        lock (_lock)
        {
            _stuck = true;
        }
    }

    public void SetLateTotal(TimeSpan delay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        lock (_lock)
        {
            _lateTotal = delay;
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
            _dataDelay = TimeSpan.FromMilliseconds(DashboardLab.DataDelayMs);
            _lateTotal = TimeSpan.FromMilliseconds(DashboardLab.LateTotalMs);
            _stuck = false;
        }
    }

    // The control routes of the switches (POST): true when the path is one of them.
    public async Task<bool> HandleSwitchAsync(HttpContext context, string path)
    {
        string ms = context.Request.Query["ms"].ToString();
        Func<bool>? change = path switch
        {
            "/__sitemap-add" => () => Run(() => AddLate()),
            "/__sitemap-shadow" => () => Run(() => Shadow()),
            "/__sitemap-500" => () => Run(() => Fail()),
            "/__sitemap-big" => () => Run(() => Pad()),
            "/__dashboard-stuck" => () => Run(() => Stick()),
            "/__dashboard-delay" => () => Milliseconds(ms) is { } delay && Run(() => SetDataDelay(delay)),
            "/__late-total-ms" => () => Milliseconds(ms) is { } delay && Run(() => SetLateTotal(delay)),
            _ => null,
        };
        if (change is null)
        {
            return false;
        }

        (int status, string body) = change() ? (200, "{}") : (400, "{\"status\":\"Error\"}");
        await Respond(context, status, "application/json").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static bool Run(Action change)
    {
        change();
        return true;
    }

    // The time of a switch: a whole number of milliseconds from 0 to MaxSwitchMs; null for anything else.
    private static TimeSpan? Milliseconds(string text)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) && ms <= MaxSwitchMs
            ? TimeSpan.FromMilliseconds(ms)
            : null;
    }

    // The site map and the page of the dashboards (GET): true when the path is one of them. signedIn tells whether the
    // request carries a valid login.
    public async Task<bool> HandleAsync(HttpContext context, bool signedIn)
    {
        bool get = HttpMethods.IsGet(context.Request.Method);
        if (!get && !HttpMethods.IsPost(context.Request.Method))
        {
            return false;
        }

        string path = context.Request.Path.Value ?? "/";
        bool virtualDirectory = path.StartsWith(VirtualDirectory + "/", StringComparison.Ordinal);
        string root = virtualDirectory ? VirtualDirectory + "/" : "/";
        string rest = path[root.Length..];

        if (await HandleDataAsync(context, root, rest, get).ConfigureAwait(false))
        {
            return true;
        }

        if (!get)
        {
            return false;
        }

        if (string.Equals(rest, DashboardLab.PagePath, StringComparison.Ordinal))
        {
            await Respond(context, 200, "text/html; charset=utf-8").WriteAsync(DashboardShell.Page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
            return true;
        }

        if (!string.Equals(rest, DashboardLab.SiteMapPath, StringComparison.Ordinal))
        {
            return false;
        }

        await SiteMapAsync(context, root, virtualDirectory, signedIn).ConfigureAwait(false);
        return true;
    }

    // The site map at a root, to a signed-in client only.
    private async Task SiteMapAsync(HttpContext context, string root, bool virtualDirectory, bool signedIn)
    {
        if (!signedIn)
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect(LoginHome);
            return;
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
            return;
        }

        int port = context.Request.Host.Port ?? 80;
        byte[] body = SiteMap(root, port, late, tree: virtualDirectory, shadowed);
        if (big)
        {
            await WriteChunkedAsync(context, Padded(body)).ConfigureAwait(false);
            return;
        }

        HttpResponse response = Respond(context, 200, "application/json; charset=utf-8");
        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, context.RequestAborted).ConfigureAwait(false);
    }

    // The requests the page of a dashboard makes for its data (GET or POST as listed at the top): true when answered.
    private async Task<bool> HandleDataAsync(HttpContext context, string root, string rest, bool get)
    {
        if (get && string.Equals(rest, LongPollPath, StringComparison.Ordinal))
        {
            await AnswerAfterAsync(context, _stuckHold, "{}").ConfigureAwait(false);
            return true;
        }

        if (get && string.Equals(rest, LateTotalPath, StringComparison.Ordinal))
        {
            TimeSpan late;
            lock (_lock)
            {
                late = _lateTotal;
            }

            await AnswerAfterAsync(context, late, "{\"total\":\"1,200\"}").ConfigureAwait(false);
            return true;
        }

        bool many = rest.StartsWith(ManyPrefix, StringComparison.Ordinal);
        if (!many && !rest.StartsWith(OnePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = rest[(many ? ManyPrefix.Length : OnePrefix.Length)..].Split('/');
        if (!Guid.TryParseExact(parts[0], "D", out Guid dashboard))
        {
            return false;
        }

        string? tail = parts.Length switch
        {
            1 => string.Empty,
            2 => parts[1],
            _ => null,
        };
        Task? answer = (many, get, tail) switch
        {
            (true, true, "structure") => AnswerAfterAsync(context, TimeSpan.Zero, Structure(root, dashboard)),
            (true, false, "") => AnswerAfterAsync(context, TimeSpan.Zero, "{}"),
            (false, false, "grid") => AnswerAfterAsync(context, DataDelay(), _rows),
            (false, false, "refresh") => AnswerAfterAsync(context, DataDelay(), "{}"),
            (false, false, "early") => AnswerAfterAsync(context, dashboard == _slow ? DataDelay() : TimeSpan.Zero, "{\"text\":\"early done\"}"),
            (false, false, "forget") => AnswerAfterAsync(context, TimeSpan.Zero, "{}"),
            (false, false, "held") => AnswerAfterAsync(context, _stuckHold, "{}"),
            (false, false, "burst") => AnswerAfterAsync(context, BurstWait(context.Request.Query["b"].ToString()), "{}"),
            _ => null,
        };
        if (answer is null)
        {
            return false;
        }

        await answer.ConfigureAwait(false);
        return true;
    }

    // The structure of a dashboard for its page: its kind, its links, the fill time of a grid filled by a timer, and
    // the sizes of the bursts.
    private string Structure(string root, Guid dashboard)
    {
        TimeSpan delay;
        lock (_lock)
        {
            delay = _dataDelay;
        }

        string page = root + DashboardLab.PagePath + "?id=";
        string kind = _kinds.GetValueOrDefault(dashboard, "plain");

        return JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["kind"] = kind,
            ["toA"] = page + DashboardLab.CustomerViewGuid.ToLowerInvariant(),
            ["toB"] = page + DashboardLab.SecondGuid.ToLowerInvariant(),
            ["toScreen"] = root + "Scripts/Screens/" + DashboardLab.ScreenId + ".html",
            ["fillMs"] = (int)delay.TotalMilliseconds,
            ["burst"] = DashboardLab.Burst,
            ["edgeBurst"] = DashboardLab.EdgeBurst,
            ["overflowBurst"] = DashboardLab.OverflowBurst,
        });
    }

    // The time of a data answer: the data delay, or the hold of a request that never ends while the dashboards are
    // stuck.
    private TimeSpan DataDelay()
    {
        lock (_lock)
        {
            return _stuck ? _stuckHold : _dataDelay;
        }
    }

    // The wait of a request of a burst: until the release of its burst, 1 s after the first request of its token came.
    private TimeSpan BurstWait(string token)
    {
        if (token.StartsWith(HeldBurst, StringComparison.Ordinal))
        {
            return _stuckHold;
        }

        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        DateTimeOffset release;
        lock (_lock)
        {
            if (!_bursts.TryGetValue(token, out release))
            {
                release = now + _burstHold;
                _bursts[token] = release;
                _burstOrder.Enqueue(token);
                if (_burstOrder.Count > MaxBursts)
                {
                    _ = _bursts.Remove(_burstOrder.Dequeue());
                }
            }
        }

        TimeSpan wait = release - now;
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    // Answers a JSON body after a delay, unless the page goes away first.
    private static async Task AnswerAfterAsync(HttpContext context, TimeSpan delay, string body)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            }

            await Respond(context, 200, "application/json").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The page went away before the answer: nobody reads it.
        }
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
