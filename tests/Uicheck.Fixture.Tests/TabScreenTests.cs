using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// TS301000 (issues #125, #126): a fake Modern UI screen whose tabs and grids have the shapes of a real screen.
public sealed partial class TabScreenTests : IAsyncLifetime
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

    [GeneratedRegex("<qp-grid id=\"grid-Transactions\".*?</qp-grid>", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Transactions { get; }

    // The headers name their tab in tabid and are no ARIA tabs; the closed tabs are hidden.
    [Fact]
    public async Task Page_TabHeadersCarryTabid_NoAriaTab_ClosedTabsHiddenAsync()
    {
        string html = await _http.GetStringAsync(Rel("/screen/TS301000"), Ct);

        Assert.DoesNotContain("role=\"tab\"", html, StringComparison.Ordinal);
        Assert.Contains("tabid=\"tab-Shipping\"", html, StringComparison.Ordinal);
        Assert.Contains("<qp-tab id=\"tab-Details\">", html, StringComparison.Ordinal);
        Assert.Contains("<qp-tab id=\"tab-Shipping\" hidden>", html, StringComparison.Ordinal);
        Assert.Contains("tabid=\"tab-Approvals\" hidden", html, StringComparison.Ordinal);
    }

    // The real-shaped grid: 10 data rows in its content table, and rows that are not data besides them.
    [Fact]
    public async Task Page_TransactionsGrid_HasTenDataRowsAndTheOtherRowsOfARealGridAsync()
    {
        string html = await _http.GetStringAsync(Rel("/screen/TS301000"), Ct);
        string grid = Transactions.Match(html).Value;

        Assert.Contains("<table class=\"grid-content-table\">", grid, StringComparison.Ordinal);
        Assert.Equal(10, Regex.Count(grid, "<tr class=\"grid-row\" data-index=", RegexOptions.None, TimeSpan.FromSeconds(1)));
        Assert.Contains("class=\"new-row\"", grid, StringComparison.Ordinal);
        Assert.Contains("class=\"row-template\"", grid, StringComparison.Ordinal);
        Assert.Contains("class=\"grid-footer-table\"", grid, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrapper_ListsTheGridsByViewAsync()
    {
        using JsonDocument json = JsonDocument.Parse(await _http.GetStringAsync(Rel("/ui/wrappers/TS301000"), Ct));

        string[] grids =
        [
            .. json.RootElement.GetProperty("containers").EnumerateArray()
                .Where(c => c.GetProperty("isCollection").GetBoolean())
                .Select(c => c.GetProperty("graphView").GetString()!),
        ];
        Assert.Equal(["Transactions", "Packages", "Taxes", "Discounts", "Allocations", "Lines"], grids);
    }
}
