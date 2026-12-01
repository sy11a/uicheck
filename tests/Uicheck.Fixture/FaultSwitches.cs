using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The fault switches of the feedback loop, behind the members of FixtureServer (FixtureServer.Faults)
// and their control routes (a POST that answers {}). /__reset turns every one off; off, the site serves what it served
// before.
// - /__stall?seconds=N: GET /__stall answers its page after N seconds (0: at once).
// - /__screen-500/<id>: the page of that screen (/screen/<id>, /Scripts/Screens/<id>.html) answers 500.
// - /__lose-login?after=N: after N more screen page requests (0: now) the login sessions end and every screen page
//   redirects to /__login/home (signed out there), until a new /__login/auto or a reset.
// - /__selector-description: FV301000 shows the description of Ship Via, its load answer (fetched on every
//   load) carries the code.
// - /__move-field: TS301000 shows Ship Via on the tab Totals instead of Shipping.
// - /__move-field-stale: TS301000 shows Ship Via on the tab Totals (edTotals-ShipVia) with a new value, and keeps a stale
//   copy with the old value on Shipping (edShipping-ShipVia).
// - /__swap-action: the Save button of TB301000 posts to the route of Hold.
// - /__alternate: External Ref of FV301000 is EXT-1 on odd loads, EXT-2 on even ones. A load is a page load of the
//   browser (RequestRecord.IsPageLoad); another GET of the page (a fetch of the browser context that reads the page
//   without showing it) moves nothing and gets the page as it is off.
// - /__turn-late?ms=N: Customer Order of FV301000 shows PO-00 at load and PO-77 N ms later.
// - /__cut-save: the save of TB301000 applies its posted fields, then its connection is cut before any answer; the page
//   shows the applied values from then on.
// - /__sitemap-add, /__sitemap-shadow, /__sitemap-500, /__sitemap-big, /__dashboard-delay, /__dashboard-stuck,
//   /__late-total-ms: the site map and the page of the dashboards and their data (DashboardScreen), which this class
//   holds and serves in front of the screens.
internal sealed class FaultSwitches
{
    public const string LoginHome = "/__login/home";

    private const string StallPath = "/__stall";
    private const string ScreenFailPrefix = "/__screen-500/";
    private const string ScreenPrefix = "/screen/";
    private const int MaxCutSaveBodyBytes = 64 * 1024;

    private const string StallPage =
        "<!doctype html><html><head><title>stall lab</title></head><body><h1 id=\"up\">up</h1></body></html>";

    private const string ServerErrorPage =
        "<!doctype html><html><head><title>server error</title></head><body><h1 id=\"server-error\">Server Error</h1></body></html>";

    private readonly Lock _lock = new();
    private readonly FixtureServer _server;

    // The site map of the dashboards and its switches.
    private readonly DashboardScreen _dashboards = new();
    private readonly HashSet<string> _failedScreens = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, string> _landed = [with(StringComparer.Ordinal)];
    private TimeSpan _stallDelay;
    private int _loginLossCountdown = -1;
    private bool _loginLost;
    private bool _selectorShowsDescription;
    private bool _fieldMoved;
    private bool _fieldMovedStale;
    private bool _actionSwapped;
    private bool _valueAlternates;
    private int _alternateLoads;
    private TimeSpan? _turnRightAfter;
    private bool _saveAnswerCut;

    // The server whose login sessions a lost login ends (outside the lock of the switches).
    public FaultSwitches(FixtureServer server) => _server = server;

    public TimeSpan StallDelay
    {
        get
        {
            lock (_lock)
            {
                return _stallDelay;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            lock (_lock)
            {
                _stallDelay = value;
            }
        }
    }

    public void FailScreen(string screenId)
    {
        ArgumentNullException.ThrowIfNull(screenId);
        lock (_lock)
        {
            _ = _failedScreens.Add(screenId);
        }
    }

    public void LoseLogin(int afterRequests)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterRequests);
        lock (_lock)
        {
            _loginLost = afterRequests is 0;
            _loginLossCountdown = afterRequests is 0 ? -1 : afterRequests;
        }

        if (afterRequests is not 0)
        {
            return;
        }

