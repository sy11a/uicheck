using Uicheck.Core.Output;
using Uicheck.Fixture;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Site.Tests;

// The net helper of a parked test on a value longer than an answer shows (the net lab of the fixture: #long fetches
// /__long, whose string and number are 100 characters long): the answer cuts such a value, so the value shows its
// start only. The helper fails the step with the word cut whatever value it expects, the exact cut token too, and
// the whole value too.
[Collection(ParkedSerial.Name)]
public sealed class ParkedNetValueCutTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Glob = "*__long*";

    private const string Long = "/__long";

    private readonly ParkedWorld _world = fixture.World;

    private int Requests() => _world.Lab.Fixture.RequestedPaths.Count(seen => seen == Long);

    [Fact]
    public async Task ExpectNet_AStringOrANumberTheAnswerCuts_FailsWithCutWhateverItExpectsAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync("/__netpage");
        int before = Requests();
        await run.Test.ActAsync("css:#long");
        for (int attempt = 0; attempt < 200 && Requests() <= before; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(Requests() > before, "the fixture never saw the request of #long");
        await Task.Delay(500, TestContext.Current.CancellationToken);

        // The quote cuts the string and the number is cut to 79 digits and the mark of the cut.
        string cutText = PageText.Quote(FixtureServer.LongText);
        string cutNumber = FixtureServer.LongNumber[..79] + "…";
        Assert.True(PageText.IsCut(cutText), cutText);

        // The count, the method and the status are there: the answer is whole but for the value.
        await run.Test.ExpectNetAsync(Glob, path: null, 1, new NetExpect("GET", 200));
        string text = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "text", 1, new NetExpect("GET", 200, cutText)));
        string wholeText = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "text", 1, new NetExpect("GET", 200, PageText.Quote(FixtureServer.LongText, 200))));
        string number = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "big", 1, new NetExpect("GET", 200, cutNumber)));
        string wholeNumber = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetAsync(Glob, "big", 1, new NetExpect("GET", 200, FixtureServer.LongNumber)));

        Assert.Contains("net match 1: text cut", text, StringComparison.Ordinal);
        Assert.Contains("net match 1: text cut", wholeText, StringComparison.Ordinal);
        Assert.Contains("net match 1: big cut", number, StringComparison.Ordinal);
        Assert.Contains("net match 1: big cut", wholeNumber, StringComparison.Ordinal);
    }
}
