using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// A tree step of a parked test in a frame whose document is reloaded between the check of its region and the check
// after its snapshots: iframe#k of the tick page counts in #tick every 40 ms once #start is clicked, and reloads its
// document (the same URL) 1.5 s later; the reloaded document counts nothing. Without a baseline the step takes
// snapshots of #tick until two are equal, which happens only in the reloaded document: the check after them finds a
// document the checks of the region never saw, and fails the step with frame cross-origin; nothing is written. A frame
// that keeps its document passes that check: the step fails only for its missing baseline, and writes the received
// file.
[Collection(ParkedSerial.Name)]
public sealed class ParkedReplayFrameSealTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private readonly ParkedWorld _world = fixture.World;

    [Fact]
    public async Task Tree_AFrameReloadedBetweenTheRegionAndItsSnapshot_FailsTheStepWithFrameCrossOriginAsync()
    {
        string directory = Directory.CreateTempSubdirectory("uct-seal-").FullName;
        try
        {
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync(FixtureServer.FramesTickPath);
            await run.Test.FrameAsync("#k");
            await run.Test.ExpectGetAsync("p\"ticker\"", "css:#who");
            await run.Test.ActAsync("css:#start");

            string message = await ParkedAssert.FailureAsync(async () =>
                await run.Test.ExpectTreeAsync("css:#tick", "step1", Path.Combine(directory, "Steps.cs")));

            Assert.Equal("frame cross-origin: css:#tick", message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
            await run.Test.ExpectGetAsync("p\"0\"", "css:#tick");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Tree_AFrameThatKeepsItsDocument_FailsOnlyForItsMissingBaselineAsync()
    {
        string directory = Directory.CreateTempSubdirectory("uct-seal-").FullName;
        try
        {
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync(FixtureServer.FramesTickPath);
            await run.Test.FrameAsync("#k");
            await run.Test.ExpectGetAsync("p\"ticker\"", "css:#who");

            string message = await ParkedAssert.FailureAsync(async () =>
                await run.Test.ExpectTreeAsync("css:#tick", "step1", Path.Combine(directory, "Steps.cs")));

            Assert.StartsWith("no baseline: ", message, StringComparison.Ordinal);
            _ = Assert.Single(Directory.EnumerateFiles(directory, "*.received.yml"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
