using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// Fix #33 for the net of the host: a request that failed stays in the table as failed, and a mark is a cut (a request
// that started before it never comes back to the table, even when it answers after it). The net lab of the fixture
// (/__netpage) fetches a slow route, a route that cuts its connection, a route the page aborts and a port that refuses.
public sealed class NetCutTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Slow = "/__slow";
    private const string Cut = "/__cut";
    private const string Hold = "/__hold";

    private readonly LabHost _lab = fixture.Lab;

    private async Task<string> OpenAsync(string session)
    {
        HostReply reply = await _lab.AskAsync(session, "open", "/__netpage");
        Assert.Equal(0, reply.Code);
        return session;
    }

    private int Requests(string path) => _lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // Waits until the fixture has seen the request, and a moment more: the event of the request reached the host.
    private async Task SeenAsync(string path, int count)
    {
        for (int attempt = 0; attempt < 300 && Requests(path) < count; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(Requests(path) >= count, "the fixture never saw " + path);
        await Task.Delay(300, TestContext.Current.CancellationToken);
    }

    // The answer of /__slow for its n-th request.
    private static string SlowLine(int n)
    {
        string number = n.ToString(CultureInfo.InvariantCulture);
        int size = "{\"n\":}".Length + number.Length;
        return "1 match: GET /__slow 200 " + size.ToString(CultureInfo.InvariantCulture) + " B n=" + number;
    }

    // The text of the failure and the query of the URL never reach the answer.
    private static void AssertNoFailureDetail(string line)
    {
        foreach (string forbidden in new[] { "net::", "ERR_", "token", "secret", "?", "127.0.0.1", "http", "aborted", "connection" })
        {
            Assert.DoesNotContain(forbidden, line, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- a failed request stays in net ----

    // #drop: the server cuts the connection. #abort: the page aborts the request it made. #refused: nobody listens.
    [Theory]
    [InlineData("drop", "*__drop*", "/__drop")]
    [InlineData("abort", "*__hold*", "/__hold")]
    [InlineData("refused", "*__refused*", "/__refused")]
    public async Task Net_ARequestThatFailed_ShowsAsFailedWithoutTheFailureOrTheQueryAsync(string button, string glob, string path)
    {
        string s = await OpenAsync("failed-" + button);
        _ = await _lab.AskAsync(s, "act", "css:#" + button);
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        HostReply plain = await _lab.AskAsync(s, "net", glob);
        HostReply valued = await _lab.AskAsync(s, "net", glob, "a");

        Assert.Equal(0, plain.Code);
        Assert.Equal("1 match: GET " + path + " failed", plain.Line);
        // a failed request has no body: a JSON path asked for gives no token
        Assert.Equal(0, valued.Code);
        Assert.Equal("1 match: GET " + path + " failed", valued.Line);
        AssertNoFailureDetail(plain.Line);
        AssertNoFailureDetail(valued.Line);
    }

    // ---- a failure after the response leaves the line of the response alone ----

    // /__cut sends its headers and the start of its body, then cuts the connection: the request had a response, then
    // it failed. Its line is the line of the response only.
    [Fact]
    public async Task Net_ARequestThatFailsAfterItsResponse_ShowsOnlyItsStatusLineAsync()
    {
        string s = await OpenAsync("cut-after-response");
        int n = Requests(Cut) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#cut");
        await SeenAsync(Cut, n);
        await Task.Delay(FixtureServer.CutHeadersDelay + FixtureServer.CutDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        HostReply plain = await _lab.AskAsync(s, "net", "*__cut*");
        HostReply valued = await _lab.AskAsync(s, "net", "*__cut*", "a");

        Assert.Equal(0, plain.Code);
        Assert.StartsWith("1 match: GET /__cut 200 ", plain.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("failed", plain.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(";", plain.Line, StringComparison.Ordinal);
        Assert.StartsWith("1 match: GET /__cut 200 ", valued.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("failed", valued.Line, StringComparison.Ordinal);
        AssertNoFailureDetail(plain.Line);
        AssertNoFailureDetail(valued.Line);
    }

    // Two requests to the same URL at once, one aborted by the page after 100 ms: each keeps its own line, in the order
    // they started, and the healthy one is not marked failed.
    [Theory]
    [InlineData("pair", "GET /__pair 200 8 B; GET /__pair failed")]
    [InlineData("pair-reversed", "GET /__pair failed; GET /__pair 200 8 B")]
    public async Task Net_TwoRequestsToTheSameUrlOneFailing_KeepTheirOwnLinesAsync(string button, string lines)
    {
        string s = await OpenAsync(button);
        _ = await _lab.AskAsync(s, "act", "css:#" + button);
        await Task.Delay(FixtureServer.PairDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        HostReply net = await _lab.AskAsync(s, "net", "*__pair*");
        HostReply valued = await _lab.AskAsync(s, "net", "*__pair*", "ok");

        Assert.Equal(0, net.Code);
        Assert.Equal("2 matches: " + lines, net.Line);
        Assert.Equal("2 matches: " + lines.Replace("8 B", "8 B ok=1", StringComparison.Ordinal), valued.Line);
    }

    [Fact]
    public async Task Net_ACompletedRequest_KeepsItsLineByteForByteAsync()
    {
        string s = await OpenAsync("completed");
        int n = Requests(Slow) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#slow");

        // The net waits for the answer that is on its way (the slow route takes 2 s, the wait is 5 s).
        HostReply net = await _lab.AskAsync(s, "net", "*__slow*", "n");
        HostReply plain = await _lab.AskAsync(s, "net", "*__slow*");

        Assert.Equal(SlowLine(n), net.Line);
        Assert.Equal(SlowLine(n)[..^(" n=".Length + n.ToString(CultureInfo.InvariantCulture).Length)], plain.Line);
    }

    [Fact]
    public async Task Net_AFailedAndACompletedRequest_AreBothListedInTheirOrderAsync()
    {
        string s = await OpenAsync("mixed");
        int n = Requests(Slow) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        await SeenAsync(Slow, n);
        _ = await _lab.AskAsync(s, "act", "css:#drop");

        HostReply net = await _lab.AskAsync(s, "net", "*__*o*");

        string slow = SlowLine(n)["1 match: ".Length..^(" n=".Length + n.ToString(CultureInfo.InvariantCulture).Length)];
        Assert.Equal("2 matches: " + slow + "; GET /__drop failed", net.Line);
    }

    // ---- a mark is a cut ----

    [Fact]
    public async Task Mark_ARequestThatStartsBeforeAndAnswersAfter_IsNotInTheNetAndOneAfterTheMarkIsAsync()
    {
        string s = await OpenAsync("mark-cut");
        int first = Requests(Slow) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        await SeenAsync(Slow, first);

        HostReply mark = await _lab.AskAsync(s, "mark");
        await Task.Delay(FixtureServer.SlowDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply afterTheAnswer = await _lab.AskAsync(s, "net", "*__slow*");
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        HostReply next = await _lab.AskAsync(s, "net", "*__slow*", "n");

        Assert.Equal(0, mark.Code);
        Assert.Equal("0 matches", afterTheAnswer.Line);
        Assert.Equal(SlowLine(first + 1), next.Line);
    }

    // The first request answers after the mark, while the second (the same URL, started after the mark) is still on
    // its way: the answer of the first is not given to the second.
    [Fact]
    public async Task Mark_TwoRequestsToTheSameUrlAcrossTheMark_DoNotSwapAsync()
    {
        string s = await OpenAsync("mark-swap");
        int first = Requests(Slow) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        await SeenAsync(Slow, first);

        _ = await _lab.AskAsync(s, "mark");
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        await SeenAsync(Slow, first + 1);
        HostReply net = await _lab.AskAsync(s, "net", "*__slow*", "n");
        await Task.Delay(FixtureServer.SlowDelay, TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply again = await _lab.AskAsync(s, "net", "*__slow*", "n");

        Assert.Equal(SlowLine(first + 1), net.Line);
        Assert.Equal(SlowLine(first + 1), again.Line);
    }

    // The request that is on its way at the mark holds no net after it: the net answers without waiting for it.
    [Fact]
    public async Task Mark_ARequestOnItsWayAtTheMark_IsNotWaitedForAsync()
    {
        string s = await OpenAsync("mark-wait");
        int first = Requests(Slow) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#slow");
        await SeenAsync(Slow, first);
        _ = await _lab.AskAsync(s, "mark");

        HostReply net = await _lab.AskAsync(s, "net", "*__slow*");
        await Task.Delay(FixtureServer.SlowDelay, TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply later = await _lab.AskAsync(s, "net", "*__slow*");

        Assert.Equal("0 matches", net.Line);
        Assert.Equal("0 matches", later.Line);
    }

    // /__cut started before the mark; its response and its failure both come after it: nothing of it shows.
    [Fact]
    public async Task Mark_ARequestThatAnswersAndFailsAfterTheMark_ShowsNothingAsync()
    {
        string s = await OpenAsync("mark-cut-both");
        int n = Requests(Cut) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#cut");
        await SeenAsync(Cut, n);

        _ = await _lab.AskAsync(s, "mark");
        HostReply before = await _lab.AskAsync(s, "net", "*__cut*");
        await Task.Delay(FixtureServer.CutHeadersDelay + FixtureServer.CutDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply after = await _lab.AskAsync(s, "net", "*__cut*");

        Assert.Equal("0 matches", before.Line);
        Assert.Equal("0 matches", after.Line);
    }

    // /__cut had its response before the mark, and it fails after it: the failure of the old table does not come back.
    [Fact]
    public async Task Mark_ARequestAnsweredBeforeTheMarkThatFailsAfterIt_ShowsNothingAsync()
    {
        string s = await OpenAsync("mark-cut-failure");
        int n = Requests(Cut) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#cut");
        await SeenAsync(Cut, n);

        // the headers came at 1 s, the cut comes at 4 s
        await Task.Delay(FixtureServer.CutHeadersDelay + TimeSpan.FromSeconds(0.8), TimeProvider.System, TestContext.Current.CancellationToken);
        _ = await _lab.AskAsync(s, "mark");
        await Task.Delay(FixtureServer.CutDelay, TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply after = await _lab.AskAsync(s, "net", "*__cut*");

        Assert.Equal("0 matches", after.Line);
    }

    // /__hold started before the mark and the page aborts it after the mark: its failure stays out, and a request
    // that fails after the mark still shows.
    [Fact]
    public async Task Mark_ARequestThatFailsAfterTheMark_ShowsNothingAndANewFailureShowsAsync()
    {
        string s = await OpenAsync("mark-late-abort");
        int n = Requests(Hold) + 1;
        _ = await _lab.AskAsync(s, "act", "css:#late-abort");
        await SeenAsync(Hold, n);

        _ = await _lab.AskAsync(s, "mark");
        await Task.Delay(TimeSpan.FromSeconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
        HostReply old = await _lab.AskAsync(s, "net", "*__hold*");
        _ = await _lab.AskAsync(s, "act", "css:#drop");
        HostReply fresh = await _lab.AskAsync(s, "net", "*__*o*");

        Assert.Equal("0 matches", old.Line);
        Assert.Equal("1 match: GET /__drop failed", fresh.Line);
    }
}
