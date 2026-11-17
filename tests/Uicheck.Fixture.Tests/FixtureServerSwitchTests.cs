using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The fixture switches: stale behind a front cache, broken save, reset.
public sealed partial class FixtureServerSwitchTests : IAsyncLifetime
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

    private async Task<string> GetFreshAsync(string path)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        _ = request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
        using HttpResponseMessage response = await _http.SendAsync(request, Ct);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static string Hash(string page) => BundleSrc.Match(page).Groups["hash"].Value;

    private static string[] SavePaths => ["/api/save", "/api/screen/SO301000/save", "/api/screen/AR301000/save"];

    [Fact]
    public async Task Pinned_PlainGetHoldsTheOldBuildAndNoCacheGetTheNewOneAsync()
    {
        string oldPage = await GetStringAsync("/screen/SO301000");
        string oldIndex = await GetStringAsync("/");

        _ = await _server.PinShellAsync();

        string plainPage = await GetStringAsync("/screen/SO301000");
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string plainIndex = await GetStringAsync("/");
        string freshIndex = await GetFreshAsync("/");
        string build = await GetFreshAsync("/__build");
        string plainBuild = await GetStringAsync("/__build");

        Assert.Equal(Hash(oldPage), Hash(plainPage), StringComparer.Ordinal);
        Assert.NotEqual(Hash(oldPage), Hash(freshPage), StringComparer.Ordinal);
        Assert.Equal(oldIndex, plainIndex);
        Assert.Contains("/static/app.b1.js", plainIndex, StringComparison.Ordinal);
        Assert.Contains("/static/app.b2.js", freshIndex, StringComparison.Ordinal);
        Assert.Equal("{\"build\":\"b2\"}", build);
        Assert.Equal("{\"build\":\"b2\"}", plainBuild);
    }

    [Fact]
    public async Task Pinned_BothBundlesStayServableAsync()
    {
        string oldHash = Hash(await GetStringAsync("/screen/SO301000"));
        _ = await _server.PinShellAsync();
        string newHash = Hash(await GetFreshAsync("/screen/SO301000"));

        using HttpResponseMessage oldBundle = await GetResponseAsync($"/Scripts/Screens/SO301000.{oldHash}.bundle.js");
        using HttpResponseMessage newBundle = await GetResponseAsync($"/Scripts/Screens/SO301000.{newHash}.bundle.js");
        using HttpResponseMessage wrapper = await GetResponseAsync("/ui/wrappers/SO301000");

        Assert.Equal(HttpStatusCode.OK, oldBundle.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newBundle.StatusCode);
        Assert.Equal(HttpStatusCode.OK, wrapper.StatusCode);
    }

    [Fact]
    public async Task Pinned_AfterResetBothGetsGiveTheNewBuildAsync()
    {
        string oldHash = Hash(await GetStringAsync("/screen/SO301000"));
        _ = await _server.PinShellAsync();
        await _server.ResetSwitchesAsync();

        string plainPage = await GetStringAsync("/screen/SO301000");
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string plainIndex = await GetStringAsync("/");

        Assert.NotEqual(oldHash, Hash(plainPage), StringComparer.Ordinal);
        Assert.Equal(Hash(plainPage), Hash(freshPage), StringComparer.Ordinal);
        Assert.Contains("/static/app.b2.js", plainIndex, StringComparison.Ordinal);
        Assert.Equal("b2", _server.Build);
    }

    [Fact]
    public async Task Pinned_DeployMovesTheBuildAgainAndKeepsThePinAsync()
    {
        string oldHash = Hash(await GetStringAsync("/screen/SO301000"));
        _ = await _server.PinShellAsync();
        await _server.DeployAsync();

        string plainPage = await GetStringAsync("/screen/SO301000");
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string build = await GetStringAsync("/__build");

        Assert.Equal(oldHash, Hash(plainPage), StringComparer.Ordinal);
        Assert.NotEqual(oldHash, Hash(freshPage), StringComparer.Ordinal);
        Assert.Equal("{\"build\":\"b3\"}", build);
    }

    [Fact]
    public async Task StalePost_PinsAndAnswersTheNewAndThePinnedBuildAsync()
    {
        string oldPage = await GetStringAsync("/screen/SO301000");

        using HttpResponseMessage response = await PostResponseAsync("/__stale", string.Empty);
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);
        string plainPage = await GetStringAsync("/screen/SO301000");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("b2", json.RootElement.GetProperty("build").GetString());
        Assert.Equal("b1", json.RootElement.GetProperty("pinned").GetString());
        Assert.Equal(Hash(oldPage), Hash(plainPage), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("/api/save")]
    [InlineData("/api/screen/SO301000/save")]
    [InlineData("/api/screen/AR301000/save")]
    [InlineData("/api/screen/SO301500/save")]
    public async Task BrokenSave_AnswersAn500ThenRepairsOnResetAsync(string savePath)
    {
        string before = await (await PostResponseAsync(savePath, "{}")).Content.ReadAsStringAsync(Ct);

        await _server.BreakSaveAsync();
        using HttpResponseMessage broken = await PostResponseAsync(savePath, "{}");
        string brokenBody = await broken.Content.ReadAsStringAsync(Ct);

        await _server.ResetSwitchesAsync();
        using HttpResponseMessage repaired = await PostResponseAsync(savePath, "{}");
        string after = await repaired.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode);
        Assert.Equal("{\"status\":\"Error\"}", brokenBody);
        Assert.Equal("application/json", broken.Content.Headers.ContentType!.MediaType);
        Assert.True(broken.Headers.CacheControl!.NoStore);
        Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task BrokenSave_LeavesGetsAndOtherPostsAloneAsync()
    {
        await _server.BreakSaveAsync();

        using HttpResponseMessage unknown = await PostResponseAsync("/api/screen/NOPE0000/save", "{}");
        using HttpResponseMessage deploy = await PostResponseAsync("/__deploy", string.Empty);
        using HttpResponseMessage page = await GetResponseAsync("/screen/SO301000");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.OK, deploy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }

    [Fact]
    public async Task SwitchRoutes_AreEquivalentToTheMethodsAsync()
    {
        using HttpResponseMessage stale = await PostResponseAsync("/__stale", string.Empty);
        using HttpResponseMessage brk = await PostResponseAsync("/__break-save", string.Empty);
        using HttpResponseMessage saveBroken = await PostResponseAsync(SavePaths[0], "{}");
        string plainIndex = await GetStringAsync("/");

        using HttpResponseMessage reset = await PostResponseAsync("/__reset", string.Empty);
        using HttpResponseMessage saveFixed = await PostResponseAsync(SavePaths[0], "{}");
        string freshIndex = await GetStringAsync("/");

        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, brk.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, saveBroken.StatusCode);
        Assert.Equal(HttpStatusCode.OK, saveFixed.StatusCode);
        Assert.Contains("/static/app.b1.js", plainIndex, StringComparison.Ordinal);
        Assert.Contains("/static/app.b2.js", freshIndex, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchRoutes_AnswerOnlyToPostAsync()
    {
        using HttpResponseMessage stale = await GetResponseAsync("/__stale");
        using HttpResponseMessage reset = await GetResponseAsync("/__reset");

        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, reset.StatusCode);
    }
}
