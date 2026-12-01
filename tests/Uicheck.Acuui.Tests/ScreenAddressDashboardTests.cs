using Xunit;

namespace Uicheck.Acuui.Tests;

// The addresses of the dashboards: the site map and the page of the dashboards live below the root of the site (the
// root of the wrappers), the layer builds the URL of a dashboard from its GUID alone, and a URL is a dashboard of the
// site only on its origin, on that page, with exactly one id that is a GUID.
public sealed class ScreenAddressDashboardTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";

    private static readonly Guid _guid = Id(G);
    private static readonly Uri _root = new("http://h:1/");
    private static readonly Uri _virtual = new("http://h:1/AcuDemo/");

    // A GUID of its text, D form.
    private static Guid Id(string text) => Guid.ParseExact(text, "D");

    [Theory]
    [InlineData("http://h:1/", "http://h:1/frameset/sitemap")]
    [InlineData("http://h:1/AcuDemo/", "http://h:1/AcuDemo/frameset/sitemap")]
    [InlineData("http://h:1/AcuDemo", "http://h:1/AcuDemo/frameset/sitemap")]
    [InlineData("http://h:1/AcuDemo/Main", "http://h:1/AcuDemo/frameset/sitemap")]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000#x", "http://h:1/AcuDemo/frameset/sitemap")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html", "http://h:1/AcuDemo/frameset/sitemap")]
    [InlineData("https://h/Main", "https://h/frameset/sitemap")]
    public void SiteMapUrl_IsBelowTheRootOfTheSite(string site, string expected)
        => Assert.Equal(new Uri(expected), ScreenAddress.SiteMapUrl(new Uri(site)));

    [Theory]
    [InlineData("http://h:1/", "/Scripts/Screens/Dashboard.html")]
    [InlineData("http://h:1/AcuDemo/", "/AcuDemo/Scripts/Screens/Dashboard.html")]
    [InlineData("http://h:1/AcuDemo/Main", "/AcuDemo/Scripts/Screens/Dashboard.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html", "/AcuDemo/Scripts/Screens/Dashboard.html")]
    public void DashboardPath_IsBelowTheRootOfTheSite(string site, string expected)
        => Assert.Equal(expected, ScreenAddress.DashboardPath(new Uri(site)));

    // The URL holds the one key id with the GUID in its lower-case D form; nothing of the base URL but its root.
    [Theory]
    [InlineData("http://h:1/", "http://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/", "http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Main?ScreenId=SO301000#f", "http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html?x=1", "http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    public void DashboardUrl_IsBuiltFromTheRootAndTheGuid(string site, string expected)
    {
        Uri url = ScreenAddress.DashboardUrl(new Uri(site), Id("6F9619FF-8B86-D011-B42D-00C04FC964FF"));

        Assert.Equal(expected, url.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/acudemo/scripts/screens/dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=6F9619FF-8B86-D011-B42D-00C04FC964FF")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?x=1&id=" + G + "&y")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G + "#frag")]
    public void DashboardFromUrl_TheDashboardPageWithOneGuid_GivesTheGuid(string address)
        => Assert.Equal(_guid, ScreenAddress.DashboardFromUrl(new Uri(address), _virtual));

    [Theory]
    [InlineData("http://other:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:2/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("https://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://user@h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.htm?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G + "&id=" + G2)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G + "&Id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=not-a-guid")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id={" + G + "}")]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=6f9619ff8b86d011b42d00c04fc964ff")]
    [InlineData("ftp://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    public void DashboardFromUrl_AnythingElse_IsNull(string address)
        => Assert.Null(ScreenAddress.DashboardFromUrl(new Uri(address), _virtual));

    [Fact]
    public void DashboardFromUrl_NoUrl_IsNull()
    {
        Assert.Null(ScreenAddress.DashboardFromUrl(url: null, _root));
        Assert.Null(ScreenAddress.DashboardFromUrl(new Uri("/Scripts/Screens/Dashboard.html?id=" + G, UriKind.Relative), _root));
    }

    // A target is the page of the dashboards relative to the root, path-absolute, or absolute on the origin.
    [Theory]
    [InlineData("http://h:1/", "Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/", "/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/", "http://h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/", "scripts/screens/DASHBOARD.html?id=" + G)]
    [InlineData("http://h:1/", "Scripts/Screens/Dashboard.html?id=" + G + "#frag")]
    [InlineData("http://h:1/AcuDemo/", "Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Main", "Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/Scripts/Screens/SO301000.html", "Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/", "/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:1/AcuDemo/", "http://h:1/AcuDemo/Scripts/Screens/Dashboard.html?id=" + G)]
    public void DashboardTarget_TheDashboardPageOfTheSite_GivesTheGuid(string site, string text)
        => Assert.Equal((_guid, false), ScreenAddress.DashboardTarget(new Uri(site), text));

    [Theory]
    [InlineData("Scripts/Screens/Dashboard.html?id=" + G + "&x=1")]
    [InlineData("Scripts/Screens/Dashboard.html?token=secret&id=" + G)]
    public void DashboardTarget_OtherKeys_AreTold(string text)
        => Assert.Equal((_guid, true), ScreenAddress.DashboardTarget(_root, text));

    // The page of the dashboards without one dashboard: the target is the layer's, with no GUID.
    [Theory]
    [InlineData("Scripts/Screens/Dashboard.html")]
    [InlineData("Scripts/Screens/Dashboard.html?x=1")]
    [InlineData("Scripts/Screens/Dashboard.html?id=")]
    [InlineData("Scripts/Screens/Dashboard.html?id=" + G + "&id=" + G2)]
    [InlineData("Scripts/Screens/Dashboard.html?id=" + G + "&id=" + G)]
    [InlineData("Scripts/Screens/Dashboard.html?id=not-a-guid")]
    [InlineData("/Scripts/Screens/Dashboard.html?id=00000000000000000000000000000000")]
    public void DashboardTarget_NotOneGuid_IsTheLayersWithoutAGuid(string text)
    {
        (Guid? Dashboard, bool OtherKeys)? target = ScreenAddress.DashboardTarget(_root, text);

        Assert.Null(Assert.NotNull(target).Dashboard);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("DB000031")]
    [InlineData("Main?ScreenId=DB000031")]
    [InlineData("//h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("//other/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("\\Scripts\\Screens\\Dashboard.html?id=" + G)]
    [InlineData("Scripts\\Screens/Dashboard.html?id=" + G)]
    [InlineData("http://other:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://h:2/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("http://user:pass@h:1/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("javascript:location='/Scripts/Screens/Dashboard.html?id=" + G + "'")]
    [InlineData("Scripts/Screens/Other.html?id=" + G)]
    [InlineData("x/Scripts/Screens/Dashboard.html?id=" + G)]
    public void DashboardTarget_NotTheDashboardPageOfTheSite_IsNull(string? text)
        => Assert.Null(ScreenAddress.DashboardTarget(_root, text));

    // In a virtual directory, the page at the root of the origin is not the page of the site.
    [Fact]
    public void DashboardTarget_TheRootPageOfAVirtualDirectorySite_IsNull()
        => Assert.Null(ScreenAddress.DashboardTarget(_virtual, "/Scripts/Screens/Dashboard.html?id=" + G));

    [Fact]
    public void Dashboard_NullSite_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.SiteMapUrl(site: null!));
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.DashboardPath(site: null!));
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.DashboardUrl(site: null!, _guid));
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.DashboardFromUrl(new Uri("http://h:1/"), site: null!));
        _ = Assert.Throws<ArgumentNullException>(() => ScreenAddress.DashboardTarget(site: null!, "x"));
    }
}
