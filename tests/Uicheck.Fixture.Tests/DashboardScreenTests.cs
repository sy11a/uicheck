using System.Globalization;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The site map of the dashboards and the page of the dashboards, at the root and in the virtual directory /AcuDemo: the
// site map only to a signed-in client, flat at the root and a tree in the virtual directory, its switches and their
// reset, the page of the dashboards and the 404 of the page of a dashboard id.
public sealed class DashboardScreenTests : IAsyncLifetime
{
    private FixtureServer _server = null!;
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        // Straight to the loopback server (no system proxy), no redirect followed, the login cookie kept.
        _handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, CookieContainer = new CookieContainer() };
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

    private async Task SignInAsync()
    {
        using HttpResponseMessage login = await _http.GetAsync(Rel("/__login/auto"), Ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }

    private async Task<HttpStatusCode> PostStatusAsync(string path)
    {
        using StringContent content = new(string.Empty);
        using HttpResponseMessage response = await _http.PostAsync(Rel(path), content, Ct);
        return response.StatusCode;
    }

    // The site map at a root, which must answer 200 with JSON.
    private async Task<JsonDocument> SiteMapAsync(string root)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(root + DashboardLab.SiteMapPath), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Ct));
    }

    // The node objects of a site map at any depth: the objects with a screenID.
    private static List<JsonElement> Nodes(JsonElement element)
    {
        List<JsonElement> nodes = [];
        Walk(element, nodes);
        return nodes;
    }

    private static void Walk(JsonElement element, List<JsonElement> nodes)
    {
        if (element.ValueKind is JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                Walk(item, nodes);
            }

            return;
        }

        if (element.ValueKind is not JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("screenID", out _))
        {
            nodes.Add(element);
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            Walk(property.Value, nodes);
        }
    }

    private static string Text(JsonElement node, string name) => node.GetProperty(name).GetString()!;

    private static string[] Urls(List<JsonElement> nodes, string screen) =>
        [.. nodes.Where(node => Text(node, "screenID") == screen).Select(node => Text(node, "url"))];

    [Theory]
    [InlineData("/")]
    [InlineData("/AcuDemo/")]
    public async Task SiteMap_SignedOut_RedirectsToTheLoginAsync(string root)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(root + DashboardLab.SiteMapPath), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/__login/home", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task SiteMap_AfterTheSessionsEnd_RedirectsToTheLoginAsync()
    {
        await SignInAsync();
        _server.InvalidateLoginSessions();

        using HttpResponseMessage response = await _http.GetAsync(Rel("/" + DashboardLab.SiteMapPath), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task SiteMap_AtTheRoot_IsAFlatArrayOfTheNodesAsync()
    {
        await SignInAsync();

        using JsonDocument map = await SiteMapAsync("/");
        List<JsonElement> nodes = Nodes(map.RootElement);
        const string page = "/" + DashboardLab.PagePath + "?id=";
        string port = _server.BaseAddress.Port.ToString(CultureInfo.InvariantCulture);

        Assert.Equal(JsonValueKind.Array, map.RootElement.ValueKind);
        Assert.All(map.RootElement.EnumerateArray(), node => Assert.True(node.TryGetProperty("screenID", out _)));
        Assert.All(nodes, node =>
        {
            foreach (string field in (string[])["nodeID", "screenID", "title", "url", "favorite", "pinned", "canAddNewRecord"])
            {
                Assert.True(node.TryGetProperty(field, out _), field);
            }
        });
        Assert.Equal([page + DashboardLab.CustomerViewGuid], Urls(nodes, DashboardLab.CustomerViewId));
        Assert.Equal(DashboardLab.CustomerViewTitle, Text(nodes.Single(node => Text(node, "screenID") == DashboardLab.CustomerViewId), "title"));
        Assert.Equal([page + DashboardLab.SecondGuid], Urls(nodes, DashboardLab.SecondId));
        Assert.Equal(["/Main?ScreenId=" + DashboardLab.ScreenId], Urls(nodes, DashboardLab.ScreenId));
        Assert.Equal(["http://localhost:" + port + page + DashboardLab.SecondGuid], Urls(nodes, DashboardLab.OffOriginId));
        Assert.Equal([page + "not-a-guid"], Urls(nodes, DashboardLab.BadGuidId));
        Assert.Equal(
            [page + DashboardLab.DuplicateGuidOne, page + DashboardLab.DuplicateGuidTwo],
            Urls(nodes, DashboardLab.DuplicateId));
        Assert.Equal(300, DashboardLab.LongTitle.Length);
        Assert.Equal(DashboardLab.LongTitle, Text(nodes.Single(node => Text(node, "screenID") == DashboardLab.LongTitleId), "title"));
        Assert.Equal(DashboardLab.FieldTitle, Text(nodes.Single(node => Text(node, "screenID") == DashboardLab.FieldTitleId), "title"));
        Assert.Empty(Urls(nodes, DashboardLab.LateId));
    }

    [Fact]
    public async Task SiteMap_InTheVirtualDirectory_IsATreeWithTheUrlsOfTheDirectoryAsync()
    {
        await SignInAsync();

        using JsonDocument map = await SiteMapAsync("/AcuDemo/");
        List<JsonElement> nodes = Nodes(map.RootElement);
        const string page = "/AcuDemo/" + DashboardLab.PagePath + "?id=";

        // The top holds folders only: no screenID, no url, their nodes below them.
        Assert.All(map.RootElement.EnumerateArray(), folder =>
        {
            Assert.False(folder.TryGetProperty("screenID", out _));
            Assert.False(folder.TryGetProperty("url", out _));
            Assert.True(folder.TryGetProperty("children", out _));
        });
        Assert.Equal([page + DashboardLab.CustomerViewGuid], Urls(nodes, DashboardLab.CustomerViewId));
        Assert.Equal(["/AcuDemo/Main?ScreenId=" + DashboardLab.ScreenId], Urls(nodes, DashboardLab.ScreenId));
        Assert.Equal(2, Urls(nodes, DashboardLab.DuplicateId).Length);
    }

    [Fact]
    public async Task SiteMapAdd_ListsTheLateDashboardUntilTheResetAsync()
    {
        await SignInAsync();
        const string page = "/" + DashboardLab.PagePath + "?id=";

        HttpStatusCode set = await PostStatusAsync("/__sitemap-add");
        using JsonDocument added = await SiteMapAsync("/");
        using JsonDocument addedVirtual = await SiteMapAsync("/AcuDemo/");
        HttpStatusCode reset = await PostStatusAsync("/__reset");
        using JsonDocument after = await SiteMapAsync("/");
        await _server.AddLateDashboardAsync();
        using JsonDocument member = await SiteMapAsync("/");

        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal([page + DashboardLab.LateGuid], Urls(Nodes(added.RootElement), DashboardLab.LateId));
        Assert.Equal(["/AcuDemo" + page + DashboardLab.LateGuid], Urls(Nodes(addedVirtual.RootElement), DashboardLab.LateId));
        Assert.Equal(HttpStatusCode.OK, reset);
        Assert.Empty(Urls(Nodes(after.RootElement), DashboardLab.LateId));
        _ = Assert.Single(Urls(Nodes(member.RootElement), DashboardLab.LateId));
    }

    // The switch adds a dashboard node for the served screen id; its screen node stays.
    [Fact]
    public async Task SiteMapShadow_ListsTheScreenIdAlsoAsADashboardUntilTheResetAsync()
    {
        await SignInAsync();
        const string page = "/" + DashboardLab.PagePath + "?id=";

        using JsonDocument before = await SiteMapAsync("/");
        HttpStatusCode set = await PostStatusAsync("/__sitemap-shadow");
        using JsonDocument shadowed = await SiteMapAsync("/");
        using JsonDocument shadowedVirtual = await SiteMapAsync("/AcuDemo/");
        await _server.ResetSwitchesAsync();
        using JsonDocument after = await SiteMapAsync("/");
        await _server.ShadowScreenAsync();
        using JsonDocument member = await SiteMapAsync("/");

        Assert.Equal(["/Main?ScreenId=" + DashboardLab.ScreenId], Urls(Nodes(before.RootElement), DashboardLab.ScreenId));
        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal(
            [page + DashboardLab.ShadowGuid, "/Main?ScreenId=" + DashboardLab.ScreenId],
            Urls(Nodes(shadowed.RootElement), DashboardLab.ScreenId));
        Assert.Contains("/AcuDemo" + page + DashboardLab.ShadowGuid, Urls(Nodes(shadowedVirtual.RootElement), DashboardLab.ScreenId), StringComparer.Ordinal);
        Assert.Equal(DashboardLab.ShadowTitle, Text(Nodes(shadowed.RootElement).First(node => Text(node, "url") == page + DashboardLab.ShadowGuid), "title"));
        _ = Assert.Single(Urls(Nodes(after.RootElement), DashboardLab.ScreenId));
        Assert.Equal(2, Urls(Nodes(member.RootElement), DashboardLab.ScreenId).Length);
    }

    [Fact]
    public async Task SiteMap500_AnswersAServerErrorUntilTheResetAsync()
    {
        await SignInAsync();

        HttpStatusCode set = await PostStatusAsync("/__sitemap-500");
        using HttpResponseMessage failed = await _http.GetAsync(Rel("/" + DashboardLab.SiteMapPath), Ct);
        using HttpResponseMessage failedVirtual = await _http.GetAsync(Rel("/AcuDemo/" + DashboardLab.SiteMapPath), Ct);
        await _server.ResetSwitchesAsync();
        using JsonDocument after = await SiteMapAsync("/");
        await _server.FailSiteMapAsync();
        using HttpResponseMessage member = await _http.GetAsync(Rel("/" + DashboardLab.SiteMapPath), Ct);

        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, failedVirtual.StatusCode);
        Assert.NotEmpty(Nodes(after.RootElement));
        Assert.Equal(HttpStatusCode.InternalServerError, member.StatusCode);
    }

    // The padded site map is still JSON with every node, one byte over 8 MiB, and sent without a length.
    [Theory]
    [InlineData("/")]
    [InlineData("/AcuDemo/")]
    public async Task SiteMapBig_IsOneByteOverEightMebibytesWithoutALengthAsync(string root)
    {
        await SignInAsync();

        HttpStatusCode set = await PostStatusAsync("/__sitemap-big");
        using HttpResponseMessage response = await _http.GetAsync(Rel(root + DashboardLab.SiteMapPath), Ct);
        byte[] body = await response.Content.ReadAsByteArrayAsync(Ct);
        using JsonDocument map = JsonDocument.Parse(body);
        await _server.ResetSwitchesAsync();
        using JsonDocument after = await SiteMapAsync(root);

        Assert.Equal(HttpStatusCode.OK, set);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TransferEncodingChunked);
        Assert.Equal((8 * 1024 * 1024) + 1, DashboardLab.BigSiteMapBytes);
        Assert.Equal(DashboardLab.BigSiteMapBytes, body.Length);
        _ = Assert.Single(Urls(Nodes(map.RootElement), DashboardLab.CustomerViewId));
        Assert.True(after.RootElement.GetRawText().Length < 64 * 1024);
    }

    // The page of the dashboards answers 200 whatever its query, the same page for every query: it never writes the
    // query into the page, and names no dashboard itself (its script reads the structure of the dashboard).
    [Theory]
    [InlineData("/")]
    [InlineData("/AcuDemo/")]
    public async Task DashboardPage_AnswersAStaticPageAsync(string root)
    {
        using HttpResponseMessage response = await _http.GetAsync(
            Rel(root + DashboardLab.PagePath + "?id=" + DashboardLab.CustomerViewGuid + "&x=%3Cb%3Einjected"),
            Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);
        using HttpResponseMessage bare = await _http.GetAsync(Rel(root + DashboardLab.PagePath), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("dashboard lab", body, StringComparison.Ordinal);
        Assert.Contains("qp-dashboard-container", body, StringComparison.Ordinal);
        Assert.DoesNotContain(DashboardLab.CustomerViewGuid, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DashboardLab.SecondGuid, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("injected", body, StringComparison.Ordinal);
        Assert.Equal(body, await bare.Content.ReadAsStringAsync(Ct));
    }

    // The page of the dashboards builds the widgets the widget reads name, with the GUIDs of the lab in the case the lab
    // writes them, the size of the tile Margin, the class that hides a widget, a widget id that holds no GUID and a
    // type token no reader knows. The page asks for nothing for them: the requests of the page stay as they were.
    [Fact]
    public async Task DashboardPage_HoldsTheWidgetsOfTheWidgetReadsAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel("/" + DashboardLab.PagePath), Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);

        string[] guids =
        [
            DashboardLab.OrdersTableWidgetGuid, DashboardLab.MarginWidgetGuid, DashboardLab.TwinShownWidgetGuid,
            DashboardLab.TwinHiddenWidgetGuid, DashboardLab.EmptySlotWidgetGuid, DashboardLab.HeaderWidgetGuid,
        ];
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.All(guids, guid => Assert.Contains("id: '" + guid + "'", body, StringComparison.Ordinal));
        Assert.Contains(
            "width:" + DashboardLab.MarginWidth.ToString(CultureInfo.InvariantCulture) + "px;height:"
                + DashboardLab.MarginHeight.ToString(CultureInfo.InvariantCulture) + "px",
            body,
            StringComparison.Ordinal);
        // The stock grid Open Orders is the first widget of kind a: the counted GUID 1.
        Assert.Equal("00000000-0000-4000-8000-000000000001", DashboardLab.OrdersGridWidgetGuid);
        Assert.Contains("'00000000-0000-4000-8000-' + String(widgets).padStart(12, '0')", body, StringComparison.Ordinal);
        int grid = body.IndexOf("const orders = widget(box, 'Open Orders', 'grid');", StringComparison.Ordinal);
        Assert.InRange(grid, 0, body.IndexOf("widget(box, 'Revenue', 'kpi')", StringComparison.Ordinal));
        Assert.Contains(".aurelia-hide{display:none !important}", body, StringComparison.Ordinal);
        Assert.Contains("{ id: 'not-a-guid' }", body, StringComparison.Ordinal);
        Assert.Contains("'brand-new-kind'", body, StringComparison.Ordinal);
        Assert.Contains("widget(box, 'Open Orders', 'table'", body, StringComparison.Ordinal);
        Assert.Contains("readsA(box);", body, StringComparison.Ordinal);
    }

    // The structure names the kind of the dashboard of a GUID (any case) and the links below the root it was asked at.
    [Theory]
    [InlineData("/", DashboardLab.CustomerViewGuid, "a")]
    [InlineData("/", "6f9619ff-8b86-d011-b42d-00c04fc964ff", "a")]
    [InlineData("/", DashboardLab.SecondGuid, "b")]
    [InlineData("/", DashboardLab.EmptyGuid, "empty")]
    [InlineData("/", DashboardLab.LongTitleGuid, "plain")]
    [InlineData("/AcuDemo/", DashboardLab.CustomerViewGuid, "a")]
    [InlineData("/", DashboardLab.SlowGuid, "slow")]
    [InlineData("/", DashboardLab.ForgetGuid, "forget")]
    [InlineData("/", DashboardLab.PollGuid, "poll")]
    public async Task Structure_NamesTheKindOfTheDashboardAsync(string root, string id, string kind)
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel(root + "ui/dashboards/" + id + "/structure"), Ct);
        using JsonDocument structure = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Ct));
        JsonElement body = structure.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(kind, body.GetProperty("kind").GetString());
        Assert.Equal(root + DashboardLab.PagePath + "?id=" + DashboardLab.SecondGuid, body.GetProperty("toB").GetString());
        Assert.Equal(root + DashboardLab.PagePath + "?id=" + DashboardLab.CustomerViewGuid.ToLowerInvariant(), body.GetProperty("toA").GetString());
        Assert.Equal(DashboardLab.DataDelayMs, body.GetProperty("fillMs").GetInt32());
        Assert.Equal(DashboardLab.Burst, body.GetProperty("burst").GetInt32());
        Assert.Equal(DashboardLab.EdgeBurst, body.GetProperty("edgeBurst").GetInt32());
        Assert.Equal(DashboardLab.OverflowBurst, body.GetProperty("overflowBurst").GetInt32());
    }

    // With the data delay at 0 the rows, a refresh, a burst and the first request answer at once; the late total too
    // with its delay at 0. A reset puts the delays back.
    [Fact]
    public async Task Data_WithTheDelaysAtZero_AnswersAtOnceAndTheResetPutsThemBackAsync()
    {
        const string one = "/ui/dashboard/" + DashboardLab.CustomerViewGuid + "/";
        HttpStatusCode delay = await PostStatusAsync("/__dashboard-delay?ms=0");
        HttpStatusCode late = await PostStatusAsync("/__late-total-ms?ms=0");
        using StringContent empty = new("{}");
        using HttpResponseMessage rows = await _http.PostAsync(Rel(one + "grid"), empty, Ct);
        using JsonDocument rowsBody = JsonDocument.Parse(await rows.Content.ReadAsByteArrayAsync(Ct));
        HttpStatusCode refresh = await PostStatusAsync(one + "refresh");
        HttpStatusCode first = await PostStatusAsync("/ui/dashboards/" + DashboardLab.CustomerViewGuid);
        using HttpResponseMessage total = await _http.GetAsync(Rel("/__late-total"), Ct);
        string totalBody = await total.Content.ReadAsStringAsync(Ct);
        using JsonDocument zero = await StructureAsync();
        await _server.ResetSwitchesAsync();
        using JsonDocument reset = await StructureAsync();

        Assert.Equal(HttpStatusCode.OK, delay);
        Assert.Equal(HttpStatusCode.OK, late);
        Assert.Equal(HttpStatusCode.OK, rows.StatusCode);
        Assert.Equal(3, rowsBody.RootElement.GetProperty("rows").GetArrayLength());
        Assert.Equal("SO000101", rowsBody.RootElement.GetProperty("rows")[0][0].GetString());
        Assert.Equal(5, rowsBody.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.OK, refresh);
        Assert.Equal(HttpStatusCode.OK, first);
        Assert.Equal("{\"total\":\"1,200\"}", totalBody);
        Assert.Equal(0, zero.RootElement.GetProperty("fillMs").GetInt32());
        Assert.Equal(DashboardLab.DataDelayMs, reset.RootElement.GetProperty("fillMs").GetInt32());
    }

    // The early request of a page answers its text at once, for every dashboard but the slow one; forget answers at
    // once too.
    [Fact]
    public async Task Early_ForADashboardThatIsNotSlow_AnswersAtOnceAsync()
    {
        using StringContent empty = new("{}");
        using HttpResponseMessage early = await _http.PostAsync(Rel("/ui/dashboard/" + DashboardLab.CustomerViewGuid + "/early"), empty, Ct);
        string body = await early.Content.ReadAsStringAsync(Ct);
        HttpStatusCode forget = await PostStatusAsync("/AcuDemo/ui/dashboard/" + DashboardLab.ForgetGuid + "/forget");

        Assert.Equal(HttpStatusCode.OK, early.StatusCode);
        Assert.Equal("{\"text\":\"early done\"}", body);
        Assert.Equal(HttpStatusCode.OK, forget);
    }

    // A switch with a time that is not a whole number of milliseconds up to ten minutes is refused.
    [Theory]
    [InlineData("/__dashboard-delay?ms=-1")]
    [InlineData("/__dashboard-delay?ms=x")]
    [InlineData("/__dashboard-delay")]
    [InlineData("/__late-total-ms?ms=600001")]
    public async Task DelaySwitch_WithABadTime_IsRefusedAsync(string path)
        => Assert.Equal(HttpStatusCode.BadRequest, await PostStatusAsync(path));

    // A request of the dashboard prefixes that names no GUID is no data route: 404.
    [Theory]
    [InlineData("/ui/dashboards/not-a-guid/structure")]
    [InlineData("/ui/dashboard/" + DashboardLab.CustomerViewGuid + "/nothing")]
    public async Task Data_OfAnUnknownRoute_IsNotFoundAsync(string path)
    {
        using StringContent empty = new("{}");
        using HttpResponseMessage response = await _http.PostAsync(Rel(path), empty, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<JsonDocument> StructureAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(Rel("/ui/dashboards/" + DashboardLab.CustomerViewGuid + "/structure"), Ct);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Ct));
    }

    // The page of a dashboard id is no screen: 404, at the root and in the virtual directory.
    [Theory]
    [InlineData("/Scripts/Screens/DB000031.html")]
    [InlineData("/Scripts/Screens/DBLATE01.html")]
    [InlineData("/AcuDemo/Scripts/Screens/DB000031.html")]
    public async Task DashboardIdPage_IsNotFoundAsync(string path)
    {
        await SignInAsync();

        using HttpResponseMessage response = await _http.GetAsync(Rel(path), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // The log keeps the reads of the site map and of the page with their method and query; a GET that is no page load
    // is no navigation.
    [Fact]
    public async Task RequestLog_KeepsTheSiteMapAndThePageWithTheirQueryAsync()
    {
        await SignInAsync();
        _server.ClearRequestLog();

        using JsonDocument map = await SiteMapAsync("/");
        using HttpResponseMessage page = await _http.GetAsync(Rel("/" + DashboardLab.PagePath + "?id=" + DashboardLab.SecondGuid), Ct);

        Assert.Collection(
            _server.RequestLog,
            request => Assert.Equal(("/" + DashboardLab.SiteMapPath, "GET", string.Empty, false), (request.Path, request.Method, request.Query, request.Navigation)),
            request => Assert.Equal(("/" + DashboardLab.PagePath, "GET", "?id=" + DashboardLab.SecondGuid, false), (request.Path, request.Method, request.Query, request.Navigation)));
    }

    // The log keeps the Accept-Encoding header a request carried, and null for a request without one.
    [Fact]
    public async Task RequestLog_KeepsTheAcceptEncodingHeaderAsync()
    {
        await SignInAsync();
        _server.ClearRequestLog();

        using HttpRequestMessage identity = new(HttpMethod.Get, Rel("/" + DashboardLab.SiteMapPath));
        _ = identity.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        using HttpResponseMessage first = await _http.SendAsync(identity, Ct);
        using HttpResponseMessage second = await _http.GetAsync(Rel("/" + DashboardLab.SiteMapPath), Ct);

        Assert.Equal(["identity", null], _server.RequestLog.Select(request => request.AcceptEncoding), StringComparer.Ordinal);
    }
}
