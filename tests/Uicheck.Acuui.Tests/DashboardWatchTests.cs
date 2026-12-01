using Xunit;

namespace Uicheck.Acuui.Tests;

// The two pure rules of the watch of a dashboard page. The identity after a navigation of the main frame: a URL of a
// dashboard of the site names it, the bare page of the dashboards (the page dropped its query in place) keeps the
// identity, any other URL clears it. The requests of a dashboard: on the origin of the site, below its root,
// ui/dashboards/<GUID> at the end of the path or followed by a slash, or ui/dashboard/<GUID>/ followed by more; the
// prefix and the GUID compared ignoring case, the GUID the whole segment.
public sealed class DashboardWatchTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string GUpper = "6F9619FF-8B86-D011-B42D-00C04FC964FF";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";

    // A GUID that differs from G in its last character only.
    private const string Near = "6f9619ff-8b86-d011-b42d-00c04fc964fe";

    private const string Page = "http://h:1/Scripts/Screens/Dashboard.html";
    private const string VirtualPage = "http://h:1/AcuDemo/Scripts/Screens/Dashboard.html";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly Guid _guid2 = Guid.ParseExact(G2, "D");
    private static readonly Uri _root = new("http://h:1/");
    private static readonly Uri _virtual = new("http://h:1/AcuDemo/");

    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");
    private static readonly DashboardIdentity _b = new(_guid2, "DB000032", "Second Board");

    private static Uri? Url(string? text) => text is null ? null : new Uri(text);

    // ---- the identity ----

    [Fact]
    public void Next_FromNoneToADashboardUrl_IsTheKnownIdentityOfItsGuid()
        => Assert.Same(_a, DashboardWatch.Next(current: null, Url(Page + "?id=" + G), _root, _a));

    [Fact]
    public void Next_ToADashboardUrlNoOneKnows_IsTheBareGuid()
        => Assert.Equal(new DashboardIdentity(_guid, Screen: null, Title: null), DashboardWatch.Next(current: null, Url(Page + "?id=" + G), _root, known: null));

    // The identity the open or the site map gives is taken only for its own GUID.
    [Fact]
    public void Next_WithAKnownIdentityOfAnotherGuid_IgnoresIt()
        => Assert.Equal(new DashboardIdentity(_guid, Screen: null, Title: null), DashboardWatch.Next(current: null, Url(Page + "?id=" + G), _root, _b));

    // The page drops its query in place: the bare page of the dashboards keeps the identity, in any case of its path.
    [Theory]
    [InlineData(Page)]
    [InlineData(Page + "?")]
    [InlineData("http://h:1/scripts/screens/DASHBOARD.html")]
    public void Next_TheBarePageOfTheDashboards_KeepsTheIdentity(string address)
        => Assert.Same(_a, DashboardWatch.Next(_a, Url(address), _root, known: null));

    // The same dashboard again, its GUID in another case or with other keys: the identity it has stays.
    [Theory]
    [InlineData(Page + "?id=" + G)]
    [InlineData(Page + "?id=" + GUpper)]
    [InlineData(Page + "?ID=" + G)]
    [InlineData(Page + "?x=1&id=" + GUpper)]
    public void Next_TheSameDashboardAgain_KeepsTheIdentity(string address)
        => Assert.Same(_a, DashboardWatch.Next(_a, Url(address), _root, new DashboardIdentity(_guid, "OTHER001", "Other")));

    [Fact]
    public void Next_AnotherDashboard_SwitchesTheIdentity()
        => Assert.Same(_b, DashboardWatch.Next(_a, Url(Page + "?id=" + G2), _root, _b));

    [Fact]
    public void Next_AnotherDashboardNoOneKnows_SwitchesToItsBareGuid()
        => Assert.Equal(new DashboardIdentity(_guid2, Screen: null, Title: null), DashboardWatch.Next(_a, Url(Page + "?id=" + G2), _root, known: null));

    // Another path, another origin, a page of the dashboards that names no one dashboard, no URL: cleared.
    [Theory]
    [InlineData("http://h:1/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/Main?ScreenId=SO301000")]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.htm")]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html/")]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html")]
    [InlineData("http://other:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("https://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://u@h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData(Page + "?x=1")]
    [InlineData(Page + "?id=")]
    [InlineData(Page + "?id=not-a-guid")]
    [InlineData(Page + "?id={" + G + "}")]
    [InlineData(Page + "?id=" + G + "&id=" + G)]
    [InlineData(Page + "?id=" + G + "&id=" + G2)]
    [InlineData("about:blank")]
    [InlineData(null)]
    public void Next_AnyOtherUrl_ClearsTheIdentity(string? address)
        => Assert.Null(DashboardWatch.Next(_a, Url(address), _root, _a));

    // A site in a virtual directory: its dashboards are below the directory only.
    [Theory]
    [InlineData(VirtualPage + "?id=" + G, true)]
    [InlineData("http://h:1/acudemo/scripts/screens/dashboard.html?id=" + GUpper, true)]
    [InlineData(Page + "?id=" + G, false)]
    [InlineData("http://h:1/Other/Scripts/Screens/Dashboard.html?id=" + G, false)]
    public void Next_InAVirtualDirectory_NamesOnlyTheDashboardsBelowIt(string address, bool named)
        => Assert.Equal(named ? _a : null, DashboardWatch.Next(current: null, Url(address), _virtual, _a));

    [Theory]
    [InlineData(VirtualPage, true)]
    [InlineData(Page, false)]
    public void Next_InAVirtualDirectory_KeepsTheIdentityOnlyOnItsOwnBarePage(string address, bool kept)
        => Assert.Equal(kept ? _a : null, DashboardWatch.Next(_a, Url(address), _virtual, known: null));

    // A sequence of navigations of the main frame as a page makes them: the open, the drop of the query in place, a
    // link to the same dashboard, a link to a second one and its drop, a form screen, and then the bare page again (a
    // page that shows no dashboard stays unknown: there is nothing to keep).
    [Fact]
    public void Next_OverASequenceOfNavigations_FollowsThePage()
    {
        (string Url, DashboardIdentity? Known)[] steps =
        [
            (Page + "?id=" + G, _a),
            (Page, null),
            (Page + "?id=" + GUpper, _a),
            (Page, null),
            (Page + "?id=" + G2, _b),
            (Page, null),
            ("http://h:1/Scripts/Screens/SO301000.html", null),
            (Page, null),
            (Page + "?id=" + G, null),
        ];

        List<DashboardIdentity?> seen = [];
        DashboardIdentity? current = null;
        foreach ((string address, DashboardIdentity? known) in steps)
        {
            current = DashboardWatch.Next(current, new Uri(address), _root, known);
            seen.Add(current);
        }

        DashboardIdentity?[] expected = [_a, _a, _a, _a, _b, _b, null, null, new DashboardIdentity(_guid, Screen: null, Title: null)];
        Assert.Equal(expected, seen);
    }

    // ---- the requests of a dashboard ----

    [Theory]
    [InlineData("http://h:1/ui/dashboards/" + G)]
    [InlineData("http://h:1/ui/dashboards/" + G + "/")]
    [InlineData("http://h:1/ui/dashboards/" + G + "/structure")]
    [InlineData("http://h:1/ui/dashboards/" + G + "/a/b?x=1")]
    [InlineData("http://h:1/ui/dashboards/" + GUpper)]
    [InlineData("http://h:1/UI/Dashboards/" + GUpper + "/Structure")]
    [InlineData("http://h:1/ui/dashboard/" + G + "/grid")]
    [InlineData("http://h:1/ui/dashboard/" + G + "/")]
    [InlineData("http://h:1/ui/dashboard/" + GUpper + "/grid?w=1")]
    [InlineData("http://h:1/UI/DASHBOARD/" + G + "/grid")]
    [InlineData("http://h:1/ui/dashboards/" + G + "#f")]
    public void IsDashboardRequest_ARequestOfTheDashboard_IsCounted(string address)
        => Assert.True(DashboardWatch.IsDashboardRequest(new Uri(address), _root, _guid));

    // ui/dashboard/<GUID> is always followed by more; ui/dashboards is not ui/dashboard; a look-alike GUID segment, a
    // GUID in another form, another dashboard and other prefixes are not counted.
    [Theory]
    [InlineData("http://h:1/ui/dashboard/" + G)]
    [InlineData("http://h:1/ui/dashboards/" + G + "x")]
    [InlineData("http://h:1/ui/dashboards/" + G + "0/structure")]
    [InlineData("http://h:1/ui/dashboards/" + G + "-1")]
    [InlineData("http://h:1/ui/dashboard/" + G + "x/grid")]
    [InlineData("http://h:1/ui/dashboards/x" + G)]
    [InlineData("http://h:1/ui/dashboards/" + Near)]
    [InlineData("http://h:1/ui/dashboards/" + G2 + "/structure")]
    [InlineData("http://h:1/ui/dashboards/6f9619ff8b86d011b42d00c04fc964ff")]
    [InlineData("http://h:1/ui/dashboards/{" + G + "}")]
    [InlineData("http://h:1/ui/dashboards/(" + G + ")")]
    [InlineData("http://h:1/ui/dashboards/%7B" + G + "%7D")]
    [InlineData("http://h:1/ui/dashboards")]
    [InlineData("http://h:1/ui/dashboards/")]
    [InlineData("http://h:1/ui/dashboards//" + G)]
    [InlineData("http://h:1/ui/dashboardsx/" + G)]
    [InlineData("http://h:1/ui/dashboard-s/" + G)]
    [InlineData("http://h:1/ui/widgets/" + G + "/data")]
    [InlineData("http://h:1/x/ui/dashboards/" + G)]
    [InlineData("http://h:1/ui/wrappers/DB000031")]
    [InlineData("http://h:1/__late-total?id=" + G)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    public void IsDashboardRequest_AnotherPath_IsNotCounted(string address)
        => Assert.False(DashboardWatch.IsDashboardRequest(new Uri(address), _root, _guid));

    [Theory]
    [InlineData("http://h:2/ui/dashboards/" + G)]
    [InlineData("http://other:1/ui/dashboards/" + G)]
    [InlineData("https://h:1/ui/dashboards/" + G)]
    [InlineData("ws://h:1/ui/dashboards/" + G)]
    [InlineData("file:///ui/dashboards/" + G)]
    public void IsDashboardRequest_OnAnotherOrigin_IsNotCounted(string address)
        => Assert.False(DashboardWatch.IsDashboardRequest(new Uri(address), _root, _guid));

    [Fact]
    public void IsDashboardRequest_ARelativeUrl_IsNotCounted()
        => Assert.False(DashboardWatch.IsDashboardRequest(new Uri("/ui/dashboards/" + G, UriKind.Relative), _root, _guid));

    // A site in a virtual directory counts the requests below its root only; the root is compared ignoring case.
    [Theory]
    [InlineData("http://h:1/AcuDemo/ui/dashboards/" + G + "/structure", true)]
    [InlineData("http://h:1/AcuDemo/ui/dashboard/" + G + "/grid", true)]
    [InlineData("http://h:1/acudemo/UI/dashboards/" + GUpper, true)]
    [InlineData("http://h:1/ui/dashboards/" + G + "/structure", false)]
    [InlineData("http://h:1/ui/dashboard/" + G + "/grid", false)]
    [InlineData("http://h:1/Other/ui/dashboards/" + G, false)]
    [InlineData("http://h:1/AcuDemo/x/ui/dashboards/" + G, false)]
    [InlineData("http://h:1/AcuDemoX/ui/dashboards/" + G, false)]
    public void IsDashboardRequest_InAVirtualDirectory_CountsOnlyBelowTheRoot(string address, bool counted)
        => Assert.Equal(counted, DashboardWatch.IsDashboardRequest(new Uri(address), _virtual, _guid));

    // The base URL of a site may name a page below its root: the root of the application decides.
    [Theory]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:1/AcuDemo")]
    public void IsDashboardRequest_ABaseUrlBelowTheRoot_CountsBelowTheRoot(string site)
        => Assert.True(DashboardWatch.IsDashboardRequest(new Uri("http://h:1/AcuDemo/ui/dashboard/" + G + "/grid"), new Uri(site), _guid));
}
