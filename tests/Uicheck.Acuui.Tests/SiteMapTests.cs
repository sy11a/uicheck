using System.Text;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The site map is data of the site: a node is any object with the strings screenID and url (title optional), at any
// depth; a node is a dashboard only when its URL passes the trust rules, and a node that names the page of the
// dashboards and fails them refuses its id. The body is read within bounds: size, depth and number of objects.
public sealed class SiteMapTests
{
    private const string Site = "http://h:1/";
    private const string VirtualSite = "http://h:1/AcuDemo/";
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string G2 = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";
    private const string G3 = "11111111-2222-4333-8444-555555555555";
    private const string Page = "/Scripts/Screens/Dashboard.html?id=";

    private static SiteMap? Parse(string json, string site = Site) => SiteMap.Parse(Encoding.UTF8.GetBytes(json), new Uri(site));

    private static SiteMap Read(string json, string site = Site) => Parse(json, site) ?? throw new InvalidOperationException("not readable");

    // A node with the fields of a real site map; the title is left out when null.
    private static string Node(string screen, string url, string? title = "Board")
    {
        string titled = title is null ? string.Empty : ",\"title\":" + Json(title);
        return "{\"nodeID\":\"00000000-0000-0000-0000-000000000001\",\"screenID\":" + Json(screen) + titled
            + ",\"url\":" + Json(url) + ",\"favorite\":false,\"pinned\":true,\"canAddNewRecord\":false}";
    }

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static string Flat(params string[] nodes) => "[" + string.Join(',', nodes) + "]";

    // ---- shapes ----

    // A GUID of its text, D form.
    private static Guid Id(string text) => Guid.ParseExact(text, "D");

