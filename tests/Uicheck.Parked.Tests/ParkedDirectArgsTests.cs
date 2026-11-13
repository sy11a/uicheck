using Xunit;

namespace Uicheck.Parked.Tests;

// The get helper of a parked test takes the direct answer of the layer for the address alone; a second
// argument fails the step with the usage line of the get command of the host, and nothing is read (#34).
// The word screen of the fixture shows the word Details once next to the grid of that view: the core
// would find it, so a failure proves the address is not read another way.
[Collection(ParkedSerial.Name)]
public sealed class ParkedDirectArgsTests(ParkedAcuuiLab fixture) : IClassFixture<ParkedAcuuiLab>
{
    private const string OneArgument = "get takes one argument for this address";

    private readonly ParkedWorld _world = fixture.World;

    [Fact]
    public async Task ExpectGet_AGridViewAlone_IsTheRowCountAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("WORDS001");

        await run.Test.ExpectGetStepAsync("3 rows", "Details");
    }

    [Theory]
    [InlineData("text")]
    [InlineData("Details")]
    [InlineData("text", "more")]
    public async Task ExpectGet_AGridViewWithMoreArguments_FailsWithTheUsageLineAndRequestsNoMoreThanTheLayerAsync(params string[] more)
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("WORDS001");
        int before = _world.Lab.Fixture.RequestedPaths.Count;
        await run.Test.ExpectGetStepAsync("3 rows", "Details");
        string[] alone = [.. _world.Lab.Fixture.RequestedPaths.Skip(before)];
        int requests = _world.Lab.Fixture.RequestedPaths.Count;

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectGetStepAsync("p\"Details\"", ["Details", .. more]));

        Assert.Equal(OneArgument, message);

        // The page has no build marker, so the layer keeps no wrapper and asks for it on every get: the
        // refused step asks the fixture for what the get of the address alone asks for, and nothing more.
        Assert.Equal("/ui/wrappers/WORDS001", Assert.Single(alone));
        Assert.Equal(alone, _world.Lab.Fixture.RequestedPaths.Skip(requests), StringComparer.Ordinal);
    }

    [Fact]
    public async Task ExpectGet_AGridViewAloneAfterTheRefusal_IsStillTheRowCountAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("WORDS001");
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync("3 rows", "Details", "text"));

        await run.Test.ExpectGetStepAsync("3 rows", "Details");
    }
}
