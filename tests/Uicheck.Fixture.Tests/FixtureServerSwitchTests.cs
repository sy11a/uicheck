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

    [GeneratedRegex("""src="/Scripts/Screens/(?<id>[A-Z0-9]+)\.(?<hash>[0-9a-f]+)\.bundle\.js""" + "\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BundleSrc { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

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
        string oldPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);
        string oldIndex = await _http.GetStringAsync(Rel("/"), Ct);

        _ = await _server.PinShellAsync();

        string plainPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string plainIndex = await _http.GetStringAsync(Rel("/"), Ct);
        string freshIndex = await GetFreshAsync("/");
        string build = await GetFreshAsync("/__build");
        string plainBuild = await _http.GetStringAsync(Rel("/__build"), Ct);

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
        string oldHash = Hash(await _http.GetStringAsync(Rel("/screen/SO301000"), Ct));
        _ = await _server.PinShellAsync();
        string newHash = Hash(await GetFreshAsync("/screen/SO301000"));

        using HttpResponseMessage oldBundle = await _http.GetAsync(Rel($"/Scripts/Screens/SO301000.{oldHash}.bundle.js"), Ct);
        using HttpResponseMessage newBundle = await _http.GetAsync(Rel($"/Scripts/Screens/SO301000.{newHash}.bundle.js"), Ct);
        using HttpResponseMessage wrapper = await _http.GetAsync(Rel("/ui/wrappers/SO301000"), Ct);

        Assert.Equal(HttpStatusCode.OK, oldBundle.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newBundle.StatusCode);
        Assert.Equal(HttpStatusCode.OK, wrapper.StatusCode);
    }

    [Fact]
    public async Task Pinned_AfterResetBothGetsGiveTheNewBuildAsync()
    {
        string oldHash = Hash(await _http.GetStringAsync(Rel("/screen/SO301000"), Ct));
        _ = await _server.PinShellAsync();
        await _server.ResetSwitchesAsync();

        string plainPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string plainIndex = await _http.GetStringAsync(Rel("/"), Ct);

        Assert.NotEqual(oldHash, Hash(plainPage), StringComparer.Ordinal);
        Assert.Equal(Hash(plainPage), Hash(freshPage), StringComparer.Ordinal);
        Assert.Contains("/static/app.b2.js", plainIndex, StringComparison.Ordinal);
        Assert.Equal("b2", _server.Build);
    }

    [Fact]
    public async Task Pinned_DeployMovesTheBuildAgainAndKeepsThePinAsync()
    {
        string oldHash = Hash(await _http.GetStringAsync(Rel("/screen/SO301000"), Ct));
        _ = await _server.PinShellAsync();
        await _server.DeployAsync();

        string plainPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);
        string freshPage = await GetFreshAsync("/screen/SO301000");
        string build = await _http.GetStringAsync(Rel("/__build"), Ct);

        Assert.Equal(oldHash, Hash(plainPage), StringComparer.Ordinal);
        Assert.NotEqual(oldHash, Hash(freshPage), StringComparer.Ordinal);
        Assert.Equal("{\"build\":\"b3\"}", build);
    }

    [Fact]
    public async Task StalePost_PinsAndAnswersTheNewAndThePinnedBuildAsync()
    {
        string oldPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);

        using HttpResponseMessage response = await PostResponseAsync("/__stale", string.Empty);
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);
        string plainPage = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);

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
        using HttpResponseMessage page = await _http.GetAsync(Rel("/screen/SO301000"), Ct);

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
        string plainIndex = await _http.GetStringAsync(Rel("/"), Ct);

        using HttpResponseMessage reset = await PostResponseAsync("/__reset", string.Empty);
        using HttpResponseMessage saveFixed = await PostResponseAsync(SavePaths[0], "{}");
        string freshIndex = await _http.GetStringAsync(Rel("/"), Ct);

        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, brk.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, saveBroken.StatusCode);
        Assert.Equal(HttpStatusCode.OK, saveFixed.StatusCode);
        Assert.Contains("/static/app.b1.js", plainIndex, StringComparison.Ordinal);
        Assert.Contains("/static/app.b2.js", freshIndex, StringComparison.Ordinal);
    }

    // FlakyHolds (#194): the first request of /__flaky is cut, the next one is held and never answers in a second.
    [Fact]
    public async Task FlakyHolds_TheCutRequestThenAHeldOneAsync()
    {
        _server.FlakyDrops = 1;
        _server.FlakyHolds = true;

        _ = await Assert.ThrowsAsync<HttpRequestException>(async () => await _http.GetAsync(Rel("/__flaky"), Ct));
        using CancellationTokenSource second = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        second.CancelAfter(TimeSpan.FromSeconds(1));
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await _http.GetAsync(Rel("/__flaky"), second.Token));

        Assert.Equal(2, _server.RequestedPaths.Count(path => path is "/__flaky"));
    }

    [Fact]
    public async Task SwitchRoutes_AnswerOnlyToPostAsync()
    {
        using HttpResponseMessage stale = await _http.GetAsync(Rel("/__stale"), Ct);
        using HttpResponseMessage reset = await _http.GetAsync(Rel("/__reset"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, reset.StatusCode);
    }
}
