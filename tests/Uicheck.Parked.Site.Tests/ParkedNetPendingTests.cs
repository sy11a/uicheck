using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The net helper of a parked test on an answer whose body the page never reads (the calls lab of the fixture: #unread
// asks the ping and keeps its answer unread): the body never comes in, so its value was not read. The helper fails the
// step with the bare word pending whatever value it expects, the word not-json and the word pending too.
[Collection(ParkedSerial.Name)]
public sealed class ParkedNetPendingTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Glob = "*__calls/ping*";

    private readonly ParkedWorld _world = fixture.World;

    private int Requests() => _world.Lab.Fixture.RequestedPaths.Count(seen => seen == FixtureServer.CallsPingPath);

    [Fact]
    public async Task ExpectNet_AValueWhoseBodyNeverComesIn_FailsWithPendingWhateverItExpectsAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.CallsPath);
        int before = Requests();
        await run.Test.ActAsync("css:#unread");
        for (int attempt = 0; attempt < 200 && Requests() <= before; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(Requests() > before, "the fixture never saw the request of #unread");
        await Task.Delay(500, TestContext.Current.CancellationToken);

        // The count, the method and the status are there: the answer has its head.
        await run.Test.ExpectNetAsync(Glob, path: null, 1, new NetExpect("GET", 200));
        string notJson = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "pong", 1, new NetExpect("GET", 200, "not-json")));
        string pending = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "pong", 1, new NetExpect("GET", 200, "pending")));

        Assert.Contains("net match 1: pong=pending", notJson, StringComparison.Ordinal);
        Assert.Contains("net match 1: pong=pending", pending, StringComparison.Ordinal);
    }
}
