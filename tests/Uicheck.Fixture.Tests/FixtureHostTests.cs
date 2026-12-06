using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Uicheck.Fixture.Host;
using Xunit;

namespace Uicheck.Fixture.Tests;

// The fixture host, its entry point run in-process: the start line, the site, the control port and the stop.
public sealed partial class FixtureHostTests : IAsyncLifetime
{
    private const string ToolbarSave = "/api/screen/TB301000/save";

    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(30);

    // The longest a started host may take to write its first line: it builds and binds its site and its control port
    // first, which on a loaded machine took over 30 s; the same 90 s the browser and CLI labs give one answer of their
    // host. A host that never starts still fails here.
    private static readonly TimeSpan _firstLine = TimeSpan.FromSeconds(90);

    private readonly CancellationTokenSource _stop = new();
    private readonly LineWriter _output = new();
    private SocketsHttpHandler _handler = null!;
    private HttpClient _http = null!;
    private Task<int> _run = null!;
    private Uri _site = null!;
    private Uri _control = null!;

    [GeneratedRegex(@"^fixture site=(?<site>http://127\.0\.0\.1:[0-9]+/) control=(?<control>http://127\.0\.0\.1:[0-9]+/)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex StartLine { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await StartAsync([]);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_run is not null)
        {
            _ = await _run.WaitAsync(_wait, TimeProvider.System, CancellationToken.None);
        }

        _http?.Dispose();
        _handler?.Dispose();
        _stop.Dispose();
        await _output.DisposeAsync();
    }

    private async Task StartAsync(string[] args)
    {
        _run = FixtureHost.RunAsync(args, _output, TextWriter.Null, _stop.Token);
        string line = await _output.FirstLineAsync(Ct).WaitAsync(_firstLine, TimeProvider.System, Ct);
        Match match = StartLine.Match(line);
        Assert.True(match.Success, line);
        _site = new Uri(match.Groups["site"].Value);
        _control = new Uri(match.Groups["control"].Value);

        // Straight to the loopback server: a system proxy (Windows) must not stand in between.
        _handler = new SocketsHttpHandler { UseProxy = false };
        _http = new HttpClient(_handler, disposeHandler: false);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri root, string path)
    {
        using HttpRequestMessage request = new(method, new Uri(root, path));
        if (method == HttpMethod.Post)
        {
            request.Content = new StringContent(string.Empty);
        }

        return await _http.SendAsync(request, Ct);
    }

    private async Task<JsonElement> ControlJsonAsync(HttpMethod method, string path)
    {
        using HttpResponseMessage response = await SendAsync(method, _control, path);
        string body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, body.Count(ch => ch == '\n'));
        using JsonDocument json = JsonDocument.Parse(body);
        return json.RootElement.Clone();
    }

    [Fact]
    public void StartLine_NamesTwoDifferentPortsOnTheLoopback()
    {
        Assert.NotEqual(_site.Port, _control.Port);
        Assert.Equal(1, _output.ToString().Count(ch => ch == '\n'));
    }

