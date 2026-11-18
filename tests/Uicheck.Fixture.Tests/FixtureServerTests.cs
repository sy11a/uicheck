using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Fixture.Tests;

public sealed partial class FixtureServerTests : IAsyncLifetime
{
    private FixtureServer _server = null!;
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await FixtureServer.StartAsync(TestContext.Current.CancellationToken);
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

    [GeneratedRegex("""src="/Scripts/Screens/(?<id>[A-Z0-9]+)\.(?<hash>[0-9a-f]+)\.bundle\.js""" + "\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BundleSrc { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    private async Task<string> GetStringAsync(string path) => await _http.GetStringAsync(Rel(path), Ct);

    private async Task<HttpResponseMessage> GetResponseAsync(string path) => await _http.GetAsync(Rel(path), Ct);

    private async Task<HttpResponseMessage> PostResponseAsync(string path, string body)
    {
        using StringContent content = new(body);
        return await _http.PostAsync(Rel(path), content, Ct);
    }

    private static int Count(string text, string needle) =>
        (text.Length - text.Replace(needle, string.Empty, StringComparison.Ordinal).Length) / needle.Length;

    [Fact]
    public async Task Shell_HasTheLabShapeAsync()
    {
        string html = await GetStringAsync("/");

        Assert.Equal(150, Count(html, "<a href=\"#m"));
        Assert.Equal(8, Count(html, "<button id=\"btn-"));
        Assert.Equal(30, Count(html, "<label for="));
        Assert.Equal(300, Count(html, "<tr><td>"));
        Assert.Equal(10, Count(html, "<th>"));
        Assert.Contains("/static/app.b1.js", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shell_IsCacheableAndRevalidatesTo304Async()
    {
        using HttpResponseMessage first = await GetResponseAsync("/");
        string etag = first.Headers.ETag!.Tag;

        using HttpRequestMessage again = new(HttpMethod.Get, "/");
        _ = again.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using HttpResponseMessage second = await _http.SendAsync(again, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(600), first.Headers.CacheControl!.MaxAge);
        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Fact]
    public async Task Bundle_IsImmutableAndPublishesItsBuildAsync()
    {
        using HttpResponseMessage response = await GetResponseAsync("/static/app.b7.js");
        string js = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TimeSpan.FromDays(365), response.Headers.CacheControl!.MaxAge);
        Assert.Contains(response.Headers.CacheControl.Extensions, e => e.Name is "immutable");
        Assert.Contains("window.__BUILD__ = \"b7\"", js, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Favicon_Answers200Async()
    {
        using HttpResponseMessage response = await GetResponseAsync("/favicon.ico");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Save_Returns78KbSavedWith300LinesAsync()
    {
        using HttpResponseMessage response = await PostResponseAsync("/api/save", "{}");
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.InRange(body.Length, 70_000, 90_000);
        Assert.Equal("Saved", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(300, json.RootElement.GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task Deploy_ChangesBuildAndScreenBundleHashButKeepsTheOldBundleAsync()
    {
        string oldPage = await GetStringAsync("/screen/SO301000");
        Match oldBundle = BundleSrc.Match(oldPage);
        string oldPath = $"/Scripts/Screens/{oldBundle.Groups["id"].Value}.{oldBundle.Groups["hash"].Value}.bundle.js";

        using HttpResponseMessage deploy = await PostResponseAsync("/__deploy", string.Empty);
        await _server.DeployAsync();

        string build = await GetStringAsync("/__build");
        string newPage = await GetStringAsync("/screen/SO301000");
        Match newBundle = BundleSrc.Match(newPage);
        using HttpResponseMessage oldAnswer = await GetResponseAsync(oldPath);

        Assert.Equal(HttpStatusCode.OK, deploy.StatusCode);
        Assert.Equal("b3", _server.Build);
        Assert.Equal("{\"build\":\"b3\"}", build);
        Assert.True(oldBundle.Success);
        Assert.True(newBundle.Success);
        Assert.NotEqual(oldBundle.Groups["hash"].Value, newBundle.Groups["hash"].Value, StringComparer.Ordinal);
        Assert.Equal(HttpStatusCode.OK, oldAnswer.StatusCode);
        Assert.Equal(TimeSpan.FromDays(365), oldAnswer.Headers.CacheControl!.MaxAge);
    }

    [Fact]
    public async Task ScreenShell_StaysCacheableAcrossADeployAsync()
    {
        using HttpResponseMessage first = await GetResponseAsync("/screen/AR301000");
        await _server.DeployAsync();
        using HttpRequestMessage again = new(HttpMethod.Get, "/screen/AR301000");
        _ = again.Headers.TryAddWithoutValidation("If-None-Match", first.Headers.ETag!.Tag);
        using HttpResponseMessage second = await _http.SendAsync(again, Ct);

        Assert.Equal(TimeSpan.FromSeconds(600), first.Headers.CacheControl!.MaxAge);
        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Theory]
    [InlineData("SO301000")]
    [InlineData("AR301000")]
    public async Task Wrappers_HaveTheDocumentedKeysAsync(string screenId)
    {
        using JsonDocument json = JsonDocument.Parse(await GetStringAsync("/ui/wrappers/" + screenId));
        JsonElement root = json.RootElement;
        JsonElement form = root.GetProperty("containers")[0];
        JsonElement grid = root.GetProperty("containers")[1];

        Assert.Equal("QP-FIELDSET", form.GetProperty("controlType").GetString());
        Assert.False(form.GetProperty("isCollection").GetBoolean());
        Assert.InRange(form.GetProperty("fields").GetArrayLength(), 8, 12);
        foreach (JsonElement field in form.GetProperty("fields").EnumerateArray())
        {
            string[] keys = ["id", "fieldName", "viewName", "displayName", "controlType", "dataType", "containerPath", "supportLocalizationPanel"];
            Assert.All(keys, k => Assert.True(field.TryGetProperty(k, out _), k));
            Assert.StartsWith("ed" + field.GetProperty("viewName").GetString() + "-", field.GetProperty("id").GetString(), StringComparison.Ordinal);
        }

        Assert.Equal("QP-GRID", grid.GetProperty("controlType").GetString());
        Assert.True(grid.GetProperty("isCollection").GetBoolean());
        foreach (JsonElement column in grid.GetProperty("fields").EnumerateArray())
        {
            Assert.Matches(@"^grid-\w+_\w+_editor$", column.GetProperty("id").GetString());
        }

        Assert.Contains(root.GetProperty("actions").EnumerateArray(), a => a.GetProperty("actionName").GetString() is "Save");
    }

    [Fact]
    public async Task Wrappers_UnknownScreen_Is404Async()
    {
        using HttpResponseMessage response = await GetResponseAsync("/ui/wrappers/ZZ000000");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("SO301000")]
    [InlineData("AR301000")]
    public async Task ScreenPage_UsesEveryWrapperIdAsADomIdAsync(string screenId)
    {
        string page = await GetStringAsync("/screen/" + screenId);
        using JsonDocument json = JsonDocument.Parse(await GetStringAsync("/ui/wrappers/" + screenId));

        foreach (JsonElement container in json.RootElement.GetProperty("containers").EnumerateArray())
        {
            Assert.Contains($"id=\"{container.GetProperty("id").GetString()}\"", page, StringComparison.Ordinal);
            foreach (JsonElement field in container.GetProperty("fields").EnumerateArray())
            {
                string id = field.GetProperty("id").GetString()!;
                if (screenId is "AR301000" && id.EndsWith("-DocDesc", StringComparison.Ordinal))
                {
                    // The label-fallback field: listed by the wrapper, no id on the page, the input nested in its label.
                    Assert.DoesNotContain($"id=\"{id}\"", page, StringComparison.Ordinal);
                    Assert.Contains("<label>Description <input", page, StringComparison.Ordinal);
                    continue;
                }

                bool isColumn = container.GetProperty("isCollection").GetBoolean();
                string expected = isColumn ? $"data-field=\"{id}\"" : $"id=\"{id}\"";
                Assert.Contains(expected, page, StringComparison.Ordinal);
                if (!isColumn)
                {
                    Assert.Contains($"<label for=\"{id}\">{field.GetProperty("displayName").GetString()}</label>", page, StringComparison.Ordinal);
                }
            }
        }

        foreach (JsonElement action in json.RootElement.GetProperty("actions").EnumerateArray())
        {
            Assert.Contains($"id=\"{action.GetProperty("id").GetString()}\"", page, StringComparison.Ordinal);
        }

        Assert.Equal(25, Count(page, "<tr><td"));
        Assert.Matches(BundleSrc, page);
    }

    // The screen itself, as the acuui layer opens it (#135): the same page as /screen/<id>, with any query.
    [Theory]
    [InlineData("SO301000", "")]
    [InlineData("AR301000", "?OrderType=SO&OrderNbr=SO003105")]
    [InlineData("SO301500", "")]
    [InlineData("TB301000", "?x=1")]
    [InlineData("TS301000", "")]
    [InlineData("FV301000", "")]
    [InlineData("LD303000", "?v=2")]
    [InlineData("WORDS001", "")]
    public async Task ScreenFile_ServesThePageOfTheScreenAsync(string screenId, string query)
    {
        string path = "/Scripts/Screens/" + screenId + ".html";
        using HttpResponseMessage response = await GetResponseAsync(path + query);
        string page = await response.Content.ReadAsStringAsync(Ct);
        string old = await GetStringAsync("/screen/" + screenId + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(old, page);
        Assert.Contains(path, _server.RequestedPaths, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("/Scripts/Screens/ZZ000000.html")]
    [InlineData("/Scripts/Screens/so301000.html")]
    [InlineData("/Scripts/Screens/SO301000.htm")]
    [InlineData("/Scripts/Screens/SO301000.html/x")]
    [InlineData("/Other/Scripts/Screens/SO301000.html")]
    public async Task ScreenFile_NotAScreenOfTheLab_Is404Async(string path)
    {
        using HttpResponseMessage response = await GetResponseAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ScreenFile_PostIsNotThePage_Is404Async()
    {
        using HttpResponseMessage response = await PostResponseAsync("/Scripts/Screens/SO301000.html", "{}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("SO301000")]
    [InlineData("AR301000")]
    public async Task ScreenSave_ReturnsSavedWithGridRowsAsync(string screenId)
    {
        using HttpResponseMessage response = await PostResponseAsync($"/api/screen/{screenId}/save", "{}");
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.InRange(body.Length, 20_000, 80_000);
        Assert.Equal("Saved", json.RootElement.GetProperty("status").GetString());
        Assert.True(json.RootElement.GetProperty("rows").GetArrayLength() > 0);
    }
}
