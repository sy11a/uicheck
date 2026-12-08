using Xunit;

namespace Uicheck.Parked.Tests;

// The layer of a parked test is the one ParkedSite makes of the environment of the process: the
// overlay of its site is read out of the config directory the variables of the world name, fresh
// for every step. With lab.candidates.json there, the steps answer by it; without the file, by the
// base again.
[Collection(ParkedSerial.Name)]
public sealed class ParkedCandidatesTests(ParkedAcuuiLab fixture) : IClassFixture<ParkedAcuuiLab>
{
    // The overlay of the lab: the counter row of the base stays, but it holds for no build. The word
    // screen of the fixture tells no build at all, so the row never covers.
    private const string StaleCounterOverlay =
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n"
        + "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \".records-counter\", \"builds\": [\"zzzz\"] } ] }\n}\n}";

    private readonly ParkedWorld _world = fixture.World;

    [Fact]
    public async Task ExpectGet_AnOverlayInTheConfigDirectory_AnswersByItWhileItIsThereAsync()
    {
        string overlay = Path.Combine(_world.ConfigDirectory, "lab.candidates.json");
        await File.WriteAllTextAsync(overlay, StaleCounterOverlay, TestContext.Current.CancellationToken);
        try
        {
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync("WORDS001");

            await run.Test.ExpectGetAsync("3 rows; candidates stale counter", "Details");

            File.Delete(overlay);
            await run.Test.ExpectGetAsync("3 rows", "Details");
        }
        finally
        {
            File.Delete(overlay);
        }
    }
}