    [Fact]
    public async Task Site_AnswersTheLabPageAsync()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, _site, "/");
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<table id=\"grid\">", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "/state")]
    [InlineData("GET", "/truth")]
    [InlineData("GET", "/requests?path=/")]
    [InlineData("POST", "/deploy")]
    [InlineData("POST", "/pin-shell")]
    [InlineData("POST", "/break-save")]
    [InlineData("POST", "/reset")]
    [InlineData("POST", "/invalidate-logins")]
    [InlineData("POST", "/stop")]
    public async Task Site_HasNoControlRouteAsync(string method, string path)
    {
        using HttpResponseMessage response = await SendAsync(new HttpMethod(method), _site, path);
        JsonElement state = await ControlJsonAsync(HttpMethod.Get, "/state");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(_run.IsCompleted);
        Assert.Equal("b1", state.GetProperty("build").GetString());
    }

    [Fact]
    public async Task Deploy_MovesTheBuildOfStateAsync()
    {
        JsonElement before = await ControlJsonAsync(HttpMethod.Get, "/state");
        JsonElement deploy = await ControlJsonAsync(HttpMethod.Post, "/deploy");
        JsonElement after = await ControlJsonAsync(HttpMethod.Get, "/state");

        Assert.Equal("b1", before.GetProperty("build").GetString());
        Assert.Equal("b2", deploy.GetProperty("build").GetString());
        Assert.Equal("b2", after.GetProperty("build").GetString());
    }

    [Fact]
    public async Task State_CountsTheSiteRequestsOnlyAsync()
    {
        int before = (await ControlJsonAsync(HttpMethod.Get, "/state")).GetProperty("requests").GetInt32();
        using HttpResponseMessage page = await SendAsync(HttpMethod.Get, _site, "/");
        using HttpResponseMessage build = await SendAsync(HttpMethod.Get, _site, "/__build");
        int after = (await ControlJsonAsync(HttpMethod.Get, "/state")).GetProperty("requests").GetInt32();

        Assert.Equal(before + 2, after);
    }

    // The requests of one path in the log: its echo, the count and the click header of each.
    private async Task<(string Path, int Count, string?[] Clicks)> RequestsAsync(string path)
    {
        JsonElement answer = await ControlJsonAsync(HttpMethod.Get, "/requests?path=" + Uri.EscapeDataString(path));
        string?[] clicks = [.. answer.GetProperty("clicks").EnumerateArray().Select(click => click.GetString())];
        return (answer.GetProperty("path").GetString()!, answer.GetProperty("count").GetInt32(), clicks);
    }

    // A post of the save of TB301000 on the site with the click header given (none: null); a cut answer is swallowed.
    private async Task PostToolbarSaveAsync(string? click)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(_site, ToolbarSave));
        request.Content = new StringContent("{\"command\":\"Save\",\"fields\":{}}");
        if (click is not null)
        {
            _ = request.Headers.TryAddWithoutValidation("x-click", click);
        }

        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, Ct);
            _ = await response.Content.ReadAsStringAsync(Ct);
        }
        catch (HttpRequestException)
        {
            // The cut save drops the connection before any answer.
        }
    }

    [Fact]
    public async Task Requests_NoRequestOfThePath_IsCountZeroAsync()
    {
        (string path, int count, string?[] clicks) = await RequestsAsync(ToolbarSave);

        Assert.Equal(ToolbarSave, path);
        Assert.Equal(0, count);
        Assert.Empty(clicks);
    }

    [Fact]
    public async Task Requests_OneSavePosted_IsCountOneWithoutAClickAsync()
    {
        await PostToolbarSaveAsync(click: null);

        (_, int count, string?[] clicks) = await RequestsAsync(ToolbarSave);

        Assert.Equal(1, count);
        Assert.Null(Assert.Single(clicks));
    }

    // Under the cut save the page sends x-click "<page>.<click>"; the posts of one click (here sent twice, as a resend of
    // it would be) all carry the same value.
    [Fact]
    public async Task Requests_CutSaveOn_EveryPostOfOneClickCarriesTheSameClickAsync()
    {
        using HttpResponseMessage cut = await SendAsync(HttpMethod.Post, _site, "/__cut-save");
        await PostToolbarSaveAsync("p7.1");
        await PostToolbarSaveAsync("p7.1");

        (_, int count, string?[] clicks) = await RequestsAsync(ToolbarSave);

        Assert.Equal(HttpStatusCode.OK, cut.StatusCode);
        Assert.Equal(2, count);
        Assert.All(clicks, click => Assert.Equal("p7.1", click));
    }

    [Theory]
    [InlineData("/requests")]
    [InlineData("/requests?path=")]
    [InlineData("/requests?other=/")]
    public async Task Requests_WithoutAPath_Is400WithAnErrorAsync(string route)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, _control, route);
        string body = await response.Content.ReadAsStringAsync(Ct);
        using JsonDocument json = JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, body.Count(ch => ch == '\n'));
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task Requests_AfterReset_IsCountZeroAsync()
    {
        await PostToolbarSaveAsync(click: null);
        (_, int before, _) = await RequestsAsync(ToolbarSave);
        _ = await ControlJsonAsync(HttpMethod.Post, "/reset");

        (_, int after, string?[] clicks) = await RequestsAsync(ToolbarSave);
        int state = (await ControlJsonAsync(HttpMethod.Get, "/state")).GetProperty("requests").GetInt32();

        Assert.Equal(1, before);
        Assert.Equal(0, after);
        Assert.Empty(clicks);
        Assert.Equal(0, state);
    }

    [Fact]
    public async Task Switches_BreakTheSaveAndResetRepairsItAsync()
    {
        JsonElement pin = await ControlJsonAsync(HttpMethod.Post, "/pin-shell");
        _ = await ControlJsonAsync(HttpMethod.Post, "/break-save");
        using HttpResponseMessage broken = await SendAsync(HttpMethod.Post, _site, "/api/save");
        _ = await ControlJsonAsync(HttpMethod.Post, "/reset");
        using HttpResponseMessage repaired = await SendAsync(HttpMethod.Post, _site, "/api/save");

        Assert.Equal("b2", pin.GetProperty("build").GetString());
        Assert.Equal("b1", pin.GetProperty("pinned").GetString());
        Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
    }

    [Fact]
    public async Task InvalidateLogins_SignsTheSessionOutAsync()
    {
        using HttpResponseMessage login = await SendAsync(HttpMethod.Get, _site, "/__login/auto");
        string signedIn = await login.Content.ReadAsStringAsync(Ct);
        _ = await ControlJsonAsync(HttpMethod.Post, "/invalidate-logins");
        using HttpResponseMessage home = await SendAsync(HttpMethod.Get, _site, "/__login/home");
        string signedOut = await home.Content.ReadAsStringAsync(Ct);

        Assert.Contains("id=\"signed-in\"", signedIn, StringComparison.Ordinal);
        Assert.Contains("id=\"signed-out\"", signedOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Truth_HoldsTheFactsOfTheFixtureDataAsync()
    {
        JsonElement truth = await ControlJsonAsync(HttpMethod.Get, "/truth");
        using HttpResponseMessage page = await SendAsync(HttpMethod.Get, _site, "/screen/SO301000");
        string html = await page.Content.ReadAsStringAsync(Ct);
        JsonElement screen = truth.GetProperty("screens").EnumerateArray().First(s => s.GetProperty("id").GetString() is "SO301000");

        Assert.Equal(300, truth.GetProperty("lab").GetProperty("gridRows").GetInt32());
        Assert.Equal(150, truth.GetProperty("lab").GetProperty("navLinks").GetInt32());
        Assert.Equal("Saved", truth.GetProperty("lab").GetProperty("saveStatus").GetString());
        Assert.Equal("Error", truth.GetProperty("brokenSave").GetProperty("status").GetString());
        Assert.Equal("SO301000,AR301000,UT100000", string.Join(',', truth.GetProperty("screens").EnumerateArray().Select(s => s.GetProperty("id").GetString())));
        Assert.Equal(25, screen.GetProperty("gridRows").GetInt32());
        Assert.Equal("grid-Details", screen.GetProperty("grid").GetString());
        Assert.Contains(screen.GetProperty("fields").EnumerateArray(), f => f.GetProperty("id").GetString() is "edOrder-OrderNbr");
        Assert.Contains("id=\"edOrder-OrderNbr\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Truth_LargeScreenFactsMatchItsPageAsync()
    {
        JsonElement large = (await ControlJsonAsync(HttpMethod.Get, "/truth")).GetProperty("largeScreen");
        using HttpResponseMessage page = await SendAsync(HttpMethod.Get, _site, large.GetProperty("page").GetString()!);
        byte[] bytes = await page.Content.ReadAsByteArrayAsync(Ct);
        string html = System.Text.Encoding.UTF8.GetString(bytes);
        using HttpResponseMessage save = await SendAsync(HttpMethod.Post, _site, large.GetProperty("saveRoute").GetString()!);
        string saved = await save.Content.ReadAsStringAsync(Ct);
        JsonElement description = large.GetProperty("description");
        JsonElement shipVia = large.GetProperty("shipVia");
        JsonElement details = large.GetProperty("details");
        JsonElement row = large.GetProperty("detailsRow");
        string shipping = LargeScreenTests.Section(html, $"<qp-tab id=\"{shipVia.GetProperty("tabId").GetString()}\"", "</qp-tab>");
        string grid = LargeScreenTests.Section(html, $"<qp-grid id=\"{details.GetProperty("grid").GetString()}\"", "</qp-grid>");
        string row13 = LargeScreenTests.Section(grid, "<tr data-row=\"13\">", "</tr>");
        string itemCell = $"_InventoryID_editor\">{row.GetProperty("inventoryId").GetString()}</td>";

        Assert.Equal("SO301500", large.GetProperty("id").GetString());
        Assert.Equal("/api/screen/SO301500/save", large.GetProperty("saveRoute").GetString());
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.Contains("\"status\":\"Saved\"", saved, StringComparison.Ordinal);
        Assert.Equal("Saved", large.GetProperty("saveStatus").GetString());
        Assert.Equal(bytes.Length, large.GetProperty("pageBytes").GetInt32());
        Assert.Equal("#edDocument-OrderDesc", description.GetProperty("selector").GetString());
        Assert.Contains($"<label for=\"{description.GetProperty("id").GetString()}\">Description</label>", html, StringComparison.Ordinal);
        Assert.Equal("Shipping", shipVia.GetProperty("tab").GetString());
        Assert.False(string.IsNullOrEmpty(shipVia.GetProperty("value").GetString()));
        Assert.Contains($"<label for=\"{shipVia.GetProperty("id").GetString()}\">Ship Via</label>", shipping, StringComparison.Ordinal);
        Assert.Contains($"id=\"{shipVia.GetProperty("id").GetString()}\" type=\"text\" value=\"{shipVia.GetProperty("value").GetString()}\"", shipping, StringComparison.Ordinal);
        Assert.Equal(20, details.GetProperty("rows").GetInt32());
        Assert.Equal(details.GetProperty("rows").GetInt32(), grid.Split("<tr data-row=").Length - 1);
        Assert.Equal(13, row.GetProperty("row").GetInt32());
        Assert.Contains(itemCell, row13, StringComparison.Ordinal);
        Assert.Equal(1, html.Split(itemCell).Length - 1);
        Assert.Contains($"_Quantity_editor\">{row.GetProperty("quantity").GetString()}</td>", row13, StringComparison.Ordinal);
        Assert.Equal(39, large.GetProperty("counts").GetProperty("moreActions").GetInt32());
        Assert.Equal(16, large.GetProperty("counts").GetProperty("tabs").GetInt32());
        Assert.Equal(24, large.GetProperty("counts").GetProperty("dialogs").GetInt32());
    }

    [Fact]
    public async Task Control_UnknownRouteIs404AndWrongMethodIs405Async()
    {
        using HttpResponseMessage unknown = await SendAsync(HttpMethod.Get, _control, "/");
        using HttpResponseMessage wrong = await SendAsync(HttpMethod.Get, _control, "/deploy");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrong.StatusCode);
    }

    [Fact]
    public async Task Stop_EndsTheRunWithZeroAndClosesTheSiteAsync()
    {
        JsonElement stop = await ControlJsonAsync(HttpMethod.Post, "/stop");
        int code = await _run.WaitAsync(_wait, TimeProvider.System, Ct);

        Assert.True(stop.GetProperty("stopping").GetBoolean());
        Assert.Equal(0, code);
        _ = await Assert.ThrowsAsync<HttpRequestException>(async () => await SendAsync(HttpMethod.Get, _site, "/"));
    }

    [Fact]
    public async Task Signal_EndsTheRunWithZeroAsync()
    {
        await _stop.CancelAsync();

        Assert.Equal(0, await _run.WaitAsync(_wait, TimeProvider.System, Ct));
    }

    [Theory]
    [InlineData("--port", "x")]
    [InlineData("--port", "70000")]
    [InlineData("--control-port")]
    [InlineData("--other", "1")]
    public async Task BadArguments_EndWithTwoAndNoStartLineAsync(params string[] args)
    {
        await using LineWriter output = new();
        int code = await FixtureHost.RunAsync(args, output, TextWriter.Null, Ct);

        Assert.Equal(2, code);
        Assert.Empty(output.ToString());
    }

    [Fact]
    public async Task Ports_GivenOnTheCommandLineAreUsedAsync()
    {
        int sitePort = FreePort();
        int controlPort = FreePort();
        await using OwnRun run = new(
            ["--port", sitePort.ToString(CultureInfo.InvariantCulture), "--control-port", controlPort.ToString(CultureInfo.InvariantCulture)]);
        string line = await run.Output.FirstLineAsync(Ct).WaitAsync(_firstLine, TimeProvider.System, Ct);
        int code = await run.StopAsync();

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"fixture site=http://127.0.0.1:{sitePort}/ control=http://127.0.0.1:{controlPort}/"),
            line);
        Assert.Equal(0, code);
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // The output of the host: the first line it writes is what FirstLineAsync reads (once).
    private sealed class LineWriter : StringWriter
    {
        private readonly Channel<string> _first = Channel.CreateBounded<string>(1);

        public LineWriter()
            : base(CultureInfo.InvariantCulture)
        {
        }

        public async Task<string> FirstLineAsync(CancellationToken cancellationToken) =>
            await _first.Reader.ReadAsync(cancellationToken);

        public override async Task WriteLineAsync(string? value)
        {
            await base.WriteLineAsync(value);
            if (!_first.Writer.TryWrite(value ?? string.Empty))
            {
                return;
            }

            _ = _first.Writer.TryComplete();
        }
    }

    // A run of the host of its own, beside the one of the class: its dispose stops the run and waits for its end
    // before the output it writes to is disposed.
    private sealed class OwnRun : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task<int> _run;

        public OwnRun(string[] args) => _run = FixtureHost.RunAsync(args, Output, TextWriter.Null, _stop.Token);

        // The output the run writes to.
        public LineWriter Output { get; } = new();

        public async Task<int> StopAsync()
        {
            await _stop.CancelAsync();
            return await _run.WaitAsync(_wait, TimeProvider.System, CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            _ = await StopAsync();
            _stop.Dispose();
            await Output.DisposeAsync();
        }
    }
}
