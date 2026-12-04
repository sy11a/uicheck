using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The net helper of a parked test on a table past its most rows (5000): the table let its oldest rows go, so the count
// of the matches it kept is not the count of every request, and the helper fails the step as the host's answer would,
// before it compares the count. The flood page of the tabs lab asks for its ping more than 5000 times.
[Collection(ParkedSerial.Name)]
public sealed class ParkedNetFloodTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    // The longest the flood may take to reach the fixture.
    private static readonly TimeSpan _flood = TimeSpan.FromSeconds(60);

    private readonly ParkedWorld _world = fixture.World;

    // The pings of the flood the fixture saw.
    private int Pings() =>
        _world.Lab.Fixture.RequestLog.Count(request => request is { Path: FixtureServer.TabsPingPath, Query: "?from=flood" });

    [Fact]
    public async Task ExpectNet_OnATableThatLetOlderRowsGo_FailsWithThatAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        int before = Pings();
        await run.Test.OpenAsync(FixtureServer.TabsFloodPath);
        await run.Test.ActAsync("css:#requests");

        long began = TimeProvider.System.GetTimestamp();
        while (Pings() - before < FixtureServer.TabsFloodRequests)
        {
            Assert.True(TimeProvider.System.GetElapsedTime(began) < _flood, "the flood did not reach the fixture");
            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        // A count of as many matches as the table keeps rows: once that many came, the table let older rows go.
        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync("*__tabs/ping*", path: null, count: 5000));

        Assert.Contains("net: older rows dropped", message, StringComparison.Ordinal);
    }
}
