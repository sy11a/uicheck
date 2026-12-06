using Microsoft.Playwright;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The wait for a dashboard on a page without a browser: the dashboard is built at once and its text holds still, so only
// the watch decides. A trusted dashboard with nothing on its way is ready; after its query dropped in place the document
// is checked first. A document the navigation entry names that is not the one the watch saw begin, found before the
// round or in the middle of its quiet reads, is never ready; so is a change in place to another dashboard whose entry
// names that one. A document with no entry the layer takes answers not checked at once. A page on the page of the
// dashboards whose watch names no dashboard answers not identified at once; a closed page fails the command as a closed
// screen does.
public sealed class DashboardReadyRoundTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Guid _guid2 = Guid.ParseExact(G2, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");
    private static readonly DashboardIdentity _b = new(_guid2, "DB000032", "Second Board");

    // The site map names both dashboards.
    private static readonly Dictionary<Guid, DashboardIdentity> _listed = new() { [_guid] = _a, [_guid2] = _b };

    // The longest a wait that must end ready may take here: a few quiet reads 150 ms apart.
    private static readonly TimeSpan _readyBound = TimeSpan.FromSeconds(10);

    // The time a wait that must never end ready is watched before it is stopped: several rounds.
    private static readonly TimeSpan _watched = TimeSpan.FromMilliseconds(1500);

    // A started watch of the page.
    private static DashboardWatch Watch(WatchPage page)
    {
        DashboardWatch watch = new(page.Page, _root, dashboard => _listed.GetValueOrDefault(dashboard), new ManualTime());
        watch.Start();
        return watch;
    }

    // The wait, stopped after the given time.
    private static async Task<Answer?> ReadyWithinAsync(WatchPage page, DashboardWatch watch, TimeSpan bound)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(bound);
        Answer? answer = await DashboardPage.ReadyAsync(page.Page, watch, _root, stop.Token);
        return answer;
    }

    [Fact]
    public async Task ReadyAsync_ATrustedDashboardWithNothingOnItsWay_IsReadyAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);

        Answer? answer = await ReadyWithinAsync(page, watch, _readyBound);

        Assert.Null(answer);
        Assert.Equal(3, page.Fingerprints);
        Assert.Equal(0, page.Entries);
    }

    // The query dropped in place: the navigation entry names the document the watch saw begin, so the check passes and
    // the dashboard is ready.
    [Fact]
    public async Task ReadyAsync_AfterTheQueryDroppedInPlace_ChecksTheDocumentAndIsReadyAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        page.Entry = Page + "?id=" + G;

        Answer? answer = await ReadyWithinAsync(page, watch, _readyBound);

        Assert.Null(answer);
        Assert.True(page.Entries >= 1);
        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    // The bare page shows a document of another dashboard the watch did not see begin (one the browser restored with no
    // request): the watch takes it untrusted, and the wait never ends ready.
    [Fact]
    public async Task ReadyAsync_AtTheBarePageWhoseEntryNamesAnotherDashboard_IsNeverReadyAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        page.Entry = Page + "?id=" + G2;

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await ReadyWithinAsync(page, watch, _watched));

        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
    }

    // A document with no navigation entry cannot pass the check: the wait answers at once that the document was not
    // checked, and the check stays due.
    [Fact]
    public async Task ReadyAsync_AtTheBarePageWithNoEntry_AnswersNotCheckedAtOnceAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        page.Entry = null;

        Answer? answer = await ReadyWithinAsync(page, watch, _readyBound);

        Assert.Equal(DashboardPage.NotChecked(_a), answer);
        Assert.True(watch.NeedsCheck(out _));
        Assert.Equal(1, page.Entries);
    }

    // A settled, trusted dashboard; in the middle of the quiet reads the page lands on the bare page of the dashboards in
    // place, showing a document of another dashboard: that round does not end ready, and the next one finds the other
    // document.
    [Fact]
    public async Task ReadyAsync_ADocumentRestoredInPlaceDuringTheQuietReads_IsNeverReadyAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.Entry = Page + "?id=" + G2;
        page.OnFingerprint = read =>
        {
            if (read is not 2)
            {
                return;
            }

            page.InPlace(Page);
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await ReadyWithinAsync(page, watch, _watched));

        Assert.True(page.Fingerprints >= 3);
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
    }

    // The same change in the middle of the quiet reads, with an entry that names the dashboard the watch saw begin: the
    // round starts over, the check passes, and the dashboard is ready.
    [Fact]
    public async Task ReadyAsync_TheSameDocumentInPlaceDuringTheQuietReads_IsReadyAfterTheCheckAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.Entry = Page + "?id=" + G;
        page.OnFingerprint = read =>
        {
            if (read is not 2)
            {
                return;
            }

            page.InPlace(Page);
        };

        Answer? answer = await ReadyWithinAsync(page, watch, _readyBound);

        Assert.Null(answer);
        Assert.Equal(6, page.Fingerprints);
        Assert.Equal(1, page.Entries);
    }

    // A settled, trusted dashboard; in the middle of the quiet reads the page names another dashboard in place, while the
    // navigation entry still names the document the watch saw begin. The round of that change does not end ready: the
    // document is checked first, after all three reads of that round, and only a fresh round after the check ends ready,
    // with the other dashboard trusted.
    [Fact]
    public async Task ReadyAsync_AnotherDashboardInPlaceDuringTheQuietReads_IsReadyOnlyAfterTheCheckAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.Entry = Page + "?id=" + G;
        int fingerprintsAtCheck = -1;
        page.OnFingerprint = read =>
        {
            if (read is not 2)
            {
                return;
            }

            page.InPlace(Page + "?id=" + G2);
        };
        page.OnEntry = _ =>
        {
            fingerprintsAtCheck = page.Fingerprints;
            return null;
        };

        Answer? answer = await ReadyWithinAsync(page, watch, _readyBound);

        Assert.Null(answer);
        Assert.Equal(1, page.Entries);
        Assert.Equal(3, fingerprintsAtCheck);
        Assert.Equal(6, page.Fingerprints);
        Assert.Same(_b, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.False(watch.NeedsCheck(out _));
    }

    // The same change in place to another dashboard, whose navigation entry names that dashboard: a document the watch
    // did not see begin. The watch takes it untrusted, and the wait never ends ready.
    [Fact]
    public async Task ReadyAsync_AnotherDashboardInPlaceWhoseEntryNamesIt_IsNeverReadyAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.Entry = Page + "?id=" + G2;
        page.OnFingerprint = read =>
        {
            if (read is not 2)
            {
                return;
            }

            page.InPlace(Page + "?id=" + G2);
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await ReadyWithinAsync(page, watch, _watched));

        Assert.True(page.Entries >= 1);
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
    }

    // The watch found another document at the bare page that names no dashboard: it names none, and the wait answers
    // not identified at once, well within a bound far below the 20 s of the layer.
    [Fact]
    public async Task ReadyAsync_AWatchThatLostItsDashboard_AnswersNotIdentifiedAtOnceAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page);
        page.InPlace(Page);
        _ = watch.NeedsCheck(out long navigations);
        Assert.False(watch.Check(new Uri(Page + "?x=1"), navigations));

        Answer? answer = await ReadyWithinAsync(page, watch, _watched);

        Assert.Equal(new Answer(DashboardWatches.NotIdentified, ExitCode.Unavailable), answer);
        Assert.Equal(0, page.Fingerprints);
    }

    // The page left the page of the dashboards in place: nothing to wait for.
    [Fact]
    public async Task ReadyAsync_APageThatLeftThePageOfTheDashboards_HasNothingToWaitForAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.InPlace("http://h:1/Scripts/Screens/Away.html");

        Answer? answer = await ReadyWithinAsync(page, watch, _watched);

        Assert.Null(answer);
        Assert.Equal(0, page.Fingerprints);
    }

    [Fact]
    public async Task ReadyAsync_OfAClosedPage_FailsTheCommandAsync()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.Close();

        _ = await Assert.ThrowsAsync<PlaywrightException>(async () => await ReadyWithinAsync(page, watch, _readyBound));

        Assert.True(watch.Stopped);
    }
}
