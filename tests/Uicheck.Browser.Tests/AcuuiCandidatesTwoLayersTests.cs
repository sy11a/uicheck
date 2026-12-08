using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Two layers of one process, one per site of its lab, on two sites of one origin that share ONE config directory of a
// user: the file of the overlay of each site lies beside the file of the other, lab.candidates.json and
// alt.candidates.json. Each layer answers by the overlay file of its own site alone, and a change of one site's
// overlay between reads does not change the answer of the other site's layer. The grid Transactions of TS301000 has
// 10 data rows, so the base answers "10 rows"; an overlay that takes the data row of place 0 alone answers 1 row, and
// one that pins the counter row to a build of no screen answers with the note of a stale counter.
[Collection(nameof(CandidatesAlone))]
public sealed class AcuuiCandidatesTwoLayersTests(CandidatesLab fixture, AltCandidatesLab other)
    : IClassFixture<CandidatesLab>, IClassFixture<AltCandidatesLab>
{
    // The data row of the overlay that takes the first row of the grid alone: it pins the row of place 0 by the
    // attribute the page carries a value on, and keeps the attribute of the place without one, as the row of the table
    // must (the read writes the place of the row into it).
    private const string FirstRowOnly =
        "\"grids\": { \"rows\": [ { \"id\": \"data-row\", \"selector\": \"tr[data-index='0'][data-index]\" } ] }";

    // A build of a screen is hexadecimal, so no build starts with this.
    private const string NoBuild = "\"builds\": [\"zzzz\"]";

    // The overlay of the site alt: the counter row of the base stays, but it holds for no build.
    private const string StaleCounter =
        "\"counter\": { \"rows\": [ { \"id\": \"records-counter\", \"selector\": \".records-counter\", " + NoBuild + " } ] }";

    // Opens the screen of a lab with no overlay of its site.
    private static async Task<HostReply> OpenAsync(CandidatesLab lab, string session)
    {
        lab.Remove();
        HostReply open = await lab.Lab.AskAsync(session, "open", "TS301000");
        Assert.Equal(0, open.Code);
        return open;
    }

    [Fact]
    public async Task TwoLayers_TwoSitesOfOneOriginInOneConfigDirectory_EachAnswersByItsOwnOverlayAsync()
    {
        // The real case: one user, one config directory, two sites of it on the same origin.
        other.ShareConfigDirectoryOf(fixture);
        const string labSession = "cand-two-lab";
        const string altSession = "cand-two-alt";
        _ = await OpenAsync(fixture, labSession);
        _ = await OpenAsync(other, altSession);
        try
        {
            HostReply plainLab = await fixture.Lab.AskAsync(labSession, "get", "Transactions");
            HostReply plainAlt = await other.Lab.AskAsync(altSession, "get", "Transactions");

            fixture.Write(FirstRowOnly);
            other.Write(StaleCounter);
            HostReply byOverlayLab = await fixture.Lab.AskAsync(labSession, "get", "Transactions");
            HostReply byOverlayAlt = await other.Lab.AskAsync(altSession, "get", "Transactions");

            // A change of the overlay of the lab between two reads leaves the answer of the site alt as it is.
            fixture.Remove();
            HostReply changedLab = await fixture.Lab.AskAsync(labSession, "get", "Transactions");
            HostReply keptAlt = await other.Lab.AskAsync(altSession, "get", "Transactions");

            Assert.Equal("10 rows", plainLab.Line);
            Assert.Equal("10 rows", plainAlt.Line);
            Assert.StartsWith("1 rows", byOverlayLab.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("stale", byOverlayLab.Line, StringComparison.Ordinal);
            Assert.Equal("10 rows; candidates stale counter", byOverlayAlt.Line);
            Assert.Equal("10 rows", changedLab.Line);
            Assert.Equal("10 rows; candidates stale counter", keptAlt.Line);
        }
        finally
        {
            fixture.Remove();
            other.Remove();
        }
    }
}
