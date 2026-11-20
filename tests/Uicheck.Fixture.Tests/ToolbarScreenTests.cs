using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Uicheck.Fixture.Tests;

// TB301000 (issue #137): a fake Modern UI screen whose actions have the shape of a real Acumatica 2026 R2 screen.
public sealed class ToolbarScreenTests : IAsyncLifetime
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

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task Wrapper_ToolbarActionsInAllActions_NonScreenActionsInActionsAsync()
    {
        using JsonDocument json = JsonDocument.Parse(await _http.GetStringAsync(Rel("/ui/wrappers/TB301000"), Ct));
        JsonElement root = json.RootElement;

        JsonElement[] all = [.. root.GetProperty("allActions").EnumerateArray()];
        JsonElement save = Assert.Single(all, a => a.GetProperty("id").GetString() is "MainToolbarts_Save");
        Assert.Equal("Save", save.GetProperty("actionName").GetString());
        Assert.Equal("Save", save.GetProperty("displayName").GetString());
        JsonElement close = Assert.Single(all, a => a.GetProperty("actionName").GetString() is "SaveCloseToList");
        Assert.Equal("Save & Close", close.GetProperty("displayName").GetString());
        JsonElement template = Assert.Single(all, a => a.GetProperty("actionName").GetString() is "CopyPaste@SaveTemplate");
        Assert.Equal("MainToolbarts_CopyPaste@SaveTemplate", template.GetProperty("id").GetString());
        Assert.Equal("MainToolbarts_CopyPaste", template.GetProperty("parentActionName").GetString());

        JsonElement[] actions = [.. root.GetProperty("actions").EnumerateArray()];
        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.True(a.GetProperty("nonScreenAction").GetBoolean()));
        Assert.DoesNotContain(actions, a => a.GetProperty("actionName").GetString() is "Save");
        Assert.Equal("Order", root.GetProperty("containers")[0].GetProperty("graphView").GetString());
        Assert.True(root.TryGetProperty("toolBar", out _));
    }

    // The buttons are icons without a name, with the action name in data-cmd; no element has the id of an action.
    [Fact]
    public async Task Page_IconButtonsWithDataCmd_NoElementWithTheIdOfAnActionAsync()
    {
        string html = await _http.GetStringAsync(Rel("/screen/TB301000"), Ct);

        Assert.Contains("data-cmd=\"Save\"", html, StringComparison.Ordinal);
        Assert.Contains("data-cmd=\"SaveCloseToList\"", html, StringComparison.Ordinal);
        Assert.Contains("data-cmd=\"CopyPaste@SaveTemplate\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"MainToolbarts_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"save\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label", html, StringComparison.Ordinal);
        Assert.DoesNotContain("title=", html, StringComparison.Ordinal);
        Assert.Contains("id=\"edOrder-Description\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("save")]
    [InlineData("saveclose")]
    [InlineData("savetemplate")]
    [InlineData("hold")]
    [InlineData("cancel")]
    public async Task Post_ARouteOfTheToolbar_AnswersSavedAndIsRequestedAsync(string route)
    {
        string path = "/api/screen/TB301000/" + route;
        using StringContent body = new("{\"command\":\"x\"}", Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _http.PostAsync(Rel(path), body, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"status\":\"Saved\"", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains(path, _server.RequestedPaths, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("/api/screen/TB301000/nope")]
    [InlineData("/api/screen/TB301000/")]
    public async Task Post_AnotherRoute_Is404Async(string path)
    {
        using StringContent body = new("{}", Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _http.PostAsync(Rel(path), body, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // The other screens keep their shape: SO301000 has its Save button #save and no allActions.
    [Fact]
    public async Task OtherScreens_KeepTheirShapeAsync()
    {
        using JsonDocument json = JsonDocument.Parse(await _http.GetStringAsync(Rel("/ui/wrappers/SO301000"), Ct));
        string html = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);

        Assert.False(json.RootElement.TryGetProperty("allActions", out _));
        Assert.Contains("<button id=\"save\" type=\"button\">Save</button>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-cmd", html, StringComparison.Ordinal);
    }
}
