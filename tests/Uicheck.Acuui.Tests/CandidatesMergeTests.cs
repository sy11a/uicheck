using Microsoft.Playwright;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The merge of the overlay of a site over the base, through the read of the layer: the stub environment names a
// config directory of the test, the overlay of the site is the file the test writes there, and the page of the read
// shows a URL that names no screen, so the read runs at an unknown build and every row without builds covers.
public sealed class CandidatesMergeTests
{
    // An overlay over the content of a widget: the row of the id of the base (type-token) carries another prefix,
    // and a row of an id of its own comes beside it.
    private const string Overlay =
        "{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n"
        + "\"widget-content\": { \"rows\": [\n"
        + "{ \"id\": \"type-token\", \"prefix\": \"dashboard-widget--site\" },\n"
        + "{ \"id\": \"lab-token\", \"selector\": \".lab-token\" }\n"
        + "] } }\n}";

    // The environment of a user whose config directory is the folder the test made.
    private sealed class EnvironmentOf(string directory) : IUserEnvironment
    {
        public string ApplicationData => string.Empty;

        public string LocalApplicationData => string.Empty;

        public string? Variable(string name) =>
            string.Equals(name, SitePaths.ConfigDirectoryVariable, StringComparison.Ordinal) ? directory : null;
    }

    [Fact]
    public void Load_AnOverlayOverTheBase_ReplacesARowInItsPlaceAndAppendsARowOfANewId()
    {
        string directory = Directory.CreateTempSubdirectory("uct-merge-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "lab.candidates.json"), Overlay);
            Candidates candidates = new(new EnvironmentOf(directory));
            Assert.True(candidates.ForSite("lab"));
            (IPage page, WatchBag bag) = WatchBag.Make<IPage>();
            _ = bag.Set("Url", "http://lab/first");

            CandidatesTable table = candidates.Load(page);

            CandidateCapability content = table.Capabilities[Candidates.WidgetContent];
            Assert.Equal(
                [Candidates.ContentElement, Candidates.TypeToken, "lab-token"],
                [.. content.Rows.Select(row => row.Id)]);
            Assert.Equal("dashboard-widget--site", content.Rows[1].Value);
            Assert.True(content.Rows[1].IsPrefix);
            Assert.Equal(5, table.Capabilities[Candidates.Grids].Rows.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
