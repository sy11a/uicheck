using System.Globalization;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// Fix #33 in the net helper of a parked test: a request that failed is a match that has its end (the count waits for
// it no longer, and it has no status), and the mark of the helper is a cut as the mark of the host is. The net lab of
// the fixture (/__netpage) fetches a slow route (it answers after FixtureServer.SlowDelay) and a route that cuts its
// connection.
[Collection(ParkedSerial.Name)]
public sealed class ParkedNetCutTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Slow = "/__slow";
    private const string Cut = "/__cut";
    private const string Hold = "/__hold";

    // The step names no JSON path.
    private const string? NoPath = null;

    private readonly ParkedWorld _world = fixture.World;

    private int Requests(string path) => _world.Lab.Fixture.RequestedPaths.Count(seen => seen == path);

    // Waits until the fixture has seen the request, and a moment more: the event of the request reached the helper.
    private async Task SeenAsync(string path, int count)
    {
        for (int attempt = 0; attempt < 300 && Requests(path) < count; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(Requests(path) >= count, "the fixture never saw " + path);
        await Task.Delay(300, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ExpectNet_ARequestThatFailed_IsAMatchThatEndedAndTheWaitDoesNotRunOutAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        await run.Test.ActStepAsync("css:#drop");

        long start = TimeProvider.System.GetTimestamp();
        await run.Test.ExpectNetStepAsync("*__drop*", NoPath, 1);
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        string status = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*__drop*", NoPath, 1, new NetExpect("GET", 200)));

        // the wait of the net is 5 s: a failed match ends it
        Assert.True(took < TimeSpan.FromSeconds(4), took.ToString());
        Assert.Contains("net match 1: status", status, StringComparison.Ordinal);
        Assert.DoesNotContain("pending", status, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "net::", "ERR_", "token", "secret", "127.0.0.1", "__drop" })
        {
            Assert.DoesNotContain(forbidden, status, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Mark_ARequestThatStartsBeforeAndAnswersAfter_IsNotCountedAndOneAfterTheMarkIsAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        int first = Requests(Slow) + 1;
        await run.Test.ActStepAsync("css:#slow");
        await SeenAsync(Slow, first);

        await run.Test.MarkStepAsync();
        await Task.Delay(FixtureServer.SlowDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        await run.Test.ExpectNetStepAsync("*__slow*", NoPath, 0);
        await run.Test.ActStepAsync("css:#slow");
        await run.Test.ExpectNetStepAsync("*__slow*", "n", 1, new NetExpect("GET", 200, (first + 1).ToString(CultureInfo.InvariantCulture)));
    }

    // The first request answers after the mark while the second (the same URL, started after it) is on its way: the
    // answer of the first is not given to the second.
    [Fact]
    public async Task Mark_TwoRequestsToTheSameUrlAcrossTheMark_DoNotSwapAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        int first = Requests(Slow) + 1;
        await run.Test.ActStepAsync("css:#slow");
        await SeenAsync(Slow, first);

        await run.Test.MarkStepAsync();
        await run.Test.ActStepAsync("css:#slow");
        await SeenAsync(Slow, first + 1);

        string second = (first + 1).ToString(CultureInfo.InvariantCulture);
        await run.Test.ExpectNetStepAsync("*__slow*", "n", 1, new NetExpect("GET", 200, second));
        await Task.Delay(FixtureServer.SlowDelay, TimeProvider.System, TestContext.Current.CancellationToken);
        await run.Test.ExpectNetStepAsync("*__slow*", "n", 1, new NetExpect("GET", 200, second));
    }

    // /__cut sends its headers, then cuts the connection: the match keeps the status of its response.
    [Fact]
    public async Task ExpectNet_ARequestThatFailsAfterItsResponse_KeepsItsStatusAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        int n = Requests(Cut) + 1;
        await run.Test.ActStepAsync("css:#cut");
        await SeenAsync(Cut, n);
        await Task.Delay(FixtureServer.CutHeadersDelay + FixtureServer.CutDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        await run.Test.ExpectNetStepAsync("*__cut*", NoPath, 1, new NetExpect("GET", 200));
    }

    // Two requests to the same URL at once, the second aborted by the page: each keeps its own status (a failed match
    // has status 0).
    [Fact]
    public async Task ExpectNet_TwoRequestsToTheSameUrlOneFailing_KeepTheirOwnStatusAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        await run.Test.ActStepAsync("css:#pair");
        await Task.Delay(FixtureServer.PairDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        await run.Test.ExpectNetStepAsync("*__pair*", "ok", 2, new NetExpect("GET", 200, "1"), new NetExpect("GET", 0));
    }

    // /__cut started before the mark of the helper, and both its response and its failure come after it; /__hold is
    // aborted by the page after the mark: nothing of either is counted.
    [Fact]
    public async Task Mark_RequestsThatAnswerOrFailAfterTheMark_AreNotCountedAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/__netpage");
        int cut = Requests(Cut) + 1;
        int hold = Requests(Hold) + 1;
        await run.Test.ActStepAsync("css:#cut");
        await run.Test.ActStepAsync("css:#late-abort");
        await SeenAsync(Cut, cut);
        await SeenAsync(Hold, hold);

        await run.Test.MarkStepAsync();
        await Task.Delay(FixtureServer.CutHeadersDelay + FixtureServer.CutDelay + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);

        await run.Test.ExpectNetStepAsync("*__cut*", NoPath, 0);
        await run.Test.ExpectNetStepAsync("*__hold*", NoPath, 0);
    }
}
