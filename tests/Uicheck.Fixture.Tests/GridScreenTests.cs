using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// GR301000 (issue #147): a fake Modern UI screen whose grid has the markup of the stock qp-grid template.
public sealed partial class GridScreenTests : IAsyncLifetime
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

    [GeneratedRegex("<th class=\"col-header\" key=\"(?<k>[^\"]+)\"", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderKey { get; }

    // The header of RgLines: from its own header table up to the end of its header.
    private static string OwnHeader(string html)
    {
        int start = html.IndexOf("<div class=\"grid-header\"><div class=\"grid-header-wrap\"><table class=\"grid-header-table\" style=", StringComparison.Ordinal);
        int end = html.IndexOf("</thead>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    [Theory]
    [InlineData("/screen/GR301000")]
    [InlineData("/Scripts/Screens/GR301000.html")]
    public async Task Page_IsServedWithTheRealGridShapeAsync(string path)
    {
        string html = await _http.GetStringAsync(Rel(path), Ct);

        Assert.Contains("<body data-screen=\"GR301000\">", html, StringComparison.Ordinal);
        Assert.Contains("<qp-grid id=\"grid-RgLines\" wg-container=\"RgLines_grid-RgLines\" class=\"grid\">", html, StringComparison.Ordinal);
        Assert.Contains("<thead><tr role=\"rowheader\"><th class=\"row-selector\" role=\"columnheader\"></th>", html, StringComparison.Ordinal);
        Assert.Contains("<tbody><tr class=\"buffer-row\" style=\"height:0\"></tr><tr data-index=\"0\"", html, StringComparison.Ordinal);
        Assert.Contains("<td class=\"row-selector\" role=\"gridcell\">", html, StringComparison.Ordinal);
        Assert.Contains("<td id=\"grid-RgLines_Description_cell\" class=\"\" role=\"gridcell\"><qp-inline-field", html, StringComparison.Ordinal);
        Assert.Contains("<qp-grid id=\"grid-RgFilters\"", html, StringComparison.Ordinal);
        Assert.Contains("<qp-grid id=\"grid-RgSplits\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-field", html, StringComparison.Ordinal);
    }

    // The own header of RgLines: the keys in their order, uom in another case than the wrapper, no LotSerialNbr.
    [Fact]
    public async Task Page_OwnHeader_HasTheShownKeysInOrderAsync()
    {
        string html = await _http.GetStringAsync(Rel("/screen/GR301000"), Ct);

        string[] keys = [.. HeaderKey.Matches(OwnHeader(html)).Select(m => m.Groups["k"].Value)];

        Assert.Equal(["Description", "InventoryID", "uom", "Qty", "Notes"], keys);
    }

    [Fact]
    public async Task Wrapper_ListsTheGridWithItsColumnsAsync()
    {
        using JsonDocument json = JsonDocument.Parse(await _http.GetStringAsync(Rel("/ui/wrappers/GR301000"), Ct));

        JsonElement grid = Assert.Single(json.RootElement.GetProperty("containers").EnumerateArray());
        Assert.Equal("grid-RgLines", grid.GetProperty("id").GetString());
        Assert.Equal("RgLines", grid.GetProperty("graphView").GetString());
        Assert.True(grid.GetProperty("isCollection").GetBoolean());
        string[] fields = [.. grid.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("fieldName").GetString()!)];
        string[] ids = [.. grid.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("id").GetString()!)];
        Assert.Equal(["InventoryID", "Description", "LotSerialNbr", "UOM", "Qty", "Notes"], fields);
        Assert.Equal("grid-RgLines_UOM_editor", ids[3]);
    }
}
