using System.Net;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The loading screens of #134 and the routes of a site in a virtual directory of #129.
public sealed class LoadingScreenTests : IAsyncLifetime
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/screen/LD301000")]
    [InlineData("/screen/LD302000")]
    [InlineData("/AcuDemo/Scripts/Screens/LD301000.html")]
    [InlineData("/AcuDemo/(W(1))/Scripts/Screens/LD301000.html")]
    [InlineData("/AcuDemo/Scripts/Screens/VD301000.html")]
    [InlineData("/AcuDemo/(W(12))/Scripts/Screens/VD301000.html")]
    public async Task ALoadingScreen_IsAScriptApplicationThatShowsItsSplashFirstAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri(path, UriKind.Relative), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<body aurelia-app=\"main\"", html, StringComparison.Ordinal);
        Assert.Contains("Screen is loading...", html, StringComparison.Ordinal);

        // The containers and the content come from the script only.
        Assert.DoesNotContain("wg-container=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<fieldset", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDelayedScreen_BuildsAfterTheBuildDelayOfTheServerAsync()
    {
        _server.ScreenBuildDelay = TimeSpan.FromMilliseconds(400);

        using HttpResponseMessage response = await _http.GetAsync(new Uri("/screen/LD301000", UriKind.Relative), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Contains("},200);", html, StringComparison.Ordinal);
        Assert.Contains("},400);", html, StringComparison.Ordinal);
        Assert.Contains("splash.style.display='none'", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStuckScreen_NeverHidesItsSplashAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri("/screen/LD302000", UriKind.Relative), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Contains("wg-container", html, StringComparison.Ordinal);
        Assert.DoesNotContain("display='none'", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePlainScreen_IsNoScriptApplicationAndHasItsContentAtOnceAsync()
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri("/screen/LD303000", UriKind.Relative), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain("aurelia-app", html, StringComparison.Ordinal);
        Assert.DoesNotContain("wg-container", html, StringComparison.Ordinal);
        Assert.Contains("class=\"splash\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"edOrder-CustomerName\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/ui/wrappers/LD301000")]
    [InlineData("/ui/wrappers/LD302000")]
    [InlineData("/ui/wrappers/LD303000")]
    [InlineData("/AcuDemo/ui/wrappers/LD301000")]
    [InlineData("/AcuDemo/ui/wrappers/VD301000")]
    public async Task TheWrapper_IsTheOneOfSO301000Async(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri(path, UriKind.Relative), Ct);
        using HttpResponseMessage so = await _http.GetAsync(new Uri("/ui/wrappers/SO301000", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(await so.Content.ReadAsStringAsync(Ct), await response.Content.ReadAsStringAsync(Ct));
    }

    // VD301000 lives in the virtual directory only, and nothing else of the site is under it.
    [Theory]
    [InlineData("/ui/wrappers/VD301000")]
    [InlineData("/screen/VD301000")]
    [InlineData("/Scripts/Screens/VD301000.html")]
    [InlineData("/AcuDemo/screen/LD301000")]
    [InlineData("/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("/AcuDemo/ui/wrappers/SO301000")]
    [InlineData("/AcuDemo/(W(x))/Scripts/Screens/LD301000.html")]
    [InlineData("/Other/Scripts/Screens/LD301000.html")]
    public async Task OtherPaths_AreNotFoundAsync(string path)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