        _server.InvalidateLoginSessions();
    }

    // A new login at /__login/auto ends a lost login.
    public void NewLogin()
    {
        lock (_lock)
        {
            _loginLost = false;
            _loginLossCountdown = -1;
        }
    }

    public void ShowSelectorDescription()
    {
        lock (_lock)
        {
            _selectorShowsDescription = true;
        }
    }

    public void MoveField()
    {
        lock (_lock)
        {
            _fieldMoved = true;
        }
    }

    public void MoveFieldStale()
    {
        lock (_lock)
        {
            _fieldMovedStale = true;
        }
    }

    public void SwapAction()
    {
        lock (_lock)
        {
            _actionSwapped = true;
        }
    }

    public void AlternateValue()
    {
        lock (_lock)
        {
            _valueAlternates = true;
            _alternateLoads = 0;
        }
    }

    public void TurnValueLate(TimeSpan after)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(after, TimeSpan.Zero);
        lock (_lock)
        {
            _turnRightAfter = after;
        }
    }

    public void AddLateDashboard() => _dashboards.AddLate();

    public void ShadowScreen() => _dashboards.Shadow();

    public void FailSiteMap() => _dashboards.Fail();

    public void PadSiteMap() => _dashboards.Pad();

    public void SetDashboardDelay(TimeSpan delay) => _dashboards.SetDataDelay(delay);

    public void StickDashboards() => _dashboards.Stick();

    public void SetLateTotalDelay(TimeSpan delay) => _dashboards.SetLateTotal(delay);

    public void CutSaveAnswer()
    {
        lock (_lock)
        {
            _saveAnswerCut = true;
        }
    }

    // Every switch off, the applied values of a cut save gone; the login sessions stay as they are.
    public void Reset()
    {
        lock (_lock)
        {
            _stallDelay = TimeSpan.Zero;
            _failedScreens.Clear();
            _loginLossCountdown = -1;
            _loginLost = false;
            _selectorShowsDescription = false;
            _fieldMoved = false;
            _fieldMovedStale = false;
            _actionSwapped = false;
            _valueAlternates = false;
            _alternateLoads = 0;
            _turnRightAfter = null;
            _saveAnswerCut = false;
            _landed.Clear();
        }

        _dashboards.Reset();
    }

    // A side screen (SideScreens) of the request with the switches of now: the status, the body and the content type, or
    // null when no side screen has the path.
    public (int Status, string Body, string ContentType)? ServeSideScreen(string method, string path, bool pageLoad, TimeSpan buildDelay) =>
        SideScreens.Serve(method, path, buildDelay, ScreenFaultsFor(method, path, pageLoad));

    // The switches of the side screens for this request; a page load of FV301000 while the value alternates counts a
    // load.
    private ScreenFaults ScreenFaultsFor(string method, string path, bool pageLoad)
    {
        lock (_lock)
        {
            bool? odd = null;
            if (_valueAlternates && pageLoad && HttpMethods.IsGet(method) && path is FieldValueScreen.PagePath)
            {
                _alternateLoads++;
                odd = _alternateLoads % 2 is 1;
            }

            if (!_selectorShowsDescription && !_fieldMoved && !_fieldMovedStale && !_actionSwapped && odd is null && _turnRightAfter is null
                && !_saveAnswerCut && _landed.Count is 0)
            {
                return ScreenFaults.None;
            }

            return new ScreenFaults(
                SelectorShowsDescription: _selectorShowsDescription,
                FieldMoved: _fieldMoved,
                ActionSwapped: _actionSwapped,
                AlternateOdd: odd,
                TurnRightAfter: _turnRightAfter,
                SaveSendsFields: _saveAnswerCut,
                Landed: new Dictionary<string, string>(_landed, StringComparer.Ordinal),
                FieldMovedStale: _fieldMovedStale);
        }
    }

    // The faults in front of the site: GET /__stall, a screen page of a lost login or of a failed screen, and the cut
    // save of TB301000. True when the request is answered (or cut).
    public async Task<bool> HandleAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "/";
        if (HttpMethods.IsPost(context.Request.Method))
        {
            if (path is ToolbarScreen.SaveRoute)
            {
                return await CutSaveAsync(context).ConfigureAwait(false);
            }

            // The data a page of a dashboard posts for.
            return await _dashboards.HandleAsync(context, _server.SignedIn(context)).ConfigureAwait(false);
        }

        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        if (path is StallPath)
        {
            await StallAsync(context).ConfigureAwait(false);
            return true;
        }

        if (await _dashboards.HandleAsync(context, _server.SignedIn(context)).ConfigureAwait(false))
        {
            return true;
        }

        if (!path.StartsWith(ScreenPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (LoginLostOnScreenPage())
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect(LoginHome);
            return true;
        }

        bool failed;
        lock (_lock)
        {
            failed = _failedScreens.Contains(path[ScreenPrefix.Length..]);
        }

        if (!failed)
        {
            return false;
        }

        await Respond(context, 500, "text/html; charset=utf-8").WriteAsync(ServerErrorPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    // The control routes of the switches (POST): true when the path is one of them. A route with a bad query answers 400.
    public async Task<bool> HandleSwitchAsync(HttpContext context, string path)
    {
        IQueryCollection query = context.Request.Query;
        bool? set = path switch
        {
            StallPath => SetStall(query["seconds"].ToString()),
            "/__lose-login" => SetLoginLoss(query["after"].ToString()),
            "/__selector-description" => Run(() => ShowSelectorDescription()),
            "/__move-field" => Run(() => MoveField()),
            "/__move-field-stale" => Run(() => MoveFieldStale()),
            "/__swap-action" => Run(() => SwapAction()),
            "/__alternate" => Run(() => AlternateValue()),
            "/__turn-late" => SetTurnLate(query["ms"].ToString()),
            "/__cut-save" => Run(() => CutSaveAnswer()),
            _ when path.StartsWith(ScreenFailPrefix, StringComparison.Ordinal) => SetScreenFail(path[ScreenFailPrefix.Length..]),
            _ => null,
        };
        if (set is null)
        {
            return await _dashboards.HandleSwitchAsync(context, path).ConfigureAwait(false);
        }

        (int status, string body) = set.Value ? (200, "{}") : (400, "{\"status\":\"Error\"}");
        await Respond(context, status, "application/json").WriteAsync(body, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static bool Run(Action change)
    {
        change();
        return true;
    }

    // ?seconds=N, 0 to 600 with a fraction (0: at once).
    private bool SetStall(string seconds)
    {
        if (!double.TryParse(seconds, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value) || value > 600)
        {
            return false;
        }

        StallDelay = TimeSpan.FromSeconds(value);
        return true;
    }

    // ?after=N, 0 to 10 000 (missing: 0).
    private bool SetLoginLoss(string after)
    {
        int n = 0;
        if (after.Length > 0 && (!int.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 10_000))
        {
            return false;
        }

        LoseLogin(n);
        return true;
    }

    // ?ms=N, 0 to 600 000.
    private bool SetTurnLate(string ms)
    {
        if (!int.TryParse(ms, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > 600_000)
        {
            return false;
        }

        TurnValueLate(TimeSpan.FromMilliseconds(n));
        return true;
    }

    // /__screen-500/<id>: an id of 1 to 16 capitals and digits.
    private bool SetScreenFail(string id)
    {
        if (id.Length is 0 or > 16 || !id.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9')))
        {
            return false;
        }

        FailScreen(id);
        return true;
    }

    // A screen page request: true when the login is lost; it counts down a loss set for later.
    private bool LoginLostOnScreenPage()
    {
        bool lostNow;
        lock (_lock)
        {
            if (_loginLost)
            {
                return true;
            }

            if (_loginLossCountdown <= 0)
            {
                return false;
            }

            _loginLossCountdown--;
            lostNow = _loginLossCountdown is 0;
            _loginLost = lostNow;
            _loginLossCountdown = lostNow ? -1 : _loginLossCountdown;
        }

        // The request that used up the countdown is still served; the sessions end after it.
        if (!lostNow)
        {
            return false;
        }

        _server.InvalidateLoginSessions();
        return false;
    }

    // GET /__stall: its page after StallDelay, unless the client goes away first.
    private async Task StallAsync(HttpContext context)
    {
        try
        {
            TimeSpan delay = StallDelay;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, TimeProvider.System, context.RequestAborted).ConfigureAwait(false);
            }

            await Respond(context, 200, "text/html; charset=utf-8").WriteAsync(StallPage, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The client went away before the answer.
        }
    }

    // The save of TB301000 while its answer is cut: the posted form fields ({"fields":{id:value}}) are applied, then the
    // connection is cut. False when the switch is off.
    private async Task<bool> CutSaveAsync(HttpContext context)
    {
        lock (_lock)
        {
            if (!_saveAnswerCut)
            {
                return false;
            }
        }

        string? body = await FixtureServer.ReadBoundedBodyAsync(context, MaxCutSaveBodyBytes).ConfigureAwait(false);
        // A body over the cap is no JSON here: nothing is applied.
        Dictionary<string, string> fields = PostedFormFields(body ?? string.Empty);
        lock (_lock)
        {
            foreach ((string id, string value) in fields)
            {
                _landed[id] = value;
            }
        }

        context.Abort();
        return true;
    }

    // The string values of "fields" in the body whose ids are form fields of TB301000; nothing for a body that is no
    // such JSON.
    private static Dictionary<string, string> PostedFormFields(string body)
    {
        Dictionary<string, string> fields = [with(StringComparer.Ordinal)];
        try
        {
            using JsonDocument json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind is not JsonValueKind.Object
                || !json.RootElement.TryGetProperty("fields", out JsonElement posted)
                || posted.ValueKind is not JsonValueKind.Object)
            {
                return fields;
            }

            foreach (JsonProperty field in posted.EnumerateObject())
            {
                if (field.Value.ValueKind is JsonValueKind.String && ToolbarScreen.IsFormField(field.Name))
                {
                    fields[field.Name] = field.Value.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON: nothing is applied.
        }

        return fields;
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