    [Fact]
    public void Parse_AFlatArray_ReadsADashboardAndAScreen()
    {
        SiteMap map = Read(Flat(Node("DB000031", Page + G, "Customer View"), Node("SO301000", "/Main?ScreenId=SO301000", "Sales Orders")));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), "Customer View", 1), map.Find("DB000031"));
        Assert.Equal(SiteMapKind.Screen, map.Find("SO301000").Kind);
        Assert.Equal(SiteMapKind.Absent, map.Find("DB000099").Kind);
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void Parse_ATree_ReadsTheNodesAtEveryDepth()
    {
        string tree = "{\"title\":\"root\",\"children\":[{\"nodeID\":\"f\",\"title\":\"Finance\",\"children\":["
            + Node("DB000031", Page + G, "Customer View") + ",{\"title\":\"deeper\",\"items\":{\"one\":"
            + Node("SO301000", "/Main?ScreenId=SO301000") + "}}]}],\"extra\":" + Node("DB000032", Page + G2, "Second") + "}";

        SiteMap map = Read(tree);

        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), "Customer View", 1), map.Find("DB000031"));
        Assert.Equal(SiteMapKind.Screen, map.Find("SO301000").Kind);
        Assert.Equal(Id(G2), map.Find("DB000032").Guid);
    }

    // A node may hold other nodes (its children): each is read.
    [Fact]
    public void Parse_ANodeWithChildNodes_ReadsBoth()
    {
        string json = "[{\"screenID\":\"DB000031\",\"url\":\"" + Page + G + "\",\"children\":[" + Node("DB000032", Page + G2) + "]}]";

        SiteMap map = Read(json);

        Assert.Equal(SiteMapKind.Dashboard, map.Find("DB000031").Kind);
        Assert.Equal(SiteMapKind.Dashboard, map.Find("DB000032").Kind);
    }

    // The other fields of a node, of any type, change nothing.
    [Fact]
    public void Parse_TheOtherFieldsOfANode_AreIgnored()
    {
        string plain = Flat("{\"screenID\":\"DB000031\",\"url\":\"" + Page + G + "\",\"title\":\"T\"}");
        string rich = Flat("{\"nodeID\":7,\"favorite\":{\"screenID\":5},\"screenID\":\"DB000031\",\"pinned\":[1,true,null],"
            + "\"title\":\"T\",\"canAddNewRecord\":null,\"url\":\"" + Page + G + "\",\"icon\":\"x\"}");

        Assert.Equal(Read(plain).Find("DB000031"), Read(rich).Find("DB000031"));
    }

    [Fact]
    public void Parse_AByteOrderMark_IsNoPartOfTheJson()
    {
        byte[] body = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Flat(Node("DB000031", Page + G)))];

        SiteMap? map = SiteMap.Parse(body, new Uri(Site));

        Assert.Equal(SiteMapKind.Dashboard, map?.Find("DB000031").Kind);
    }

    [Theory]
    [InlineData("[{\"screenID\":5,\"url\":\"/x\"}]")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":null}]")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":[\"/x\"]}]")]
    [InlineData("[{\"screenID\":\"SO301000\"}]")]
    [InlineData("[{\"url\":\"/x\"}]")]
    public void Parse_AnObjectWithoutBothStrings_IsNoNode(string json)
    {
        // The map holds no node at all: not readable.
        Assert.Null(Parse(json));
    }

    // ---- the trust rules ----

    [Theory]
    [InlineData(Page + G)]
    [InlineData("http://h:1" + Page + G)]
    [InlineData("http://H:1" + Page + G)]
    [InlineData("/scripts/screens/DASHBOARD.HTML?id=" + G)]
    [InlineData(Page + "6F9619FF-8B86-D011-B42D-00C04FC964FF")]
    [InlineData(Page + G + "&x=1")]
    [InlineData("/Scripts/Screens/Dashboard.html?x=1&id=" + G)]
    [InlineData(Page + G + "#part")]
    public void TrustedDashboard_AUrlOfTheSite_GivesItsGuid(string address)
    {
        Assert.Equal(Id(G), SiteMap.TrustedDashboard(address, new Uri(Site)));
        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), "Board", 1), Read(Flat(Node("DB000031", address))).Find("DB000031"));
    }

    [Theory]
    [InlineData("http://other:1" + Page + G)]
    [InlineData("http://h:2" + Page + G)]
    [InlineData("https://h:1" + Page + G)]
    [InlineData("http://localhost:1" + Page + G)]
    [InlineData("//other" + Page + G)]
    [InlineData("//h:1" + Page + G)]
    [InlineData("/Other/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("/Scripts/Screens/Dashboard.html/x?id=" + G)]
    [InlineData("/Scripts/Screens/Old/Dashboard.html?id=" + G)]
    [InlineData("/Scripts/Screens/Dashboard.html")]
    [InlineData("/Scripts/Screens/Dashboard.html?")]
    [InlineData("/Scripts/Screens/Dashboard.html?x=" + G)]
    [InlineData(Page)]
    [InlineData(Page + G + "&id=" + G2)]
    [InlineData(Page + G + "&id=" + G)]
    [InlineData(Page + G + "&ID=" + G)]
    [InlineData(Page + "not-a-guid")]
    [InlineData(Page + "{" + G + "}")]
    [InlineData(Page + "6f9619ff8b86d011b42d00c04fc964ff")]
    [InlineData("~" + Page + G)]
    [InlineData("\\Scripts\\Screens\\Dashboard.html?id=" + G)]
    [InlineData("/Scripts\\Screens/Dashboard.html?id=" + G)]
    [InlineData("Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("javascript:alert(1)//Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("ftp://h:1" + Page + G)]
    [InlineData("http://user:pass@h:1" + Page + G)]
    [InlineData(" " + Page + G)]
    [InlineData(Page + G + "\n")]
    [InlineData("/Scripts/Screens/Dash\tboard.html?id=" + G)]
    [InlineData("")]
    public void TrustedDashboard_AUrlThatBreaksARule_IsRefused(string address)
        => Assert.Null(SiteMap.TrustedDashboard(address, new Uri(Site)));

    // A node that names the page of the dashboards and breaks a rule refuses its id: it is neither a dashboard nor a
    // screen.
    [Theory]
    [InlineData("http://other:1" + Page + G)]
    [InlineData("//other" + Page + G)]
    [InlineData("/Other/Scripts/Screens/Dashboard.html?id=" + G)]
    [InlineData("/Scripts/Screens/Dashboard.html")]
    [InlineData(Page + G + "&id=" + G2)]
    [InlineData(Page + "not-a-guid")]
    [InlineData("~" + Page + G)]
    [InlineData("\\Scripts\\Screens\\Dashboard.html?id=" + G)]
    [InlineData("http://user:pass@h:1" + Page + G)]
    public void Parse_ANodeThatBreaksARule_RefusesItsId(string address)
    {
        SiteMap map = Read(Flat(Node("DBBAD001", address), Node("DB000032", Page + G2)));

        Assert.Equal(SiteMapKind.Refused, map.Find("DBBAD001").Kind);
        Assert.Equal(Guid.Empty, map.Find("DBBAD001").Guid);
        Assert.Equal(SiteMapKind.Dashboard, map.Find("DB000032").Kind);
    }

    // A node whose URL names the page of the dashboards only once its percent escapes are decoded refuses its id: it is
    // neither a dashboard nor a screen.
    [Theory]
    [InlineData("/Scripts/Screens/Dashboar%64.html?id=" + G)]
    [InlineData("/Scripts/Screens/Dashboard%2Ehtml?id=" + G)]
    [InlineData("/Scripts/Screens/Dashboard%2ehtml?id=" + G)]
    [InlineData("/Scripts/Screens/%44ashboard.html?id=" + G)]
    [InlineData("/Scripts/Screens/%44%61%73%68%62%6F%61%72%64%2E%68%74%6D%6C?id=" + G)]
    [InlineData("http://h:1/Scripts/Screens/dashboard%2EHTML?id=" + G)]
    public void Parse_ANodeThatNamesThePageOnlyInPercentEscapes_RefusesItsId(string address)
    {
        SiteMap map = Read(Flat(Node("DBENC001", address), Node("DB000032", Page + G2)));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Refused, Guid.Empty, Title: null, Count: 0), map.Find("DBENC001"));
        Assert.Null(map.Dashboard(Id(G)));
        Assert.Equal(SiteMapKind.Dashboard, map.Find("DB000032").Kind);
    }

    // The escapes are decoded once: a page name that needs two passes (%2564 is %64 after one) is an ordinary screen.
    [Fact]
    public void Parse_ANodeThatNamesThePageOnlyAfterTwoDecodings_IsAScreen()
        => Assert.Equal(SiteMapKind.Screen, Read(Flat(Node("DBENC002", "/Scripts/Screens/Dashboar%2564.html?id=" + G))).Find("DBENC002").Kind);

    // A percent escape elsewhere in a URL that names the page plainly changes nothing: the trust rules decide.
    [Fact]
    public void Parse_APlainPageNameWithAnEscapeElsewhere_FollowsTheTrustRules()
    {
        SiteMap map = Read(Flat(Node("DBENC003", Page + G + "&x=%41"), Node("DBENC004", "/Scripts/Screens%2FDashboard.html?id=" + G2)));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), "Board", 1), map.Find("DBENC003"));
        Assert.Equal(SiteMapKind.Refused, map.Find("DBENC004").Kind);
    }

    // One refused node refuses the id, whatever its other nodes say, in either order.
    [Fact]
    public void Parse_ARefusedAndATrustedNodeOfOneId_RefusesTheId()
    {
        string bad = Node("DB000031", "http://other:1" + Page + G);
        string good = Node("DB000031", Page + G);

        Assert.Equal(SiteMapKind.Refused, Read(Flat(bad, good)).Find("DB000031").Kind);
        Assert.Equal(SiteMapKind.Refused, Read(Flat(good, bad)).Find("DB000031").Kind);
        Assert.Null(Read(Flat(good, bad)).Dashboard(Id(G)));
    }

    // The site in a virtual directory: its dashboards are below the directory, and the page at the root of the origin is
    // another path.
    [Fact]
    public void Parse_InAVirtualDirectory_TrustsThePageOfTheDirectoryOnly()
    {
        SiteMap map = Read(
            Flat(Node("DB000031", "/AcuDemo" + Page + G), Node("DB000032", Page + G2), Node("DB000033", "http://h:1/acudemo" + Page + G3)),
            VirtualSite);

        Assert.Equal(Id(G), map.Find("DB000031").Guid);
        Assert.Equal(SiteMapKind.Refused, map.Find("DB000032").Kind);
        Assert.Equal(Id(G3), map.Find("DB000033").Guid);
    }

    // ---- ids, duplicates and titles ----

    [Theory]
    [InlineData("db000031")]
    [InlineData("DB0")]
    [InlineData("DB000031 ")]
    [InlineData("DB000031\n")]
    [InlineData("../SO301000")]
    [InlineData("DB00003100000")]
    [InlineData("Dashboards")]
    [InlineData("")]
    public void Parse_AScreenIdThatIsNoScreenId_IsSkipped(string screen)
    {
        SiteMap map = Read(Flat(Node(screen, Page + G), Node("DB000032", Page + G2)));

        Assert.Equal(SiteMapKind.Absent, map.Find(screen).Kind);
        Assert.Null(map.Dashboard(Id(G)));
        Assert.Equal(1, map.Count);
    }

    [Fact]
    public void Parse_OneIdWithTwoGuids_IsADuplicateOfTwo()
    {
        SiteMap map = Read(Flat(Node("DBDUP001", Page + G, "One"), Node("DBDUP001", Page + G2, "Two")));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Duplicate, Guid.Empty, Title: null, Count: 2), map.Find("DBDUP001"));
        Assert.Null(map.Dashboard(Id(G)));
        Assert.Null(map.Dashboard(Id(G2)));
    }

    [Fact]
    public void Parse_OneIdWithThreeGuids_CountsThree()
    {
        SiteMap map = Read(Flat(Node("DBDUP001", Page + G), Node("DBDUP001", Page + G2), Node("DBDUP001", Page + G3)));

        Assert.Equal(3, map.Find("DBDUP001").Count);
        Assert.Equal(SiteMapKind.Duplicate, map.Find("DBDUP001").Kind);
    }

    // The same GUID listed twice under one id (in two folders) is one dashboard.
    [Fact]
    public void Parse_OneIdWithTheSameGuidTwice_IsOneDashboard()
    {
        SiteMap map = Read(Flat(Node("DB000031", Page + G, "First"), Node("DB000031", Page + G.ToUpperInvariant(), "Again")));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), "First", 1), map.Find("DB000031"));
    }

    [Fact]
    public void Dashboard_ByItsGuid_GivesTheIdAndTheTitle()
    {
        SiteMap map = Read(Flat(Node("DB000031", Page + G, "Customer View"), Node("DB000032", Page + G2, title: null)));

        Assert.Equal(("DB000031", "Customer View"), map.Dashboard(Id(G)));
        Assert.Equal(("DB000032", null), map.Dashboard(Id(G2)));
        Assert.Null(map.Dashboard(Id(G3)));
    }

    // A GUID listed under two ids names neither of them by its GUID.
    [Fact]
    public void Dashboard_AGuidUnderTwoIds_IsUnknown()
    {
        SiteMap map = Read(Flat(Node("DB000031", Page + G), Node("DB000032", Page + G)));

        Assert.Null(map.Dashboard(Id(G)));
        Assert.Equal(SiteMapKind.Dashboard, map.Find("DB000031").Kind);
    }

    [Fact]
    public void Parse_ALongTitle_IsCutTo256()
    {
        string title = "Long " + new string('L', 295);

        SiteMap map = Read(Flat(Node("DB000031", Page + G, title)));

        Assert.Equal(SiteMap.MaxTitle, map.Find("DB000031").Title?.Length);
        Assert.Equal(title[..256], map.Find("DB000031").Title);
    }

    // The cut never leaves half of a pair of surrogates.
    [Fact]
    public void Parse_ATitleCutInASurrogatePair_DropsTheWholePair()
    {
        string title = new string('a', 255) + "\U0001F600tail";

        string? kept = Read(Flat(Node("DB000031", Page + G, title))).Find("DB000031").Title;

        Assert.Equal(new string('a', 255), kept);
    }

    [Fact]
    public void Parse_ATitleOfAnotherType_IsNoTitle()
    {
        SiteMap map = Read(Flat("{\"screenID\":\"DB000031\",\"url\":\"" + Page + G + "\",\"title\":42}"));

        Assert.Equal(new SiteMapLookup(SiteMapKind.Dashboard, Id(G), Title: null, Count: 1), map.Find("DB000031"));
    }

    // ---- bounds ----

    // A site map padded with an object of its own to a given number of bytes.
    private static byte[] Padded(int bytes)
    {
        string head = "[" + Node("DB000031", Page + G) + ",{\"pad\":\"";
        const string tail = "\"}]";
        return Encoding.UTF8.GetBytes(head + new string('x', bytes - head.Length - tail.Length) + tail);
    }

    [Fact]
    public void Parse_AtTheSizeBound_IsRead()
    {
        byte[] body = Padded(SiteMap.MaxBytes);

        Assert.Equal(8 * 1024 * 1024, body.Length);
        Assert.Equal(SiteMapKind.Dashboard, SiteMap.Parse(body, new Uri(Site))?.Find("DB000031").Kind);
    }

    [Fact]
    public void Parse_OverEightMebibytes_IsNotReadable()
    {
        byte[] body = Padded(SiteMap.MaxBytes + 1);

        Assert.Equal((8 * 1024 * 1024) + 1, body.Length);
        Assert.Null(SiteMap.Parse(body, new Uri(Site)));
    }

    // Containers nested around a node: arrays, then the node itself.
    private static string Nested(int arrays) =>
        new string('[', arrays) + Node("DB000031", Page + G) + new string(']', arrays);

    [Fact]
    public void Parse_ANodeAtDepth64_IsRead()
        => Assert.Equal(SiteMapKind.Dashboard, Parse(Nested(63))?.Find("DB000031").Kind);

    [Fact]
    public void Parse_DeeperThan64_IsNotReadable()
    {
        Assert.Null(Parse(Nested(64)));
        Assert.Null(Parse(Nested(1000)));
    }

    // Objects of any kind count to the bound: nodes, folders and empty objects.
    [Fact]
    public void Parse_AHundredThousandObjects_IsRead()
    {
        string json = Flat([Node("DB000031", Page + G), .. Enumerable.Repeat("{}", 99_999)]);

        Assert.Equal(SiteMapKind.Dashboard, Parse(json)?.Find("DB000031").Kind);
    }

    [Fact]
    public void Parse_OverAHundredThousandObjects_IsNotReadable()
    {
        string json = Flat([Node("DB000031", Page + G), .. Enumerable.Repeat("{}", 100_000)]);

        Assert.Null(Parse(json));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("<html><body>Login</body></html>")]
    [InlineData("[")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":\"/x\"}")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":\"/x\"}] trailing")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":\"/x\"}][]")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":\"/x\"},]")]
    [InlineData("[{\"screenID\":\"SO301000\",\"url\":\"/x\"}]//comment")]
    [InlineData("[{'screenID':'SO301000','url':'/x'}]")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void Parse_NotASiteMap_IsNotReadable(string text)
        => Assert.Null(Parse(text));

    [Fact]
    public void Parse_BytesThatAreNotUtf8_AreNotReadable()
    {
        byte[] body = [.. "[{\"screenID\":\"SO301000\",\"url\":\"/"u8, 0xFF, 0xFE, .. "\"}]"u8];

        Assert.Null(SiteMap.Parse(body, new Uri(Site)));
    }

    // A field given twice in one node: the reader cannot tell which one the site meant, so the map is not readable.
    [Theory]
    [InlineData("[{\"screenID\":\"DB000031\",\"screenID\":\"DB000032\",\"url\":\"" + Page + G + "\"}]")]
    [InlineData("[{\"screenID\":\"DB000031\",\"url\":\"" + Page + G + "\",\"url\":\"" + Page + G2 + "\"}]")]
    [InlineData("[{\"screenID\":\"DB000031\",\"title\":\"a\",\"title\":\"b\",\"url\":\"" + Page + G + "\"}]")]
    public void Parse_AFieldTwiceInOneNode_IsNotReadable(string json)
        => Assert.Null(Parse(json));

    [Fact]
    public void Parse_NullSite_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => SiteMap.Parse("[]"u8, site: null!));
        _ = Assert.Throws<ArgumentNullException>(() => SiteMap.TrustedDashboard(Page + G, site: null!));
        _ = Assert.Throws<ArgumentNullException>(() => SiteMap.TrustedDashboard(url: null!, new Uri(Site)));
    }
}
