using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The net helper of a parked test: the requests of the page as the net command lists them, asserted by
// the method, the status and the value token, and never named in a failure line.
[Collection(ParkedSerial.Name)]
public sealed partial class ParkedNetTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Save = "role:button[name=\"Save\"]";

    // The step names no JSON path.
    private const string? NoPath = null;

    private readonly ParkedWorld _world = fixture.World;

    [GeneratedRegex(@" status=(?<token>.+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StatusToken { get; }

    // What the host prints for the value of the status of the save: the token the journal holds.
    private async Task<string> HostTokenAsync(string session)
    {
        _ = await _world.Lab.AskAsync(session, "open", "/");
        _ = await _world.Lab.AskAsync(session, "act", Save);
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        HostReply net = await _world.Lab.AskAsync(session, "net", "*save*", "status");
        Assert.Equal(0, net.Code);
        Match match = StatusToken.Match(net.Line);
        Assert.True(match.Success, net.Line);
        return match.Groups["token"].Value;
    }

    // Everything a failure line may not hold: the URL, its query, a header, a body.
    private static void AssertNoRequestDetail(string message)
    {
        foreach (string forbidden in new[]
        {
            "127.0.0.1", "http", "/api/save", "token", "secret", "?", "content-type", "application/json",
            "{\"", "\"build\"", "Content-Length",
        })
        {
            Assert.DoesNotContain(forbidden, message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ExpectNet_ASaveRightAfterTheClick_PassesWithTheTokenTheHostPrintsAsync()
    {
        string token = await HostTokenAsync("net-token");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");

        // The click answers before its request is done: the helper waits for the answer of the save.
        await run.Test.ActAsync(Save);
        await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 200, token));

        Assert.Equal("p\"Saved\"", token);
    }

    [Fact]
    public async Task ExpectNet_ASaveWithoutAValue_PassesOnMethodAndStatusAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");

        await run.Test.ActAsync(Save);
        await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200));
        await run.Test.ExpectNetAsync("*save*", "status", 1);
    }

    [Fact]
    public async Task ExpectNet_ABrokenSave_FailsOnTheStatusAndKeepsTheBodyOutOfTheLineAsync()
    {
        await _world.Lab.Fixture.BreakSaveAsync();
        try
        {
            string token = await HostTokenAsync("net-broken");
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync("/");
            await run.Test.ActAsync(Save);

            string message = await ParkedAssert.FailureAsync(
                async () => await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 200, "p\"Saved\"")));

            Assert.Equal("p\"Error\"", token);
            Assert.Contains("net match 1: status", message, StringComparison.Ordinal);
            Assert.Contains("500", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Error", message, StringComparison.Ordinal);
            AssertNoRequestDetail(message);

            // The same save with the status it really has: the step passes.
            await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 500, token));
        }
        finally
        {
            await _world.Lab.Fixture.ResetSwitchesAsync();
        }
    }

    [Fact]
    public async Task ExpectNet_AWrongCount_FailsOnTheNumberOfTheMatchesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);

        string tooMany = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, 2, new NetExpect("POST", 200)));
        string tooFew = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, 0));

        Assert.Contains("net: the number of the matches", tooMany, StringComparison.Ordinal);
        Assert.Contains("net: the number of the matches", tooFew, StringComparison.Ordinal);
        AssertNoRequestDetail(tooMany);
        AssertNoRequestDetail(tooFew);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public async Task ExpectNet_MoreExpectsThanTheCount_FailsBeforeLookingAtTheRequestsAsync(int count, int listed)
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);
        NetExpect[] expected = [.. Enumerable.Repeat(new NetExpect("POST", 200), listed)];

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, count, expected));

        Assert.Equal("net: more matches expected than the count", message);
    }

    [Fact]
    public async Task ExpectNet_CountZeroWithNoMatch_PassesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");

        await run.Test.ExpectNetAsync("*nothing-like-this*", NoPath, 0);
    }

    [Fact]
    public async Task ExpectNet_AStringAndABareWord_AreNotTheSameValueTokenAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);

        // The string is quoted as text of the page, the bare word is not: a string and a word differ.
        await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 200, "p\"Saved\""));
        string bare = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", "status", 1, new NetExpect("POST", 200, "Saved")));
        Assert.Contains("net match 1: status", bare, StringComparison.Ordinal);

        // A number is a bare token: the quoted number is another value.
        await run.Test.ExpectNetAsync("*save*", "id", 1, new NetExpect("POST", 200, "10042"));
        string quoted = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", "id", 1, new NetExpect("POST", 200, "p\"10042\"")));
        Assert.Contains("net match 1: id", quoted, StringComparison.Ordinal);

        // A path the body does not have says so, as the host does.
        await run.Test.ExpectNetAsync("*save*", "nothing.here", 1, new NetExpect("POST", 200, "missing"));
    }

    [Fact]
    public async Task ExpectNet_AValueWithoutAPath_FailsWithoutNamingTheRequestAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200, "p\"Saved\"")));

        Assert.Equal("net match 1: a value needs a JSON path", message);
    }

    [Fact]
    public async Task ExpectNet_AWrongMethod_FailsOnTheMethodAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("GET", 200)));

        Assert.Contains("net match 1: method", message, StringComparison.Ordinal);
        AssertNoRequestDetail(message);
    }

    [Fact]
    public async Task ExpectNet_AnEmptyGlob_FailsWithTheLineOfTheHostAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        HostReply host = await _world.Lab.AskAsync("net-glob", "net");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectNetAsync(string.Empty, NoPath, 0));

        Assert.Equal("net needs a glob", host.Line);
        Assert.Equal(host.Line, message);
    }

    [Fact]
    public async Task ExpectNet_ARequestWithAQueryAndAnAnswer_NeverPutsTheQueryOrTheBodyInAFailureAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");

        // The refresh button asks for /__build?token=secret and the server answers a JSON body.
        await run.Test.ActAsync("css:#btn-refresh");
        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__build*", "build", 1, new NetExpect("GET", 500, "p\"b1\"")));
        string wrongValue = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__build*", "build", 1, new NetExpect("GET", 200, "p\"b9\"")));

        // The glob matches the path and the query of the request, and the step passes with the real values.
        await run.Test.ExpectNetAsync("*__build?token=*", "build", 1, new NetExpect("GET", 200, "p\"b1\""));
        Assert.Contains("net match 1: status", message, StringComparison.Ordinal);
        Assert.Contains("net match 1: build", wrongValue, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", message, StringComparison.Ordinal);
        Assert.DoesNotContain("__build", message, StringComparison.Ordinal);
    }

    // ---- mark ----

    [Fact]
    public async Task Mark_ASaveBeforeTheMarkIsNotCounted_AndOneAfterItIsAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);
        // The save has its answer before the mark.
        await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200));

        await run.Test.MarkAsync();

        await run.Test.ExpectNetAsync("*save*", NoPath, 0);
        string counted = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200)));
        Assert.Contains("net: the number of the matches", counted, StringComparison.Ordinal);

        await run.Test.ActAsync(Save);
        await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200));
    }

    [Fact]
    public async Task Mark_BeforeTheFirstOpen_DoesNothingAndDoesNotFailAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        await run.Test.MarkAsync();
        await run.Test.OpenAsync("/");
        await run.Test.ActAsync(Save);

        await run.Test.ExpectNetAsync("*save*", NoPath, 1, new NetExpect("POST", 200));
    }

    // The longest the browser of the helper may take to bring the whole of a big body: far over the time on an idle
    // machine, so a loaded one still has it.
    private static readonly TimeSpan _bodyBound = TimeSpan.FromSeconds(60);

    // The times the pages of the big bodies said that their fetch has the whole body (or gave it up).
    private int BodiesCame() => _world.Lab.Fixture.RequestedPaths.Count(seen => seen == FixtureServer.BigBodyCamePath);

    // Clicks the button and waits until the page says that its fetch has read the whole body or given it up: from then
    // on the browser has the whole answer, and the step of the helper that follows reads a body that has come. A big
    // body can take longer than the helper's own wait for a body on a loaded machine, and one still on its way reads
    // pending, which is right for what the helper saw but is not what these tests prove. The wait polls the requests
    // the fixture saw; it never repeats a step.
    private async Task ActUntilTheBodyCameAsync(ParkedRun run, string button)
    {
        int before = BodiesCame();
        await run.Test.ActAsync("css:#" + button);
        long started = TimeProvider.System.GetTimestamp();
        while (BodiesCame() <= before && TimeProvider.System.GetElapsedTime(started) < _bodyBound)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.True(BodiesCame() > before, "the page never said that the body of #" + button + " came");
    }

    // ---- the cap of a body ----

    // The fixture serves the bodies as the names say: a Content-Length, or chunked without one.
    [Theory]
    [InlineData("length", 8388609)]
    [InlineData("chunked", 8388609)]
    [InlineData("length", 8388607)]
    [InlineData("chunked", 8388607)]
    [InlineData("chunked", 17000000)]
    public async Task TheBigBodiesOfTheFixture_HaveTheirSizeAndTheirFramingAsync(string kind, int bytes)
    {
        // Straight to the loopback fixture: a system proxy (Windows) must not stand in between.
        using SocketsHttpHandler direct = new() { UseProxy = false };
        using HttpClient client = new(direct, disposeHandler: false);
        // The headers as they came: a buffered read would fill in the length.
        using HttpResponseMessage response = await client.GetAsync(
            _world.Lab.Url("/__big/" + kind + "/" + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken);
        bool chunked = response.Headers.TransferEncodingChunked is true;
        long? length = response.Content.Headers.ContentLength;
        byte[] body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal(bytes, body.Length);
        Assert.Equal(kind is "chunked", chunked);
        Assert.Equal(kind is "chunked" ? null : bytes, length);
    }

    // Over 8 MB, by the Content-Length before the read or by the size after it: the value token is not-json, in the
    // answer of the host and in the helper alike.
    [Theory]
    [InlineData("over-length")]
    [InlineData("over-chunked")]
    public async Task ExpectNet_ABodyOverTheCap_IsNotJsonInTheHostAndInTheHelperAsync(string button)
    {
        string host = await HostBigTokenAsync("net-cap-" + button, button);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__bigpage");
        await ActUntilTheBodyCameAsync(run, button);

        await run.Test.ExpectNetAsync("*__big/*", "status", 1, new NetExpect("GET", 200, "not-json"));
        string read = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__big/*", "status", 1, new NetExpect("GET", 200, "p\"Big\"")));

        Assert.Equal("not-json", host);
        Assert.Contains("net match 1: status", read, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("under-length")]
    [InlineData("under-chunked")]
    public async Task ExpectNet_ABodyJustUnderTheCap_IsReadInTheHostAndInTheHelperAsync(string button)
    {
        string host = await HostBigTokenAsync("net-cap-" + button, button);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__bigpage");
        await ActUntilTheBodyCameAsync(run, button);

        await run.Test.ExpectNetAsync("*__big/*", "status", 1, new NetExpect("GET", 200, "p\"Big\""));

        Assert.Equal("p\"Big\"", host);
    }

    // A Content-Length of 30 digits (from the raw route of the fixture: Kestrel does not send one): too long for a
    // number, so it is over the cap, and the value token is not-json in the host and in the helper. Fails on 7165f5c
    // (the length was no number, the body was read: p"Huge").
    [Fact]
    public async Task ExpectNet_AContentLengthOfThirtyDigits_IsNotJsonInTheHostAndInTheHelperAsync()
    {
        string host = await HostBigTokenAsync("net-cap-huge", "huge-length", "/__hugepage", "*__huge/*");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__hugepage");
        await ActUntilTheBodyCameAsync(run, "huge-length");

        await run.Test.ExpectNetAsync("*__huge/*", "status", 1, new NetExpect("GET", 200, "not-json"));
        string read = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__huge/*", "status", 1, new NetExpect("GET", 200, "p\"Huge\"")));

        Assert.Equal("not-json", host);
        Assert.Contains("net match 1: status", read, StringComparison.Ordinal);
        AssertNoRequestDetail(read);
    }

    // The control: the same raw route with a true length is read, so the not-json above is the length, not a body
    // the browser could not give.
    [Fact]
    public async Task ExpectNet_TheRawRouteWithATrueLength_IsReadInTheHostAndInTheHelperAsync()
    {
        string host = await HostBigTokenAsync("net-cap-small", "small-length", "/__hugepage", "*__huge/*");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__hugepage");
        await ActUntilTheBodyCameAsync(run, "small-length");

        await run.Test.ExpectNetAsync("*__huge/*", "status", 1, new NetExpect("GET", 200, "p\"Huge\""));

        Assert.Equal("p\"Huge\"", host);
    }

    // The raw route of the fixture sends the header as it is: 30 digits, and the small body until the close.
    [Fact]
    public async Task TheRawRouteOfTheFixture_SendsAContentLengthOfThirtyDigitsAsync()
    {
        // Straight to the loopback fixture: a system proxy (Windows) must not stand in between.
        using SocketsHttpHandler direct = new() { UseProxy = false };
        using HttpClient http = new(direct, disposeHandler: false);
        string page = await http.GetStringAsync(_world.Lab.Url("/__hugepage"), TestContext.Current.CancellationToken);
        Match raw = RawUrl.Match(page);
        Assert.True(raw.Success, "the page names no raw url");
        using System.Net.Sockets.TcpClient client = new();
        await client.ConnectAsync("127.0.0.1", int.Parse(raw.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture), TestContext.Current.CancellationToken);
        System.Net.Sockets.NetworkStream stream = client.GetStream();
        await stream.WriteAsync("GET /__huge/length HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray(), TestContext.Current.CancellationToken);
        using StreamReader reader = new(stream, System.Text.Encoding.ASCII);

        string answer = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);

        Assert.Contains("\r\nContent-Length: 123456789012345678901234567890\r\n", answer, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n{\"status\":\"Huge\"}", answer, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"fetch\('http://127\.0\.0\.1:(?<port>[0-9]{1,5})/__huge/length'\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RawUrl { get; }

    // ---- the memory guard of a body without a length ----

    // The bytes of the JSON body of /__huge/tiny of the raw route: under the cap. Each byte is a chunk of its own on
    // the wire, six bytes with its framing, and the last chunk is five.
    private const int TinyBodyBytes = 3_000_000;

    private const long TinyWireBytes = (TinyBodyBytes * 6L) + 5;

    // Twice the cap of a body: the memory guard.
    private const long GuardBytes = 2L * 8 * 1024 * 1024;

    // The port of the raw route, from the page that fetches from it.
    private async Task<int> RawPortAsync()
    {
        // Straight to the loopback fixture: a system proxy (Windows) must not stand in between.
        using SocketsHttpHandler direct = new() { UseProxy = false };
        using HttpClient http = new(direct, disposeHandler: false);
        string page = await http.GetStringAsync(_world.Lab.Url("/__hugepage"), TestContext.Current.CancellationToken);
        Match raw = RawUrl.Match(page);
        Assert.True(raw.Success, "the page names no raw url");
        return int.Parse(raw.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    // A chunked body over twice the cap, without a length: the size the browser received is over the guard, the body
    // is not read, and the value token is not-json in the host and in the helper, as for any body over the cap.
    [Fact]
    public async Task ExpectNet_AChunkedBodyOverTwiceTheCap_IsNotJsonInTheHostAndInTheHelperAsync()
    {
        string host = await HostBigTokenAsync("net-cap-twice-chunked", "twice-chunked");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__bigpage");
        await ActUntilTheBodyCameAsync(run, "twice-chunked");

        await run.Test.ExpectNetAsync("*__big/*", "status", 1, new NetExpect("GET", 200, "not-json"));
        string read = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__big/*", "status", 1, new NetExpect("GET", 200, "p\"Big\"")));

        Assert.Equal("not-json", host);
        Assert.Contains("net match 1: status", read, StringComparison.Ordinal);
        AssertNoRequestDetail(read);
    }

    // The raw route serves a JSON body of 3 MB, under the cap, in chunks of one byte: 18 MB on the wire, over the
    // guard. That the body goes unread is seen here alone: read, it would be p"Huge", as it was before the guard. What
    // the code does: the guard measures the framing too, so a body under the cap in chunks of five bytes or less is not
    // read (against "a body under the cap is always read" in NetCommand).
    [Fact]
    public async Task ExpectNet_ABodyUnderTheCapWhoseChunkFramingIsOverTheGuard_IsNotReadInTheHostAndInTheHelperAsync()
    {
        string host = await HostBigTokenAsync("net-cap-tiny-chunked", "tiny-chunked", "/__hugepage", "*__huge/*");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__hugepage");
        await ActUntilTheBodyCameAsync(run, "tiny-chunked");

        await run.Test.ExpectNetAsync("*__huge/*", "status", 1, new NetExpect("GET", 200, "not-json"));
        string read = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__huge/*", "status", 1, new NetExpect("GET", 200, "p\"Huge\"")));

        Assert.Equal("not-json", host);
        Assert.Contains("net match 1: status", read, StringComparison.Ordinal);
        AssertNoRequestDetail(read);
    }

    // The tiny chunks of the raw route as the test above says: a JSON body under the cap, decoded, over the guard on
    // the wire.
    [Fact]
    public async Task TheTinyChunksOfTheRawRoute_AreABodyUnderTheCapAndOverTheGuardOnTheWireAsync()
    {
        int port = await RawPortAsync();
        // Straight to the loopback fixture: a system proxy (Windows) must not stand in between.
        using SocketsHttpHandler direct = new() { UseProxy = false };
        using HttpClient http = new(direct, disposeHandler: false);
        using HttpResponseMessage response = await http.GetAsync(
            new Uri("http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/__huge/tiny"),
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken);
        bool chunked = response.Headers.TransferEncodingChunked is true;
        long? length = response.Content.Headers.ContentLength;
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        using System.Net.Sockets.TcpClient client = new();
        await client.ConnectAsync("127.0.0.1", port, TestContext.Current.CancellationToken);
        System.Net.Sockets.NetworkStream stream = client.GetStream();
        await stream.WriteAsync("GET /__huge/tiny HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray(), TestContext.Current.CancellationToken);
        await using MemoryStream wire = new();
        await stream.CopyToAsync(wire, TestContext.Current.CancellationToken);
        byte[] answer = wire.ToArray();
        int headEnd = answer.AsSpan().IndexOf("\r\n\r\n"u8) + 4;

        Assert.True(chunked);
        Assert.Null(length);
        Assert.Equal(TinyBodyBytes, body.Length);
        Assert.StartsWith("{\"status\":\"Huge\",\"pad\":\"x", body, StringComparison.Ordinal);
        Assert.EndsWith("x\"}", body, StringComparison.Ordinal);
        Assert.Equal(TinyWireBytes, answer.LongLength - headEnd);
        Assert.True(TinyBodyBytes < GuardBytes / 2 && TinyWireBytes > GuardBytes);
    }

    // What the host prints for the value of the status of the big body the button fetches.
    private async Task<string> HostBigTokenAsync(string session, string button, string page = "/__bigpage", string glob = "*__big/*")
    {
        _ = await _world.Lab.AskAsync(session, "open", page);
        _ = await _world.Lab.AskAsync(session, "act", "css:#" + button);
        for (int attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            HostReply net = await _world.Lab.AskAsync(session, "net", glob, "status");
            Assert.Equal(0, net.Code);
            Match match = StatusToken.Match(net.Line);

            // A body still on its way reads pending: the host is asked again until the body has come.
            if (match.Success && !string.Equals(match.Groups["token"].Value, NetCommand.PendingValue, StringComparison.Ordinal))
            {
                return match.Groups["token"].Value;
            }
        }

        Assert.Fail("the host never answered the big body with a status of a body that came");
        return string.Empty;
    }
}
