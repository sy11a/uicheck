using Uicheck.Core;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The tag of the open answer of a dashboard: the title of the site map as quoted page text and the GUID in its
// lower-case D form, or unknown for a GUID the site map does not list. The title is data of the site: it never makes a
// status or a build field, never breaks the line, and the tag always fits the bound of the core.
public sealed class DashboardTagTests
{
    private const string G = "6f9619ff-8b86-d011-b42d-00c04fc964ff";

    // The GUID as a site writes it, in upper case: the tag shows its own form.
    private static readonly Guid _guid = Id("6F9619FF-8B86-D011-B42D-00C04FC964FF");

    // A GUID of its text, D form.
    private static Guid Id(string text) => Guid.ParseExact(text, "D");

    [Fact]
    public void DashboardTag_AListedDashboard_QuotesTheTitleAndGivesTheGuid()
        => Assert.Equal("dashboard=p\"Customer View\" guid=" + G, OpenTargets.DashboardTag(listed: true, "Customer View", _guid));

    [Fact]
    public void DashboardTag_AnUnlistedGuid_IsUnknown()
        => Assert.Equal("dashboard=unknown guid=" + G, OpenTargets.DashboardTag(listed: false, "ignored", _guid));

    [Fact]
    public void DashboardTag_AListedDashboardWithoutATitle_QuotesNothing()
        => Assert.Equal("dashboard=p\"\" guid=" + G, OpenTargets.DashboardTag(listed: true, title: null, _guid));

    // The words of a field stay readable, but no " status=" or " build=" stands in the tag.
    [Theory]
    [InlineData("x status=500 build=1")]
    [InlineData("status=500")]
    [InlineData("build=p\"zz\"")]
    [InlineData("x STATUS=404 Build=p\"b\"")]
    [InlineData("a\" status=500 build=p\"x")]
    public void DashboardTag_ATitleWithFields_HoldsNoField(string title)
    {
        string tag = OpenTargets.DashboardTag(listed: true, title, _guid);

        Assert.DoesNotContain("status=", tag, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("build=", tag, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("dashboard=p\"", tag, StringComparison.Ordinal);
        Assert.EndsWith(" guid=" + G, tag, StringComparison.Ordinal);
        Assert.NotNull(LayerOpen.To(new Uri("http://h:1/"), note: null, tag).Tag);
    }

    // Every '=' of the title is escaped: the title makes no second guid= or dashboard= key, and no field of the core.
    [Theory]
    [InlineData("x guid=0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b dashboard=y status=503 build=z")]
    [InlineData("guid=0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b")]
    [InlineData("a\" dashboard=p\"b\" guid=0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b")]
    [InlineData("GUID=1 Dashboard=2 =3")]
    public void DashboardTag_ATitleWithKeysOfTheTag_HoldsEachKeyOnceOutsideTheQuote(string title)
    {
        string tag = OpenTargets.DashboardTag(listed: true, title, _guid);

        Assert.DoesNotContain("=", tag[(tag.IndexOf('"', StringComparison.Ordinal) + 1)..tag.LastIndexOf('"')], StringComparison.Ordinal);
        Assert.Equal(1, Count(tag, "guid="));
        Assert.Equal(1, Count(tag, "dashboard="));
        Assert.StartsWith("dashboard=p\"", tag, StringComparison.Ordinal);
        Assert.EndsWith("\" guid=" + G, tag, StringComparison.Ordinal);
        Assert.DoesNotContain(" status=", tag, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" build=", tag, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(LayerOpen.To(new Uri("http://h:1/"), note: null, tag).Tag);
    }

    // The times a text stands in the tag, any case.
    private static int Count(string tag, string text)
    {
        int count = 0;
        for (int at = tag.IndexOf(text, StringComparison.OrdinalIgnoreCase); at >= 0; at = tag.IndexOf(text, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            count++;
        }

        return count;
    }

    // A title of the site may hold line breaks, controls and quotes: the tag is one line the core keeps.
    [Theory]
    [InlineData("line one\nline two")]
    [InlineData("tab\there\u2028sep")]
    [InlineData("quote \" and \\ back")]
    [InlineData("\u0000\u001b[31mred")]
    public void DashboardTag_ATitleWithControls_IsOneLineTheCoreKeeps(string title)
    {
        string tag = OpenTargets.DashboardTag(listed: true, title, _guid);

        Assert.Equal(tag, LayerOpen.To(new Uri("http://h:1/"), note: null, tag).Tag);
        Assert.DoesNotContain('\n', tag);
        Assert.DoesNotContain('\u2028', tag);
    }

    // The longest title the site map keeps, of the worst kind for the escapes, still makes a tag within the bound.
    [Theory]
    [InlineData("build=")]
    [InlineData("status=")]
    [InlineData("\"")]
    [InlineData("\u0001")]
    [InlineData("\U0001F600")]
    public void DashboardTag_TheLongestTitle_FitsTheBoundOfTheCore(string piece)
    {
        string title = string.Concat(Enumerable.Repeat(piece, 256))[..SiteMap.MaxTitle];

        string tag = OpenTargets.DashboardTag(listed: true, title, _guid);

        Assert.InRange(tag.Length, 1, LayerOpen.MaxTagLength);
        Assert.Equal(tag, LayerOpen.To(new Uri("http://h:1/"), note: null, tag).Tag);
    }

    // A title longer than a quote is cut, and the cut is told.
    [Fact]
    public void DashboardTag_ALongTitle_IsCutAsPageText()
    {
        string tag = OpenTargets.DashboardTag(listed: true, "Long " + new string('L', 251), _guid);

        Assert.StartsWith("dashboard=p\"Long LLL", tag, StringComparison.Ordinal);
        Assert.Contains("…(+", tag, StringComparison.Ordinal);
    }
}
