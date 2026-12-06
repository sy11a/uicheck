using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The fault switches of the feedback loop: each is on through its member or its control route, does
// what it says, and /__reset (ResetSwitchesAsync) turns it off again; off, the pages are the ones of a fresh site.
public sealed partial class FixtureFaultSwitchTests : IAsyncLifetime
{
    private const string FieldPage = "/screen/FV301000";
    private const string TabPage = "/screen/TS301000";
    private const string ToolbarPage = "/screen/TB301000";
    private const string ToolbarSave = "/api/screen/TB301000/save";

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

    [GeneratedRegex("<qp-tab id=\"(?<id>[^\"]+)\"[^>]*>(?<body>.*?)</qp-tab>", RegexOptions.Singleline | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex QpTab { get; }

    [GeneratedRegex("var routes=(?<map>\\{[^}]*\\});", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex RouteMap { get; }

    [GeneratedRegex("aria-label=\"External Ref\" value=\"(?<v>[^\"]*)\"", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ExternalRefValue { get; }

    [GeneratedRegex("id=\"edCurrentDocument-CustomerOrder\"><label[^>]*>[^<]*</label><input type=\"text\" value=\"(?<v>[^\"]*)\"", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex CustomerOrderValue { get; }

    [GeneratedRegex("id=\"edShipping-ShipVia\"", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShipViaId { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    private async Task<HttpStatusCode> PostStatusAsync(string path)
    {
        using StringContent content = new(string.Empty);
        using HttpResponseMessage response = await _http.PostAsync(Rel(path), content, Ct);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> GetStatusAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);
        return response.StatusCode;
    }

    // The body of a GET of the path, which must be 200.
    private async Task<string> PageAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    // The body of a page load of the path by a browser (a document navigation), which must be 200.
    private async Task<string> LoadAsync(string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, Rel(path));
        request.Headers.Add("Sec-Fetch-Mode", "navigate");
        request.Headers.Add("Sec-Fetch-Dest", "document");
        using HttpResponseMessage response = await _http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    // The time a GET of the path takes until its whole answer, which must be 200.
    private async Task<TimeSpan> TimedGetAsync(string path)
    {
        long start = TimeProvider.System.GetTimestamp();
        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);
        _ = await response.Content.ReadAsStringAsync(Ct);
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return took;
    }

    private static string? TabOf(string html, string id)
    {
        foreach (Match tab in QpTab.Matches(html))
        {
            if (tab.Groups["body"].Value.Contains("id=\"" + id + "\"", StringComparison.Ordinal))
            {
                return tab.Groups["id"].Value;
            }
        }

        return null;
    }

    private static string? SaveRouteOf(string html)
    {
        using JsonDocument map = JsonDocument.Parse(RouteMap.Match(html).Groups["map"].Value);
        return map.RootElement.GetProperty("Save").GetString();
    }

    private static string FieldValue(string html, string id)
    {
        Match value = Regex.Match(html, "id=\"" + Regex.Escape(id) + "\" type=\"text\" value=\"(?<v>[^\"]*)\"", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(10));
        Assert.True(value.Success, "no input " + id);
        return value.Groups["v"].Value;
    }

    // 1. Stall: GET /__stall answers at once while off, after N s while on, at once again after the reset.
    [Fact]
    public async Task Stall_AnswersAfterTheDelayWhileOnAndAtOnceAfterResetAsync()
    {
        _ = await TimedGetAsync("/__stall");
        TimeSpan off = await TimedGetAsync("/__stall");

        HttpStatusCode set = await PostStatusAsync("/__stall?seconds=0.8");
        TimeSpan delay = _server.StallDelay;
        TimeSpan stalled = await TimedGetAsync("/__stall");

        await _server.ResetSwitchesAsync();
        TimeSpan reset = _server.StallDelay;
        TimeSpan after = await TimedGetAsync("/__stall");

        _server.StallDelay = TimeSpan.FromMilliseconds(300);
        TimeSpan member = await TimedGetAsync("/__stall");
        HttpStatusCode bad = await PostStatusAsync("/__stall?seconds=soon");
        string page = await PageAsync("/__stall");

        Assert.InRange(off, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal(TimeSpan.FromSeconds(0.8), delay);
        Assert.InRange(stalled, TimeSpan.FromMilliseconds(750), TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.Zero, reset);
        Assert.InRange(after, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
        Assert.InRange(member, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        Assert.Contains("<h1 id=\"up\">up</h1>", page, StringComparison.Ordinal);
    }

    // 2. Status 500 on a screen: the chosen screen page answers 500 at both of its URLs, the others and its wrapper 200.
    [Fact]
    public async Task ScreenFail_TheChosenScreenPageAnswers500UntilResetAsync()
    {
        HttpStatusCode before = await GetStatusAsync("/screen/SO301000");

        HttpStatusCode set = await PostStatusAsync("/__screen-500/SO301000");
        await _server.FailScreenAsync("TB301000");
        HttpStatusCode page = await GetStatusAsync("/screen/SO301000");
        HttpStatusCode rootPage = await GetStatusAsync("/Scripts/Screens/SO301000.html");
        HttpStatusCode side = await GetStatusAsync(ToolbarPage);
        HttpStatusCode other = await GetStatusAsync("/screen/AR301000");
        HttpStatusCode wrapper = await GetStatusAsync("/ui/wrappers/SO301000");
        HttpStatusCode bad = await PostStatusAsync("/__screen-500/so-1");

        HttpStatusCode reset = await PostStatusAsync("/__reset");
        HttpStatusCode pageAfter = await GetStatusAsync("/screen/SO301000");
        HttpStatusCode sideAfter = await GetStatusAsync(ToolbarPage);

        Assert.Equal(HttpStatusCode.OK, before);
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal(HttpStatusCode.InternalServerError, page);
        Assert.Equal(HttpStatusCode.InternalServerError, rootPage);
        Assert.Equal(HttpStatusCode.InternalServerError, side);
        Assert.Equal(HttpStatusCode.OK, other);
        Assert.Equal(HttpStatusCode.OK, wrapper);
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(HttpStatusCode.OK, pageAfter);
        Assert.Equal(HttpStatusCode.OK, sideAfter);
    }

    // 3. Login lost mid-run: after N more screen pages the sessions end and the screen pages redirect to /__login/home,
    // until a new login; the route loses it at once, the reset ends that.
    [Fact]
    public async Task LoseLogin_AfterNScreenPagesTheSiteIsLoggedOutUntilANewLoginOrResetAsync()
    {
        CookieContainer cookies = new();
        using SocketsHttpHandler handler = new() { UseProxy = false, AllowAutoRedirect = false, CookieContainer = cookies };
        using HttpClient http = new(handler) { BaseAddress = _server.BaseAddress };
        async Task<string> HomeAsync() => await http.GetStringAsync(Rel("/__login/home"), Ct);
        async Task<(HttpStatusCode Status, string? Location)> ScreenAsync(string path)
        {
            using HttpResponseMessage response = await http.GetAsync(Rel(path), Ct);
            return (response.StatusCode, response.Headers.Location?.OriginalString);
        }

        using HttpResponseMessage login = await http.GetAsync(Rel("/__login/auto"), Ct);
        string signedIn = await HomeAsync();

        await _server.LoseLoginAsync(afterRequests: 2);
        (HttpStatusCode first, _) = await ScreenAsync("/screen/SO301000");
        string afterFirst = await HomeAsync();
        (HttpStatusCode second, _) = await ScreenAsync(FieldPage);
        string afterSecond = await HomeAsync();
        (HttpStatusCode lost, string? location) = await ScreenAsync("/screen/SO301000");
        (HttpStatusCode lostRoot, _) = await ScreenAsync("/Scripts/Screens/TB301000.html");

        using HttpResponseMessage relogin = await http.GetAsync(Rel("/__login/auto"), Ct);
        (HttpStatusCode back, _) = await ScreenAsync("/screen/SO301000");
        string signedInAgain = await HomeAsync();

        HttpStatusCode route = await PostStatusAsync("/__lose-login");
        (HttpStatusCode lostAtOnce, _) = await ScreenAsync("/screen/SO301000");
        string signedOutAtOnce = await HomeAsync();
        HttpStatusCode bad = await PostStatusAsync("/__lose-login?after=many");
        _ = await PostStatusAsync("/__reset");
        (HttpStatusCode afterReset, _) = await ScreenAsync("/screen/SO301000");

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains("id=\"signed-in\"", signedIn, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, first);
        Assert.Contains("id=\"signed-in\"", afterFirst, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, second);
        Assert.Contains("id=\"signed-out\"", afterSecond, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, lost);
        Assert.Equal("/__login/home", location);
        Assert.Equal(HttpStatusCode.Redirect, lostRoot);
        Assert.Equal(HttpStatusCode.Redirect, relogin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, back);
        Assert.Contains("id=\"signed-in\"", signedInAgain, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, route);
        Assert.Equal(HttpStatusCode.Redirect, lostAtOnce);
        Assert.Contains("id=\"signed-out\"", signedOutAtOnce, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        Assert.Equal(HttpStatusCode.OK, afterReset);
    }

    // 4. A selector whose shown text differs from its code: the page shows the description, its load answer carries the
    // code; off, the page is the one of today. The page fetches its load answer on and off.
    [Fact]
    public async Task SelectorDescription_ThePageShowsTheTextAndTheLoadAnswerCarriesTheCodeAsync()
    {
        string off = await PageAsync(FieldPage);

        HttpStatusCode set = await PostStatusAsync("/__selector-description");
        string on = await PageAsync(FieldPage);
        string load = await PageAsync("/api/screen/FV301000/load");
        using JsonDocument loadJson = JsonDocument.Parse(load);

        await _server.ResetSwitchesAsync();
        string after = await PageAsync(FieldPage);

        Assert.Contains("<qp-selector><input type=\"text\" value=\"UPSGROUND - UPS Ground\"></qp-selector>", off, StringComparison.Ordinal);
        Assert.Contains("fetch('/api/screen/FV301000/load')", off, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Contains("<qp-selector><input type=\"text\" value=\"UPS Ground\"></qp-selector>", on, StringComparison.Ordinal);
        Assert.DoesNotContain("UPSGROUND - UPS Ground", on, StringComparison.Ordinal);
        Assert.Contains("fetch('/api/screen/FV301000/load')", on, StringComparison.Ordinal);
        Assert.Equal("UPSGROUND", loadJson.RootElement.GetProperty("fields").GetProperty("ShipVia").GetString());
        Assert.DoesNotContain("UPS Ground", load, StringComparison.Ordinal);
        Assert.Equal(off, after);
    }

    // 4b. The clean page (no switch) fetches its load answer on load (the clean-page net route), and that answer
    // carries the code of Ship Via while the page shows its text and code.
    [Fact]
    public async Task CleanPage_FetchesItsLoadAnswerWhichCarriesTheCodeAsync()
    {
        string page = await PageAsync(FieldPage);
        string load = await PageAsync("/api/screen/FV301000/load");
        using JsonDocument loadJson = JsonDocument.Parse(load);

        Assert.Contains("<qp-selector><input type=\"text\" value=\"UPSGROUND - UPS Ground\"></qp-selector>", page, StringComparison.Ordinal);
        Assert.Contains("(function(){fetch('/api/screen/FV301000/load')", page, StringComparison.Ordinal);
        Assert.Equal("UPSGROUND", loadJson.RootElement.GetProperty("fields").GetProperty("ShipVia").GetString());
    }

    // 5. A field that moves to another tab:Ship Via is on Totals while on, on Shipping off; the wrapper does not move.
    [Fact]
    public async Task MoveField_ShipViaIsOnAnotherTabWhileOnAsync()
    {
        string off = await PageAsync(TabPage);
        string wrapperOff = await PageAsync("/ui/wrappers/TS301000");

        await _server.MoveFieldAsync();
        string on = await PageAsync(TabPage);
        string wrapperOn = await PageAsync("/ui/wrappers/TS301000");

        HttpStatusCode reset = await PostStatusAsync("/__reset");
        string after = await PageAsync(TabPage);

        Assert.Equal("tab-Shipping", TabOf(off, "edShipping-ShipVia"));
        Assert.Equal("tab-Totals", TabOf(on, "edShipping-ShipVia"));
        _ = Assert.Single(ShipViaId.Matches(on));
        Assert.Equal("tab-Shipping", TabOf(on, "edShipping-ShipDate"));
        Assert.Equal(wrapperOff, wrapperOn);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(off, after);
    }

    // 5b. A field that moved and left a stale copy (a stale first-route read): while on, Ship Via is on
    // Totals as edTotals-ShipVia with UPS-2DAY, and edShipping-ShipVia stays on Shipping with FEDEX-GROUND; set through
    // its route; the wrapper does not move; off, the page of a fresh site.
    [Fact]
    public async Task MoveFieldStale_TheNewValueIsOnTotalsAndTheStaleCopyOnShippingAsync()
    {
        string off = await PageAsync(TabPage);
        string wrapperOff = await PageAsync("/ui/wrappers/TS301000");

        HttpStatusCode set = await PostStatusAsync("/__move-field-stale");
        string on = await PageAsync(TabPage);
        string wrapperOn = await PageAsync("/ui/wrappers/TS301000");

        HttpStatusCode reset = await PostStatusAsync("/__reset");
        string after = await PageAsync(TabPage);

        await _server.MoveFieldStaleAsync();
        string member = await PageAsync(TabPage);
        await _server.ResetSwitchesAsync();

        Assert.Equal(HttpStatusCode.OK, set);
        Assert.DoesNotContain("edTotals-ShipVia", off, StringComparison.Ordinal);
        Assert.Equal("tab-Totals", TabOf(on, "edTotals-ShipVia"));
        Assert.Equal("tab-Shipping", TabOf(on, "edShipping-ShipVia"));
        Assert.Contains("id=\"edTotals-ShipVia\" type=\"text\" value=\"UPS-2DAY\"", on, StringComparison.Ordinal);
        Assert.Contains("id=\"edShipping-ShipVia\" type=\"text\" value=\"FEDEX-GROUND\"", on, StringComparison.Ordinal);
        _ = Assert.Single(ShipViaId.Matches(on));
        Assert.Equal(wrapperOff, wrapperOn);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(off, after);
        Assert.Equal(on, member);
    }

    // 6. An action whose effect differs from its name: the button of Save posts to the route of Hold while on. The
    // click itself is not run here (no browser in this project): the page's own route map is what the click follows.
    [Fact]
    public async Task SwapAction_TheSaveButtonPostsToTheRouteOfHoldAsync()
    {
        string off = await PageAsync(ToolbarPage);

        HttpStatusCode set = await PostStatusAsync("/__swap-action");
        string on = await PageAsync(ToolbarPage);

        await _server.ResetSwitchesAsync();
        string after = await PageAsync(ToolbarPage);

        Assert.Equal("save", SaveRouteOf(off));
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal("hold", SaveRouteOf(on));
        Assert.Contains("data-cmd=\"Save\"", on, StringComparison.Ordinal);
        Assert.Contains("\"putOnHold\":\"hold\"", on, StringComparison.Ordinal);
        Assert.Contains("\"SaveCloseToList\":\"saveclose\"", on, StringComparison.Ordinal);
        Assert.Equal(off, after);
    }

    // 7. A value that alternates per load: External Ref is EXT-1 on odd loads and EXT-2 on even ones while on. A load is
    // a page load of the browser (a document navigation).
    [Fact]
    public async Task AlternateValue_ExternalRefAlternatesPerLoadWhileOnAsync()
    {
        string off = await LoadAsync(FieldPage);
        string offAgain = await LoadAsync(FieldPage);

        await _server.AlternateValueAsync();
        List<string> on = [];
        for (int load = 0; load < 4; load++)
        {
            on.Add(ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value);
        }

        HttpStatusCode reset = await PostStatusAsync("/__reset");
        string after = await LoadAsync(FieldPage);
        string afterAgain = await LoadAsync(FieldPage);
        HttpStatusCode route = await PostStatusAsync("/__alternate");
        string routeFirst = ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value;
        string routeSecond = ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value;

        Assert.Equal("EXT-1", ExternalRefValue.Match(off).Groups["v"].Value);
        Assert.Equal(off, offAgain);
        Assert.Equal(["EXT-1", "EXT-2", "EXT-1", "EXT-2"], on);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(off, after);
        Assert.Equal(off, afterAgain);
        Assert.Equal(HttpStatusCode.OK, route);
        Assert.Equal("EXT-1", routeFirst);
        Assert.Equal("EXT-2", routeSecond);
    }

    // A GET of the page that is no page load (a fetch of the browser context, which reads the page without showing it)
    // moves the alternation by nothing and shows the value of the switch off; the page loads around it alternate as if
    // it had not come.
    [Fact]
    public async Task AlternateValue_AGetThatIsNoPageLoad_CountsNoLoadAsync()
    {
        await _server.AlternateValueAsync();

        string first = ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value;
        string fetched = ExternalRefValue.Match(await PageAsync(FieldPage)).Groups["v"].Value;
        string fetchedAgain = ExternalRefValue.Match(await PageAsync(FieldPage)).Groups["v"].Value;
        string second = ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value;
        string third = ExternalRefValue.Match(await LoadAsync(FieldPage)).Groups["v"].Value;

        Assert.Equal(("EXT-1", "EXT-2", "EXT-1"), (first, second, third));
        Assert.Equal(("EXT-1", "EXT-1"), (fetched, fetchedAgain));
        Assert.Equal(
            [true, false, false, true, true],
            _server.RequestLog.Where(request => request.Path is FieldPage).Select(request => request.Navigation));
    }

    // 8. A value that turns right after N ms: Customer Order is PO-00 at load and the page sets PO-77 N ms later. The
    // turn runs in the page (no browser in this project): the served script is checked, its value and its delay.
    [Fact]
    public async Task TurnLate_CustomerOrderIsWrongAtLoadAndTurnsRightAfterNMsAsync()
    {
        string off = await PageAsync(FieldPage);

        HttpStatusCode set = await PostStatusAsync("/__turn-late?ms=300");
        string on = await PageAsync(FieldPage);
        await _server.TurnValueLateAsync(TimeSpan.FromMilliseconds(250));
        string member = await PageAsync(FieldPage);
        HttpStatusCode bad = await PostStatusAsync("/__turn-late?ms=-5");

        await _server.ResetSwitchesAsync();
        string after = await PageAsync(FieldPage);

        const string Turn = "var c=document.querySelector('#edCurrentDocument-CustomerOrder input');c.setAttribute('value','PO-77');c.value='PO-77';}";
        Assert.Equal("PO-77", CustomerOrderValue.Match(off).Groups["v"].Value);
        Assert.DoesNotContain(Turn, off, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal("PO-00", CustomerOrderValue.Match(on).Groups["v"].Value);
        Assert.Contains("setTimeout(function(){" + Turn + ",300);", on, StringComparison.Ordinal);
        Assert.Contains(Turn + ",250);", member, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        Assert.Equal(off, after);
    }

    // 9. A save that lands while its answer is cut: the posted form fields are applied (the page shows them), then the
    // connection drops with no answer; off, a save answers and changes nothing.
    [Fact]
    public async Task CutSave_TheSaveIsAppliedAndItsAnswerIsCutAsync()
    {
        const string Body = "{\"command\":\"Save\",\"fields\":{\"edOrder-Description\":\"landed note\",\"edOrder-CustomerName\":\"Acme\",\"not-a-field\":\"x\"}}";
        string off = await PageAsync(ToolbarPage);
        using StringContent offContent = new(Body, Encoding.UTF8, "application/json");
        using HttpResponseMessage offSave = await _http.PostAsync(Rel(ToolbarSave), offContent, Ct);
        string offAfterSave = await PageAsync(ToolbarPage);

        await _server.CutSaveAnswerAsync();
        string onBefore = await PageAsync(ToolbarPage);

        // A connection of its own: a cut on a reused connection may be retried by the client.
        using (SocketsHttpHandler fresh = new() { UseProxy = false })
        using (HttpClient freshHttp = new(fresh) { BaseAddress = _server.BaseAddress })
        using (StringContent onContent = new(Body, Encoding.UTF8, "application/json"))
        {
            _ = await Assert.ThrowsAsync<HttpRequestException>(async () => await freshHttp.PostAsync(Rel(ToolbarSave), onContent, Ct));
        }

        string landed = await PageAsync(ToolbarPage);
        int saves = _server.RequestedPaths.Count(path => path is ToolbarSave);

        HttpStatusCode reset = await PostStatusAsync("/__reset");
        string after = await PageAsync(ToolbarPage);
        HttpStatusCode route = await PostStatusAsync("/__cut-save");

        Assert.Equal(HttpStatusCode.OK, offSave.StatusCode);
        Assert.Contains("\"status\":\"Saved\"", await offSave.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(off, offAfterSave);
        Assert.Equal(string.Empty, FieldValue(off, "edOrder-Description"));
        Assert.DoesNotContain("fields:edited()", off, StringComparison.Ordinal);
        Assert.Contains("body:JSON.stringify({command:cmd,fields:edited()})", onBefore, StringComparison.Ordinal);
        Assert.Contains("'x-click':page+'.'+clicks", onBefore, StringComparison.Ordinal);
        Assert.DoesNotContain("x-click", off, StringComparison.Ordinal);
        Assert.Equal("landed note", FieldValue(landed, "edOrder-Description"));
        Assert.Equal("Acme", FieldValue(landed, "edOrder-CustomerName"));
        Assert.DoesNotContain("not-a-field", landed, StringComparison.Ordinal);
        Assert.Equal(2, saves);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(off, after);
        Assert.Equal(HttpStatusCode.OK, route);
    }

    // One /__reset turns every fault switch off at once.
    [Fact]
    public async Task Reset_TurnsEveryFaultSwitchOffAsync()
    {
        string field = await PageAsync(FieldPage);
        string tab = await PageAsync(TabPage);
        string toolbar = await PageAsync(ToolbarPage);
        string[] routes =
        [
            "/__stall?seconds=30", "/__screen-500/AR301000", "/__lose-login?after=1000", "/__selector-description",
            "/__move-field", "/__swap-action", "/__alternate", "/__turn-late?ms=500", "/__cut-save",
        ];
        List<HttpStatusCode> set = [];
        foreach (string route in routes)
        {
            set.Add(await PostStatusAsync(route));
        }

        HttpStatusCode failed = await GetStatusAsync("/screen/AR301000");
        await _server.LoseLoginAsync();

        // The client follows the redirect of a lost login to the login page.
        _ = await GetStatusAsync("/screen/SO301000");
        string lastPath = _server.RequestedPaths[^1];
        HttpStatusCode reset = await PostStatusAsync("/__reset");

        Assert.All(set, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.Equal(HttpStatusCode.InternalServerError, failed);
        Assert.Equal("/__login/home", lastPath);
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Equal(TimeSpan.Zero, _server.StallDelay);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync("/screen/AR301000"));
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync("/screen/SO301000"));
        Assert.Equal(field, await LoadAsync(FieldPage));
        Assert.Equal(field, await LoadAsync(FieldPage));
        Assert.Equal(tab, await PageAsync(TabPage));
        Assert.Equal(toolbar, await PageAsync(ToolbarPage));
    }

    // The control routes answer only to POST (GET /__stall is the stalled page itself).
    [Theory]
    [InlineData("/__screen-500/SO301000")]
    [InlineData("/__lose-login")]
    [InlineData("/__selector-description")]
    [InlineData("/__move-field")]
    [InlineData("/__swap-action")]
    [InlineData("/__alternate")]
    [InlineData("/__turn-late?ms=1")]
    [InlineData("/__cut-save")]
    public async Task FaultRoutes_AnswerOnlyToPostAsync(string route)
    {
        HttpStatusCode get = await GetStatusAsync(route);

        Assert.Equal(HttpStatusCode.NotFound, get);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync("/screen/SO301000"));
    }
}
