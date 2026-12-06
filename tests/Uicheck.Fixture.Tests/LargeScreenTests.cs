using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Fixture.Tests;

// SO301500, the Acumatica-sized screen: the counts of its page, its wrapper, its save; and SO301000 left as it was.
public sealed partial class LargeScreenTests : IAsyncLifetime
{
    private const string Page = "/screen/SO301500";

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

    [GeneratedRegex("""src="/Scripts/Screens/SO301500\.(?<hash>[0-9a-f]+)\.bundle\.js" """ + "defer", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex BundleSrc { get; }

    [GeneratedRegex(""" id="(?<id>[^"]+)"[ >]""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex IdAttribute { get; }

    [GeneratedRegex("""<th data-field="[^"]+" hidden>""", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex HiddenHeader { get; }

    [GeneratedRegex("""<qp-panel [^>]* hidden>""", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ClosedPanel { get; }

    [GeneratedRegex("""<field [^>]* hidden>""", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex HiddenField { get; }

    [GeneratedRegex("""<li><a href="#ws[0-9]+" aria-expanded="false" """, RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex MenuTop { get; }

    [GeneratedRegex("""_InventoryID_editor">(?<v>[^<]+)</td>""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ItemCell { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Rel(string path) => new(path, UriKind.Relative);

    private async Task<HttpResponseMessage> PostResponseAsync(string path, string body)
    {
        using StringContent content = new(body);
        return await _http.PostAsync(Rel(path), content, Ct);
    }

    private static int Count(string text, string needle) =>
        (text.Length - text.Replace(needle, string.Empty, StringComparison.Ordinal).Length) / needle.Length;

    // The text from the start marker to the first end marker after it.
    internal static string Section(string html, string start, string end)
    {
        int from = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        int to = html.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, end);
        return html[from..to];
    }

    private static string Grid(string html, string view) => Section(html, $"<qp-grid id=\"grid-{view}\"", "</qp-grid>");

    private static string Tab(string html, string id) => Section(html, $"<qp-tab id=\"{id}\"", "</qp-tab>");

    [Fact]
    public async Task Page_HasTheChromeToolbarAndSummaryAsync()
    {
        string html = await _http.GetStringAsync(Rel(Page), Ct);
        string toolbar = Section(html, "<div class=\"qp-toolbar\" id=\"toolbar\"", "<div class=\"qp-toolbar-more\">");
        string summary = Section(html, "<qp-template id=\"formDocument\"", "</qp-template>");

        Assert.Equal(120, Count(html, "<a href=\"#ws"));
        Assert.Equal(25, MenuTop.Count(html));
        Assert.Equal(10, Count(toolbar, "<button "));
        Assert.Contains("<button type=\"button\" id=\"save\">Save</button>", toolbar, StringComparison.Ordinal);
        Assert.Contains("<div id=\"menuMore\" role=\"menu\" hidden>", html, StringComparison.Ordinal);
        Assert.Equal(39, Count(html, "role=\"menuitem\""));
        Assert.All(["first", "previous", "next", "last", "tbNotes", "tbFiles", "tbFavorites"], id => Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal));
        Assert.Equal(29, Count(summary, "<field "));
        Assert.Equal(6, HiddenField.Count(summary));
        Assert.Equal(3, Count(summary, "<qp-fieldset "));
        foreach ((string slot, int visible, int hidden) in new[] { ("A", 8, 0), ("B", 8, 1), ("C", 7, 5) })
        {
            string fieldset = Section(summary, $"id=\"fsColumn{slot}-Document\"", "</qp-fieldset>");
            Assert.Equal(visible + hidden, Count(fieldset, "<field "));
            Assert.Equal(hidden, HiddenField.Count(fieldset));
        }

        Assert.Equal(1, Count(html, ">Description</label>"));
        Assert.Equal(1, Count(html, ">Ship Via</label>"));
        Assert.Equal(3, Count(Section(html, "<aside id=\"sidePanel\"", "</aside>"), "role=\"tab\""));
        Assert.Matches(BundleSrc, html);
    }

    [Fact]
    public async Task Page_HasSixteenEagerTabsWithOnlyDetailsShownAsync()
    {
        string html = await _http.GetStringAsync(Rel(Page), Ct);

        Assert.Equal(16, Count(html, "<qp-tab "));
        Assert.Equal(15, Count(html, "role=\"tabpanel\" hidden>"));
        Assert.Contains("<qp-tab id=\"tabDetails\" caption=\"Details\" role=\"tabpanel\">", html, StringComparison.Ordinal);
        Assert.Equal(29, Count(Tab(html, "tabFinancial"), "<field "));
        Assert.Equal(23, Count(Tab(html, "tabShipping"), "<field "));
        Assert.Equal(28, Count(Tab(html, "tabAddresses"), "<field "));
        Assert.Equal(29, Count(Tab(html, "tabTotals"), "<field "));
        Assert.Equal(9, Count(Tab(html, "tabPayments"), "<field "));
        Assert.Equal(2, Count(Tab(html, "tabPaymentLinks"), "<field "));
    }

    [Fact]
    public async Task Page_DetailsGridHas98ColumnsFifteenShownAndTwentyRowsAsync()
    {
        string details = Grid(await _http.GetStringAsync(Rel(Page), Ct), "Transactions");
        string[] items = [.. ItemCell.Matches(details).Select(m => m.Groups["v"].Value)];

        Assert.Equal(98, Count(details, "<th data-field="));
        Assert.Equal(98 - 15, HiddenHeader.Count(details));
        Assert.Equal(20, Count(details, "<tr data-row="));
        Assert.Equal(20 * 98, Count(details, "<td data-field="));
        Assert.Equal(11, Count(Section(details, "class=\"qp-grid-toolbar\"", "</div>"), "<button "));
        Assert.Contains("class=\"qp-grid-footer\"", details, StringComparison.Ordinal);
        Assert.Contains(">Quantity</th>", details, StringComparison.Ordinal);
        Assert.Equal(20, items.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("OrderEstimateRecords", 17)]
    [InlineData("Taxes", 17)]
    [InlineData("SalesPerTran", 6)]
    [InlineData("Approval", 16)]
    [InlineData("DiscountDetails", 17)]
    [InlineData("ShipmentList", 18)]
    [InlineData("BlanketOrderChildrenDisplayList", 20)]
    [InlineData("Adjustments", 23)]
    [InlineData("OrderRisks", 4)]
    [InlineData("Relations", 17)]
    public async Task Page_TabGridsHaveTheirColumnsAndFewRowsAsync(string view, int columns)
    {
        string grid = Grid(await _http.GetStringAsync(Rel(Page), Ct), view);

        Assert.Equal(columns, Count(grid, "<th data-field="));
        Assert.InRange(Count(grid, "<tr data-row="), 0, 5);
    }

    [Fact]
    public async Task Page_HasTwentyFourClosedDialogsThreeWithGridsAsync()
    {
        string html = await _http.GetStringAsync(Rel(Page), Ct);
        string dialogs = html[html.IndexOf("<qp-panel ", StringComparison.Ordinal)..];

        Assert.Equal(24, Count(html, "<qp-panel "));
        Assert.Equal(24, ClosedPanel.Count(html));
        Assert.Equal(3, Count(dialogs, "<qp-grid "));
        Assert.Equal(18, Count(Section(html, "<qp-panel id=\"pnlCarrierRates\"", "</qp-panel>"), "<th data-field="));
        Assert.Equal(26, Count(Section(html, "<qp-panel id=\"pnlLineSplits\"", "</qp-panel>"), "<th data-field="));
        Assert.Equal(26, Count(Section(html, "<qp-panel id=\"pnlAddInvoice\"", "</qp-panel>"), "<th data-field="));
    }

    [Fact]
    public async Task Page_IdsAreUniqueAsync()
    {
        string[] ids = [.. IdAttribute.Matches(await _http.GetStringAsync(Rel(Page), Ct)).Select(m => m.Groups["id"].Value)];

        Assert.True(ids.Length > 500, ids.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Wrapper_NamesEverySummaryFieldAndEveryIdIsOnThePageAsync()
    {
        string html = await _http.GetStringAsync(Rel(Page), Ct);
        using JsonDocument json = JsonDocument.Parse(await _http.GetStringAsync(Rel("/ui/wrappers/SO301500"), Ct));
        JsonElement root = json.RootElement;
        IEnumerable<string> summary = root.GetProperty("containers").EnumerateArray()
            .Where(c => c.GetProperty("graphView").GetString() is "Document")
            .SelectMany(c => c.GetProperty("fields").EnumerateArray())
            .Select(f => f.GetProperty("fieldName").GetString()!);
        string[] expected =
        [
            "OrderType", "OrderNbr", "Status", "OrderDate", "RequestDate", "ExpireDate", "CustomerOrderNbr", "CustomerRefNbr",
            "CustomerID", "CustomerLocationID", "ContactID", "CuryID", "CuryViewState", "DestinationSiteID", "ProjectID",
            "OrderDesc", "OrderQty", "CuryDetailExtPriceTotal", "CuryLineDiscTotal", "CuryDiscTot", "CuryFreightTot",
            "CuryTaxTotal", "CuryOrderTotal", "CuryControlTotal", "ArePaymentsApplicable", "IsFSIntegrated",
            "ShowDiscountsTab", "ShowShipmentsTab", "ShowOrdersTab",
        ];

        Assert.Equal(expected, summary, StringComparer.Ordinal);
        foreach (JsonElement container in root.GetProperty("containers").EnumerateArray())
        {
            Assert.Contains($"id=\"{container.GetProperty("id").GetString()}\"", html, StringComparison.Ordinal);
            bool isGrid = container.GetProperty("isCollection").GetBoolean();
            foreach (JsonElement field in container.GetProperty("fields").EnumerateArray())
            {
                string id = field.GetProperty("id").GetString()!;
                Assert.Contains(isGrid ? $"<th data-field=\"{id}\"" : $"<label for=\"{id}\">{Label(field)}</label>", html, StringComparison.Ordinal);
            }

            foreach (JsonElement action in container.GetProperty("actions").EnumerateArray())
            {
                Assert.Contains($"id=\"{action.GetProperty("id").GetString()}\"", html, StringComparison.Ordinal);
            }
        }

        Assert.Equal(10 + 4 + 39, root.GetProperty("actions").GetArrayLength());
        Assert.All(root.GetProperty("actions").EnumerateArray(), a => Assert.Contains($"id=\"{a.GetProperty("id").GetString()}\"", html, StringComparison.Ordinal));
        Assert.Contains(root.GetProperty("actions").EnumerateArray(), a => a.GetProperty("id").GetString() is "save" && a.GetProperty("actionName").GetString() is "Save");
        // 11 tab grids and 3 dialog grids; 3 summary fieldsets, 18 tab forms and 24 dialog forms.
        Assert.Equal(14, root.GetProperty("containers").EnumerateArray().Count(c => c.GetProperty("isCollection").GetBoolean()));
        Assert.Equal(3 + 18 + 24, root.GetProperty("containers").EnumerateArray().Count(c => !c.GetProperty("isCollection").GetBoolean()));
    }

    private static string Label(JsonElement field) => WebUtility.HtmlEncode(field.GetProperty("displayName").GetString()) ?? string.Empty;

    [Fact]
    public async Task Save_AnswersSavedWithTheDetailsRowsAsync()
    {
        using HttpResponseMessage response = await PostResponseAsync("/api/screen/SO301500/save", "{}");
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.InRange(body.Length, 40_000, 400_000);
        Assert.Equal("Saved", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(20, json.RootElement.GetProperty("rows").GetArrayLength());
    }

    private const string SaveRoute = "/api/screen/SO301500/save";
    private const string DescriptionId = "edDocument-OrderDesc";
    private const string ShipViaId = "edDeliverySettings-ShipVia";
    private const int MaxSaveBody = 64 * 1024;

    private async Task<(HttpStatusCode Status, string Body)> SaveAsync(string requestBody)
    {
        using HttpResponseMessage response = await PostResponseAsync(SaveRoute, requestBody);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static string Edits(string id, string value) =>
        JsonSerializer.Serialize(new { fields = new Dictionary<string, string>(StringComparer.Ordinal) { [id] = value } });

    [Fact]
    public async Task Save_CarriesAPostedDescriptionEditAsync()
    {
        (_, string defaultBody) = await SaveAsync("{}");
        (HttpStatusCode status, string body) = await SaveAsync(Edits(DescriptionId, "Rush order"));
        using JsonDocument saved = JsonDocument.Parse(body);
        using JsonDocument defaults = JsonDocument.Parse(defaultBody);
        JsonElement document = saved.RootElement.GetProperty("document");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(string.Empty, defaults.RootElement.GetProperty("document").GetProperty("OrderDesc").GetString());
        Assert.Equal("Rush order", document.GetProperty("OrderDesc").GetString());
        foreach (JsonProperty p in defaults.RootElement.GetProperty("document").EnumerateObject().Where(p => !string.Equals(p.Name, "OrderDesc", StringComparison.Ordinal)))
        {
            Assert.Equal(p.Value.GetRawText(), document.GetProperty(p.Name).GetRawText());
        }

        // Nothing is kept: the next save without edits is the default again.
        Assert.Equal(defaultBody, (await SaveAsync("{}")).Body);
    }

    [Fact]
    public async Task Save_CarriesAPostedTabFormEditAsync()
    {
        (HttpStatusCode status, string body) = await SaveAsync(Edits(ShipViaId, "UPSGROUND"));
        using JsonDocument saved = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement form = saved.RootElement.GetProperty("forms").GetProperty("DeliverySettings");
        Assert.Equal("UPSGROUND", form.GetProperty("ShipVia").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"fields":{}}""")]
    [InlineData("""{"fields":{"noSuchInput":"x"}}""")]
    public async Task Save_WithoutKnownEditsAnswersTheDefaultPayloadAsync(string request)
    {
        (_, string defaultBody) = await SaveAsync("{}");
        (HttpStatusCode status, string body) = await SaveAsync(request);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(defaultBody, body);
        Assert.Contains("\"status\":\"Saved\"", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"fields":{"a":1}}""")]
    [InlineData("""{"fields":"x"}""")]
    [InlineData("[]")]
    public async Task Save_WithABadBodyAnswers400Async(string request)
    {
        (HttpStatusCode status, string body) = await SaveAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("""{"status":"Error"}""", body);
    }

    [Fact]
    public async Task Save_WithAnOversizedBodyAnswers413Async()
    {
        (HttpStatusCode status, string body) = await SaveAsync(new string(' ', MaxSaveBody + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.Equal("""{"status":"Error"}""", body);
    }

    [Fact]
    public async Task Save_BrokenSwitchStillWinsOverEditsAsync()
    {
        using HttpResponseMessage brk = await PostResponseAsync("/__break-save", string.Empty);
        (HttpStatusCode status, _) = await SaveAsync("""{"fields":{}}""");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
    }

    [Fact]
    public async Task Bundle_CollectsTheEditedFieldsForTheSaveAsync()
    {
        string hash = BundleSrc.Match(await _http.GetStringAsync(Rel(Page), Ct)).Groups["hash"].Value;
        string js = await _http.GetStringAsync(Rel($"/Scripts/Screens/SO301500.{hash}.bundle.js"), Ct);

        Assert.Contains("defaultValue", js, StringComparison.Ordinal);
        Assert.Contains("defaultChecked", js, StringComparison.Ordinal);
        Assert.Contains("JSON.stringify({ fields: edited })", js, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bundle_IsServedForTheHashOfThePageAsync()
    {
        string hash = BundleSrc.Match(await _http.GetStringAsync(Rel(Page), Ct)).Groups["hash"].Value;
        using HttpResponseMessage bundle = await _http.GetAsync(Rel($"/Scripts/Screens/SO301500.{hash}.bundle.js"), Ct);
        string js = await bundle.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, bundle.StatusCode);
        Assert.Contains($"window.__SCREEN_BUNDLE__ = \"{hash}\"", js, StringComparison.Ordinal);
    }

    // Matrix 1 runs on SO301000: its page and wrapper stay byte for byte what they were before SO301500.
    [Fact]
    public async Task MatrixOneScreen_IsUnchangedAsync()
    {
        string page = await _http.GetStringAsync(Rel("/screen/SO301000"), Ct);
        string wrapper = await _http.GetStringAsync(Rel("/ui/wrappers/SO301000"), Ct);

        // The page at build b1: its length in bytes and SHA-256; the SHA-256 of the wrapper.
        Assert.Equal(MatrixOne, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Encoding.UTF8.GetByteCount(page)} {Sha256(page)} {Sha256(wrapper)}"));
    }

    private const string MatrixOne = "12982 0bd835da73106985 9d58c527e5950eda";

    // The first 64 bits of the SHA-256, in hex.
    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
