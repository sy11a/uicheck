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

    // The page of the dashboards answers 200 whatever its query, and never writes the query into the page.
    [Theory]
    [InlineData("/")]
    [InlineData("/AcuDemo/")]
    public async Task DashboardPage_AnswersAStaticPageAsync(string root)
    {
        using HttpResponseMessage response = await _http.GetAsync(
            Rel(root + DashboardLab.PagePath + "?id=" + DashboardLab.CustomerViewGuid + "&x=%3Cscript%3E"),
            Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("dashboard lab", body, StringComparison.Ordinal);
        Assert.DoesNotContain(DashboardLab.CustomerViewGuid, body, StringComparison.Ordinal);
        Assert.DoesNotContain("script", body, StringComparison.Ordinal);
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
