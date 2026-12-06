using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// A URL is the loaded one with its query dropped only when everything but the query and the fragment is the same, the
// loaded URL had a query, and the URL has no query. The fragments are not compared: the URL may keep, change, add or
// drop one.
public sealed class SiteAddressQueryDroppedTests
{
    [Theory]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page")]
    [InlineData("http://lab.example/page?id=42#top", "http://lab.example/page")]
    // a fragment kept, changed or added
    [InlineData("http://lab.example/page?id=42#top", "http://lab.example/page#top")]
    [InlineData("http://lab.example/page?id=42#a", "http://lab.example/page#b")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page#top")]
    [InlineData("https://lab.example:8443/a/b?x=1&y=2", "https://lab.example:8443/a/b")]
    [InlineData("http://lab.example:80/page?id=42", "http://lab.example/page")]
    [InlineData("http://LAB.example/page?id=42", "http://lab.example/page")]
    [InlineData("http://user@lab.example/page?id=42", "http://user@lab.example/page")]
    [InlineData("http://lab.example/?id=42", "http://lab.example/")]
    public void QueryDropped_TheLoadedUrlWithoutItsQuery_IsTrue(string loaded, string current) =>
        Assert.True(SiteAddress.QueryDropped(new Uri(loaded), new Uri(current)));

    [Theory]
    // the loaded URL has no query: nothing was dropped
    [InlineData("http://lab.example/page", "http://lab.example/page")]
    [InlineData("http://lab.example/page#top", "http://lab.example/page")]
    // identical URLs
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page?id=42")]
    // the URL keeps a query, another one or the same
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page?id=43")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page?id=43#top")]
    // another path with a fragment
    [InlineData("http://lab.example/page?id=42", "http://lab.example/other#top")]
    // another path
    [InlineData("http://lab.example/page?id=42", "http://lab.example/other")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page/")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/Page")]
    // another host
    [InlineData("http://lab.example/page?id=42", "http://other.example/page")]
    // another port
    [InlineData("http://lab.example:8080/page?id=42", "http://lab.example:8081/page")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example:8080/page")]
    // another scheme
    [InlineData("http://lab.example/page?id=42", "https://lab.example/page")]
    // another userinfo
    [InlineData("http://user@lab.example/page?id=42", "http://lab.example/page")]
    public void QueryDropped_NotTheLoadedUrlWithoutItsQuery_IsFalse(string loaded, string current) =>
        Assert.False(SiteAddress.QueryDropped(new Uri(loaded), new Uri(current)));

    [Fact]
    public void QueryDropped_TheLoadedUrlIsNotAbsolute_IsFalse()
    {
        Uri relative = new("/page?id=42", UriKind.Relative);

        Assert.False(SiteAddress.QueryDropped(relative, new Uri("http://lab.example/page")));
        Assert.False(SiteAddress.QueryDropped(new Uri("http://lab.example/page?id=42"), new Uri("/page", UriKind.Relative)));
    }

    [Fact]
    public void QueryDropped_Null_Throws()
    {
        Uri url = new("http://lab.example/page");

        _ = Assert.Throws<ArgumentNullException>(() => SiteAddress.QueryDropped(null!, url));
        _ = Assert.Throws<ArgumentNullException>(() => SiteAddress.QueryDropped(url, null!));
    }
}
