using Xunit;

namespace Uicheck.Acuui.Tests;

// A dashboard watch on a page whose history changes within its document. A change that leaves the page of the
// dashboards puts the identity aside and the watch goes on counting the requests of that dashboard; a change back to
// the bare page of the dashboards takes it up again with its count and its trust. A recovery of the dashboard put aside
// keeps them too; a recovery of another dashboard, a change in place to another dashboard or a new document starts the
// count over. A watch started on a page that closed before stops at once.
public sealed class DashboardWatchHistoryTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";
    private const string Away = "http://h:1/Scripts/Screens/Away.html";
    private const string Screen = "http://h:1/Main?ScreenId=SO301000";
    private const string RefreshX = "http://h:1/ui/dashboard/" + G + "/refresh";
    private const string RefreshY = "http://h:1/ui/dashboard/" + G2 + "/refresh";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Guid _guid2 = Guid.ParseExact(G2, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");
    private static readonly DashboardIdentity _b = new(_guid2, "DB000032", "Second Board");

    // The site map names both dashboards.
    private static readonly Dictionary<Guid, DashboardIdentity> _listed = new() { [_guid] = _a, [_guid2] = _b };

    // A watch of the page, not started.
    private static DashboardWatch Make(WatchPage page) =>
        new(page.Page, _root, dashboard => _listed.GetValueOrDefault(dashboard), new ManualTime());

    // A started watch of the page.
    private static DashboardWatch Watch(WatchPage page)
    {
        DashboardWatch watch = Make(page);
        watch.Start();
        return watch;
    }

    // The open of dashboard X, its query dropped in place, a request of X on its way, and a change in place off the page
    // of the dashboards.
    private static (WatchPage Page, DashboardWatch Watch) LeftX()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        _ = page.Fetch(RefreshX);
        page.InPlace(Away);
        return (page, watch);
    }

    [Fact]
    public void InPlace_OffThePageOfTheDashboards_PutsTheIdentityAsideAndGoesOnCounting()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();

        _ = page.Fetch(RefreshX);

        Assert.Null(watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(2, watch.Pending().Count);
    }

    [Fact]
    public void InPlace_BackToTheBarePage_TakesUpTheIdentityWithItsCountAndTrust()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();
        _ = page.Fetch(RefreshX);

        page.InPlace(Page);

        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(2, watch.Pending().Count);
    }

    // The page reached without an open names X again (its navigation entry): the recovery takes up the identity put
    // aside, the one the open gave, with its trust and its count.
    [Fact]
    public void Recover_OfTheDashboardPutAside_KeepsItsIdentityTrustAndCount()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();
        _ = page.Fetch(RefreshX);

        DashboardIdentity? given = watch.Recover(new DashboardIdentity(_guid, Screen: null, Title: null));

        Assert.Same(_a, given);
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(2, watch.Pending().Count);
    }

    [Fact]
    public void InPlace_ToAnotherDashboardWhileAway_SwitchesTheIdentityAndStartsTheCountOver()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();

        page.InPlace(Page + "?id=" + G2);
        _ = page.Fetch(RefreshX);
        _ = page.Fetch(RefreshY);

        Assert.Same(_b, watch.Identity);
        Assert.Equal(1, watch.Pending().Count);
    }

    [Fact]
    public void NewDocument_OfAnotherDashboardWhileAway_TakesItTrustedAndDropsTheOneAside()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();

        page.NewDocument(Page + "?id=" + G2);
        _ = page.Fetch(RefreshX);
        page.InPlace(Away);
        page.InPlace(Page);

        Assert.Same(_b, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(0, watch.Pending().Count);
    }

    // A new document off the page of the dashboards drops the identity put aside: a change in place back to the bare
    // page of the dashboards names no dashboard then.
    [Fact]
    public void NewDocument_OffThePageWhileAway_LeavesNothingToTakeUp()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();

        page.NewDocument(Screen);
        page.InPlace(Page);
        _ = page.Fetch(RefreshX);

        Assert.Null(watch.Identity);
        Assert.Equal(0, watch.Pending().Count);
    }

    [Fact]
    public void Recover_OfAnotherDashboardWhileAway_IsUntrustedWithTheCountStartedOver()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();
        _ = page.Fetch(RefreshX);

        DashboardIdentity? given = watch.Recover(_b);
        _ = page.Fetch(RefreshX);
        page.InPlace(Page);

        Assert.Same(_b, given);
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
        Assert.Equal(0, watch.Pending().Count);
    }

    // The recovery took up the identity put aside and the page then turned out to have moved on: the forgetting puts it
    // aside again with its count and its trust, and a change in place back to the bare page takes it up once more.
    [Fact]
    public void Forget_OfAnIdentityTakenUp_PutsItAsideAgainWithItsCountAndTrust()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();
        DashboardIdentity? given = watch.Recover(new DashboardIdentity(_guid, Screen: null, Title: null));
        Assert.NotNull(given);

        watch.Forget(given);
        _ = page.Fetch(RefreshX);
        DashboardIdentity? aside = watch.Identity;
        int counted = watch.Pending().Count;
        page.InPlace(Page);

        Assert.Null(aside);
        Assert.Equal(2, counted);
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(2, watch.Pending().Count);
    }

    // A recovery of another dashboard than the one put aside, forgotten: nothing is put aside and the count is gone.
    [Fact]
    public void Forget_OfAnIdentityARecoveryGave_ClearsItAndItsCount()
    {
        (WatchPage page, DashboardWatch watch) = LeftX();
        DashboardIdentity? given = watch.Recover(_b);
        Assert.NotNull(given);
        _ = page.Fetch(RefreshY);

        watch.Forget(given);
        _ = page.Fetch(RefreshY);
        page.InPlace(Page);

        Assert.Null(watch.Identity);
        Assert.Equal(0, watch.Pending().Count);
    }

    // A recovery on a watch that names a dashboard gives nothing and changes nothing.
    [Fact]
    public void Recover_WhenTheWatchNamesADashboard_GivesNothing()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Watch(page);
        page.NewDocument(Page + "?id=" + G);

        DashboardIdentity? given = watch.Recover(_b);

        Assert.Null(given);
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    // A closed page raises its close no more: the watch stops at once and keeps none of its handlers.
    [Fact]
    public void Start_OnAClosedPage_StopsTheWatchAtOnce()
    {
        WatchPage page = WatchPage.Make(closed: true);
        DashboardWatch watch = Make(page);

        watch.Start();

        Assert.True(watch.Stopped);
        Assert.Equal(0, page.AllHandlers());
    }

    [Fact]
    public void Start_OnAnOpenPage_Listens()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);

        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        _ = page.Fetch(RefreshX);

        Assert.False(watch.Stopped);
        Assert.Equal(6, page.AllHandlers());
        Assert.Same(_a, watch.Identity);
        Assert.Equal(1, watch.Pending().Count);
    }
}
