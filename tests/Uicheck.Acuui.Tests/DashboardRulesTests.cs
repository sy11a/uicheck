using Xunit;

namespace Uicheck.Acuui.Tests;

// The rules of the URLs of the dashboards of one site, worked out once from its base URL: the origin is the scheme, the
// host (in the form the site has it, or its ASCII form) and the port; the page and the request prefixes are below the
// root of the application; no rule throws for an absolute URL.
public sealed class DashboardRulesTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";

    private static readonly Guid _guid = Guid.ParseExact(G, "D");
    private static readonly DashboardRules _root = new(new Uri("http://h:1/"));
    private static readonly DashboardRules _virtual = new(new Uri("http://h:1/AcuDemo/Main?ScreenId=SO301000"));
    private static readonly DashboardIdentity _a = new(_guid, "DB000031", "Customer View");

    [Theory]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html", true)]
    [InlineData("http://H:1/scripts/screens/DASHBOARD.html?id=x", true)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html", false)]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html", false)]
    [InlineData("https://h:1/Scripts/Screens/Dashboard.html", false)]
    [InlineData("http://u@h:1/Scripts/Screens/Dashboard.html", false)]
    [InlineData("ftp://h:1/Scripts/Screens/Dashboard.html", false)]
    [InlineData("about:blank", false)]
    public void IsPage_AtTheRoot_IsThePageOnTheOriginOnly(string address, bool page)
        => Assert.Equal(page, _root.IsPage(new Uri(address)));

    [Theory]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html", true)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html", false)]
    public void IsPage_InAVirtualDirectory_IsThePageBelowIt(string address, bool page)
        => Assert.Equal(page, _virtual.IsPage(new Uri(address)));

    [Theory]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html", true)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?", true)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G, false)]
    [InlineData("http://h:1/Scripts/Screens/SO301000.html", false)]
    public void IsBarePage_IsThePageWithoutAQuery(string address, bool bare)
        => Assert.Equal(bare, _root.IsBarePage(new Uri(address)));

    [Theory]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G, G)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?x=1&ID=6F9619FF-8B86-D011-B42D-00C04FC964FF", G)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G + "&id=" + G2, null)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=not-a-guid", null)]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html?id=" + G, null)]
    [InlineData(null, null)]
    public void Dashboard_IsTheOneGuidOfThePage(string? address, string? expected)
        => Assert.Equal(expected is null ? null : Guid.ParseExact(expected, "D"), _root.Dashboard(address is null ? null : new Uri(address)));

    // The rules give the identity the static rule of the watch gives.
    [Theory]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html")]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G2)]
    [InlineData("http://h:1/Scripts/Screens/SO301000.html")]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html")]
    public void Next_IsTheRuleOfTheWatch(string address)
    {
        Uri url = new(address);

        Assert.Equal(DashboardWatch.Next(_a, url, new Uri("http://h:1/"), known: null), _root.Next(_a, url, known: null));
    }

    [Fact]
    public void Next_WithNoUrl_ClearsTheIdentity()
        => Assert.Null(_root.Next(_a, url: null, _a));

    [Theory]
    [InlineData("http://h:1/AcuDemo/ui/dashboards/" + G, true)]
    [InlineData("http://h:1/acudemo/UI/DASHBOARD/" + G + "/grid", true)]
    [InlineData("http://h:1/AcuDemo/ui/dashboard/" + G, false)]
    [InlineData("http://h:1/ui/dashboards/" + G, false)]
    [InlineData("http://h:1/AcuDemo/ui/dashboards/" + G2, false)]
    [InlineData("http://h:1/AcuDemo/ui/dashboards/" + G + "x", false)]
    [InlineData("http://h:2/AcuDemo/ui/dashboards/" + G, false)]
    [InlineData("https://h:1/AcuDemo/ui/dashboards/" + G, false)]
    public void IsRequest_InAVirtualDirectory_CountsBelowTheRootOnTheOrigin(string address, bool counted)
        => Assert.Equal(counted, _virtual.IsRequest(new Uri(address), _guid));

    [Fact]
    public void IsRequest_ARelativeUrl_IsNotCounted()
        => Assert.False(_root.IsRequest(new Uri("/ui/dashboards/" + G, UriKind.Relative), _guid));

    // A site whose host is not ASCII: the browser reports its requests with the ASCII form of the host, which is the
    // site's origin; the host compared ignoring case.
    [Theory]
    [InlineData("http://bücher.example:1/")]
    [InlineData("http://xn--bcher-kva.example:1/")]
    public void IsRequest_TheAsciiHostOfANonAsciiSite_IsTheOrigin(string site)
    {
        DashboardRules rules = new(new Uri(site));

        Assert.True(rules.IsRequest(new Uri("http://xn--bcher-kva.example:1/ui/dashboards/" + G), _guid));
        Assert.True(rules.IsRequest(new Uri("http://XN--BCHER-KVA.example:1/ui/dashboards/" + G), _guid));
        Assert.True(rules.IsPage(new Uri("http://xn--bcher-kva.example:1/Scripts/Screens/Dashboard.html")));
        Assert.False(rules.IsRequest(new Uri("http://xn--bcher-kvb.example:1/ui/dashboards/" + G), _guid));
    }

    // A site given in its ASCII form: a URL whose host is in Unicode form is another origin.
    [Fact]
    public void IsRequest_AUnicodeHostOnAnAsciiSite_IsAnotherOrigin()
    {
        DashboardRules rules = new(new Uri("http://xn--bcher-kva.example:1/"));

        Assert.False(rules.IsRequest(new Uri("http://bücher.example:1/ui/dashboards/" + G), _guid));
        Assert.False(rules.IsPage(new Uri("http://bücher.example:1/Scripts/Screens/Dashboard.html")));
    }

    // A site given in its Unicode form: a URL whose host is the site's host as given is the origin.
    [Fact]
    public void IsRequest_AUnicodeHostOnASiteGivenInUnicode_IsTheOrigin()
    {
        DashboardRules rules = new(new Uri("http://bücher.example:1/"));

        Assert.True(rules.IsRequest(new Uri("http://bücher.example:1/ui/dashboards/" + G), _guid));
        Assert.True(rules.IsPage(new Uri("http://bücher.example:1/Scripts/Screens/Dashboard.html")));
    }
}
