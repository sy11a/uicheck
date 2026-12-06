using Xunit;

namespace Uicheck.Acuui.Tests;

// The document check of a dashboard watch. A change within the document that lands on the bare page of the dashboards,
// or names another dashboard than the one shown, looks the same as a document the browser restored from its
// back/forward cache, which raises no request: before the
// count is used again, the URL the document was loaded with is checked against the document the watch saw begin. The
// same dashboard passes; another document is taken as it is, untrusted and with the count started over; a URL not read,
// or read before a later navigation, changes nothing and the check stays due. A watch that does not trust its count
// has nothing to check.
public sealed class DashboardWatchCheckTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string GUpper = "6F9619FF-8B86-D011-B42D-00C04FC964FF";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";
    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";
    private const string Away = "http://h:1/Scripts/Screens/Away.html";
    private const string RefreshX = "http://h:1/ui/dashboard/" + G + "/refresh";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Guid _guid2 = Guid.ParseExact(G2, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");
    private static readonly DashboardIdentity _b = new(_guid2, "DB000032", "Second Board");

    // The site map names both dashboards.
    private static readonly Dictionary<Guid, DashboardIdentity> _listed = new() { [_guid] = _a, [_guid2] = _b };

    private static DashboardWatch Make(WatchPage page) =>
        new(page.Page, _root, dashboard => _listed.GetValueOrDefault(dashboard), new ManualTime());

    // A started watch of a page that opened the document and then changed its history in place to the bare page of the
    // dashboards, with a request of X on its way.
    private static (WatchPage Page, DashboardWatch Watch) Dropped(string document)
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();
        page.NewDocument(document);
        _ = page.Fetch(RefreshX);
        page.InPlace(Page);
        return (page, watch);
    }

    [Fact]
    public void NeedsCheck_AfterANewDocument_IsFalse()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();
        page.NewDocument(Page + "?id=" + G);

        Assert.False(watch.NeedsCheck(out long navigations));
        Assert.True(watch.Check(new Uri(Page + "?id=" + G2), navigations));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    [Fact]
    public void NeedsCheck_AfterAChangeInPlaceToTheBarePage_IsTrue()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);

        Assert.True(watch.NeedsCheck(out long navigations));
        Assert.Equal(watch.Navigations, navigations);
    }

    // The page left the page of the dashboards in place and came back: the document is checked too.
    [Fact]
    public void NeedsCheck_AfterLeavingAndComingBackInPlace_IsTrue()
    {
        (WatchPage page, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        Assert.True(watch.Check(new Uri(Page + "?id=" + G), watch.Navigations));

        page.InPlace(Away);
        page.InPlace(Page);

        Assert.True(watch.NeedsCheck(out _));
    }

    [Theory]
    [InlineData(Page + "?id=" + G)]
    [InlineData(Page + "?id=" + GUpper)]
    public void Check_OfTheDocumentTheWatchSawBegin_PassesAndIsDoneWith(string loaded)
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        _ = watch.NeedsCheck(out long navigations);

        bool same = watch.Check(new Uri(loaded), navigations);

        Assert.True(same);
        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(1, watch.Pending().Count);
    }

    // A document of another dashboard the watch did not see begin (one the browser restored with no request): the watch
    // takes its dashboard, does not trust its count, and wakes a waiter on the count of the one before.
    [Fact]
    public void Check_OfAnotherDashboard_TakesItUntrustedAndStartsTheCountOver()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        _ = watch.NeedsCheck(out long navigations);
        Task drained = watch.Pending().Drained;

        bool same = watch.Check(new Uri(Page + "?id=" + G2), navigations);

        Assert.False(same);
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
        Assert.Equal(0, watch.Pending().Count);
        Assert.True(drained.IsCompleted);
        Assert.False(watch.NeedsCheck(out _));
    }

    [Fact]
    public void Check_OfADashboardNoOneLists_TakesItsBareGuid()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        _ = watch.NeedsCheck(out long navigations);
        const string Unlisted = "e0e0e0e0-1111-4222-8333-444455556666";

        bool same = watch.Check(new Uri(Page + "?id=" + Unlisted), navigations);

        Assert.False(same);
        Assert.Equal(new DashboardIdentity(Guid.ParseExact(Unlisted, "D"), Screen: null, Title: null), watch.Identity);
        Assert.False(watch.IsTrusted());
    }

    [Fact]
    public void Check_OfAUrlNotRead_ChangesNothingAndStaysDue()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        _ = watch.NeedsCheck(out long navigations);

        bool same = watch.Check(loaded: null, navigations);

        Assert.False(same);
        Assert.True(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(1, watch.Pending().Count);
    }

    // The URL was read before a navigation the watch saw since: it may name the document before, so nothing changes.
    [Fact]
    public void Check_ReadBeforeALaterNavigation_ChangesNothingAndStaysDue()
    {
        (WatchPage page, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        _ = watch.NeedsCheck(out long navigations);
        page.InPlace(Page);

        bool same = watch.Check(new Uri(Page + "?id=" + G2), navigations);

        Assert.False(same);
        Assert.True(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.Equal(1, watch.Pending().Count);
    }

    // A document loaded at the bare page names no dashboard: the same URL is that document, another one is not.
    [Fact]
    public void Check_OfABareDocument_PassesForTheSameUrl()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page);
        Assert.True(watch.NeedsCheck(out long navigations));

        bool same = watch.Check(new Uri(Page), navigations);

        Assert.True(same);
        Assert.Null(watch.Identity);
        Assert.True(watch.IsTrusted());
        Assert.False(watch.NeedsCheck(out _));
    }

    [Fact]
    public void Check_OfAnotherBareDocument_IsAMismatchThatNamesNothing()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page);
        Assert.True(watch.NeedsCheck(out long navigations));

        bool same = watch.Check(new Uri(Page + "?x=1"), navigations);

        Assert.False(same);
        Assert.Null(watch.Identity);
        Assert.False(watch.IsTrusted());
        Assert.False(watch.NeedsCheck(out _));
    }

    // A watch that took its identity from the page itself does not trust its count: there is nothing to check.
    [Fact]
    public void NeedsCheck_OfAWatchMadeByARecovery_IsFalse()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();

        _ = watch.Recover(_a);
        bool afterRecovery = watch.NeedsCheck(out _);
        page.InPlace(Page);
        bool afterChange = watch.NeedsCheck(out long navigations);

        Assert.False(afterRecovery);
        Assert.False(afterChange);
        Assert.True(watch.Check(new Uri(Page + "?id=" + G2), navigations));
        Assert.Same(_a, watch.Identity);
    }

    // The recovery of the dashboard put aside keeps the trust, so the document it shows is checked.
    [Fact]
    public void NeedsCheck_AfterARecoveryOfTheDashboardPutAside_IsTrue()
    {
        (WatchPage page, DashboardWatch watch) = Dropped(Page + "?id=" + G);
        Assert.True(watch.Check(new Uri(Page + "?id=" + G), watch.Navigations));
        page.InPlace(Away);

        _ = watch.Recover(new DashboardIdentity(_guid, Screen: null, Title: null));

        Assert.True(watch.NeedsCheck(out _));
    }

    // A closed page has nothing to check.
    [Fact]
    public void NeedsCheck_OfAStoppedWatch_IsFalse()
    {
        (WatchPage _, DashboardWatch watch) = Dropped(Page + "?id=" + G);

        watch.Stop();

        Assert.False(watch.NeedsCheck(out long navigations));
        Assert.True(watch.Check(new Uri(Page + "?id=" + G2), navigations));
        Assert.Null(watch.Identity);
    }

    // ---- a change in place that names another dashboard ----

    // A started watch of a page that opened the document of dashboard G.
    private static (WatchPage Page, DashboardWatch Watch) Begun()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        return (page, watch);
    }

    // The page names another dashboard in place: it may be a document of that dashboard the browser restored with no
    // request, so the document is checked before the count is used.
    [Fact]
    public void NeedsCheck_AfterAChangeInPlaceToAnotherDashboard_IsTrue()
    {
        (WatchPage page, DashboardWatch watch) = Begun();

        page.InPlace(Page + "?id=" + G2);

        Assert.True(watch.NeedsCheck(out long navigations));
        Assert.Equal(watch.Navigations, navigations);
        Assert.Same(_b, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    // The document was loaded at the dashboard the watch saw begin: the change in place was the page's own, so the
    // check passes and the other dashboard stays, trusted.
    [Fact]
    public void Check_AfterAChangeInPlaceToAnotherDashboard_OfTheDocumentTheWatchSawBegin_PassesAndKeepsTheOther()
    {
        (WatchPage page, DashboardWatch watch) = Begun();
        page.InPlace(Page + "?id=" + G2);
        _ = watch.NeedsCheck(out long navigations);

        bool same = watch.Check(new Uri(Page + "?id=" + G), navigations);

        Assert.True(same);
        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_b, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    // The document was loaded at the other dashboard: a document the watch did not see begin, taken untrusted.
    [Fact]
    public void Check_AfterAChangeInPlaceToAnotherDashboard_OfADocumentOfThatDashboard_TakesItUntrusted()
    {
        (WatchPage page, DashboardWatch watch) = Begun();
        page.InPlace(Page + "?id=" + G2);
        _ = watch.NeedsCheck(out long navigations);
        long generation = watch.Generation;

        bool same = watch.Check(new Uri(Page + "?id=" + G2), navigations);

        Assert.False(same);
        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
        Assert.NotEqual(generation, watch.Generation);
    }

    // A command read a URL that names another dashboard and gave it to the watch as a navigation: the check is due too.
    [Fact]
    public void NeedsCheck_AfterACommandSawAnotherDashboard_IsTrue()
    {
        (WatchPage _, DashboardWatch watch) = Begun();

        watch.Navigated(Page + "?id=" + G2, watch.Navigations);

        Assert.True(watch.NeedsCheck(out long navigations));
        Assert.Same(_b, watch.Identity);
        Assert.True(watch.Check(new Uri(Page + "?id=" + G), navigations));
        Assert.Same(_b, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    [Fact]
    public void Check_AfterACommandSawAnotherDashboard_OfADocumentOfThatDashboard_TakesItUntrusted()
    {
        (WatchPage _, DashboardWatch watch) = Begun();
        watch.Navigated(Page + "?id=" + G2, watch.Navigations);
        _ = watch.NeedsCheck(out long navigations);

        bool same = watch.Check(new Uri(Page + "?id=" + G2), navigations);

        Assert.False(same);
        Assert.Same(_b, watch.Identity);
        Assert.False(watch.IsTrusted());
    }

    // A change in place back to the dashboard put aside names the dashboard the watch knows: nothing to check.
    [Fact]
    public void NeedsCheck_AfterAChangeInPlaceBackToTheDashboardPutAside_IsFalse()
    {
        (WatchPage page, DashboardWatch watch) = Begun();
        page.InPlace(Away);

        page.InPlace(Page + "?id=" + G);

        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
        Assert.True(watch.IsTrusted());
    }

    // A change in place that keeps the dashboard shown, with another key beside its id: nothing to check.
    [Fact]
    public void NeedsCheck_AfterAChangeInPlaceThatKeepsTheDashboard_IsFalse()
    {
        (WatchPage page, DashboardWatch watch) = Begun();

        page.InPlace(Page + "?id=" + G + "&tab=1");

        Assert.False(watch.NeedsCheck(out _));
        Assert.Same(_a, watch.Identity);
    }

    // ---- the generation and the settled look of a wait ----

    // A watch whose query dropped in place and whose document check passed, with nothing on its way.
    private static (WatchPage Page, DashboardWatch Watch) Checked()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();
        page.NewDocument(Page + "?id=" + G);
        page.InPlace(Page);
        Assert.True(watch.NeedsCheck(out long navigations));
        Assert.True(watch.Check(new Uri(Page + "?id=" + G), navigations));
        return (page, watch);
    }

    [Fact]
    public void Settled_OfACheckedTrustedWatchWithNothingOnItsWay_IsTrue()
    {
        (WatchPage _, DashboardWatch watch) = Checked();

        Assert.True(watch.Settled(watch.Generation));
    }

    // A change in place since the wait read the generation: not settled, and the document is checked again.
    [Fact]
    public void Settled_AfterAnotherChangeInPlace_IsFalseAndTheCheckIsDue()
    {
        (WatchPage page, DashboardWatch watch) = Checked();
        long generation = watch.Generation;

        page.InPlace(Page);

        Assert.False(watch.Settled(generation));
        Assert.True(watch.NeedsCheck(out _));
        Assert.NotEqual(generation, watch.Generation);
    }

    // A recovery since the wait read the generation: not settled for that wait, even once the check passed.
    [Fact]
    public void Settled_AfterARecovery_IsFalseForTheGenerationBefore()
    {
        (WatchPage page, DashboardWatch watch) = Checked();
        page.InPlace("http://h:1/Scripts/Screens/Away.html");
        long generation = watch.Generation;

        _ = watch.Recover(new DashboardIdentity(_guid, Screen: null, Title: null));
        Assert.True(watch.NeedsCheck(out long navigations));
        Assert.True(watch.Check(new Uri(Page + "?id=" + G), navigations));

        Assert.False(watch.Settled(generation));
        Assert.True(watch.Settled(watch.Generation));
    }

    [Fact]
    public void Settled_AfterACheckThatFoundAnotherDocument_IsFalse()
    {
        (WatchPage page, DashboardWatch watch) = Checked();
        page.InPlace(Page);
        Assert.True(watch.NeedsCheck(out long navigations));
        long generation = watch.Generation;

        Assert.False(watch.Check(new Uri(Page + "?id=" + G2), navigations));

        Assert.False(watch.Settled(generation));
        Assert.NotEqual(generation, watch.Generation);
    }

    [Fact]
    public void Settled_AfterAForgetting_IsFalse()
    {
        (WatchPage page, DashboardWatch watch) = Checked();
        page.InPlace("http://h:1/Scripts/Screens/Away.html");
        DashboardIdentity? given = watch.Recover(new DashboardIdentity(_guid, Screen: null, Title: null));
        Assert.NotNull(given);
        long generation = watch.Generation;

        watch.Forget(given);

        Assert.False(watch.Settled(generation));
        Assert.NotEqual(generation, watch.Generation);
    }

    [Fact]
    public void Settled_AfterTheStop_IsFalse()
    {
        (WatchPage _, DashboardWatch watch) = Checked();
        long generation = watch.Generation;

        watch.Stop();

        Assert.False(watch.Settled(generation));
        Assert.False(watch.Settled(watch.Generation));
    }

    // A request of the dashboard on its way changes no generation, but the watch is not settled while it is.
    [Fact]
    public void Settled_WithARequestOnItsWay_IsFalse()
    {
        (WatchPage page, DashboardWatch watch) = Checked();
        long generation = watch.Generation;

        _ = page.Fetch(RefreshX);

        Assert.Equal(generation, watch.Generation);
        Assert.False(watch.Settled(generation));
    }

    [Fact]
    public void Settled_OfAWatchThatDoesNotTrustItsCount_IsFalse()
    {
        WatchPage page = WatchPage.Make();
        DashboardWatch watch = Make(page);
        watch.Start();
        _ = watch.Recover(_a);

        Assert.False(watch.Settled(watch.Generation));
    }
}
