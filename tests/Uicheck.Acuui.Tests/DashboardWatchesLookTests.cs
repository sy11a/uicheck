using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The wait of the watches of a layer for the dashboard a page shows, on a page without a browser, when the watch loses
// the dashboard during the wait while the page stays on the page of the dashboards (the page shows the bare page of the
// dashboards before the watch sees it go there). The page is looked at again at once: a navigation entry that names
// the dashboard put aside names it again, and the wait goes on, checks the document and ends ready; an entry that
// names none answers not identified. When the bound of the layer passed before the second look, the answer is not
// identified with no second look.
public sealed class DashboardWatchesLookTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";
    private const string Away = "http://h:1/Scripts/Screens/Away.html";

    private static readonly Uri _root = new("http://h:1/");
    private static readonly Answer _notIdentified = new(DashboardWatches.NotIdentified, ExitCode.Unavailable);

    // The bound a wait that must answer before the bound of the layer is stopped at: half its 20 s, with room for a
    // loaded machine; and the bound of a wait that runs the bound of the layer, far past it.
    private static readonly TimeSpan _atOnce = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _stop = TimeSpan.FromSeconds(90);

    // The watches of a layer that follow a page which opened dashboard G; on the last read of the fingerprint of the
    // first round the page leaves in place, which puts the dashboard aside, and shows the bare page of the dashboards
    // before the watch sees it: the round does not end ready, and the watch names no dashboard on the page of the
    // dashboards.
    private static (WatchPage Page, DashboardWatches Watches) Lost()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatches watches = new(new OpenTargets(new ManualTime()));
        watches.Listen(page.Page, _root);
        page.NewDocument(Page + "?id=" + G);
        page.OnFingerprint = read =>
        {
            if (read is not 3)
            {
                return;
            }

            page.InPlace(Away);
            page.UrlOnly(Page);
        };
        return (page, watches);
    }

    // The wait of the watches, stopped after the time given.
    private static async Task<Answer?> ReadyAsync(WatchPage page, DashboardWatches watches, TimeSpan bound)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(bound);
        Answer? answer = await watches.ReadyAsync(page.Page, _root, stop.Token);
        return answer;
    }

    // The second look reads the entry, which names the dashboard put aside: the watch takes it up again with its trust,
    // the wait goes on, checks the document (a second read of the entry) and ends ready.
    [Fact]
    public async Task ReadyAsync_AWatchThatLostTheDashboardWhoseEntryNamesIt_NamesItAgainAndIsReadyAsync()
    {
        (WatchPage page, DashboardWatches watches) = Lost();
        page.Entry = Page + "?id=" + G;

        Answer? answer = await ReadyAsync(page, watches, _atOnce);

        Assert.Null(answer);
        Assert.Equal(2, page.Entries);
        Assert.Equal(6, page.Fingerprints);
        DashboardWatch? watch = await watches.FindAsync(page.Page, _root, TestContext.Current.CancellationToken);
        Assert.NotNull(watch);
        Assert.Equal(Guid.ParseExact(G, "D"), watch.Identity?.Guid);
        Assert.True(watch.IsTrusted());
        Assert.False(watch.NeedsCheck(out _));
    }

    // The second look reads an entry that names no dashboard: still unnamed, not identified at once.
    [Fact]
    public async Task ReadyAsync_AWatchThatLostTheDashboardWhoseEntryNamesNone_AnswersNotIdentifiedAsync()
    {
        (WatchPage page, DashboardWatches watches) = Lost();
        page.Entry = Page;

        Answer? answer = await ReadyAsync(page, watches, _atOnce);

        Assert.Equal(_notIdentified, answer);
        Assert.Equal(1, page.Entries);
        Assert.Equal(3, page.Fingerprints);
    }

    // The same with no entry at all.
    [Fact]
    public async Task ReadyAsync_AWatchThatLostTheDashboardWithNoEntry_AnswersNotIdentifiedAsync()
    {
        (WatchPage page, DashboardWatches watches) = Lost();
        page.Entry = null;

        Answer? answer = await ReadyAsync(page, watches, _atOnce);

        Assert.Equal(_notIdentified, answer);
        Assert.Equal(1, page.Entries);
    }

    // The bound of the layer passes while the round that lost the dashboard runs: the last read of its fingerprint never
    // answers and runs out at the bound. The answer is not identified, and the entry is not read for a second look,
    // although it names the dashboard. The test runs the bound of the layer.
    [Fact]
    public async Task ReadyAsync_WhenTheBoundPassesBetweenTheLooks_AnswersNotIdentifiedWithNoSecondLookAsync()
    {
        (WatchPage page, DashboardWatches watches) = Lost();
        page.FingerprintHangs = read => read is 3;
        page.Entry = Page + "?id=" + G;

        Answer? answer = await ReadyAsync(page, watches, _stop);

        Assert.Equal(_notIdentified, answer);
        Assert.Equal(3, page.Fingerprints);
        Assert.Equal(0, page.Entries);
    }
}
