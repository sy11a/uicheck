using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// A page reopens on the loaded URL up to its query with the fragment the page has now when it only dropped the query of
// the loaded URL; any other change reopens on the URL the page has now.
public sealed class SiteAddressQueryKeptTests
{
    [Theory]
    // the query dropped, a fragment added
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page#top", "http://lab.example/page?id=42#top")]
    // the query dropped, the fragment changed
    [InlineData("http://lab.example/page?id=42#a", "http://lab.example/page#b", "http://lab.example/page?id=42#b")]
    // the query dropped, the fragment kept
    [InlineData("http://lab.example/page?id=42#top", "http://lab.example/page#top", "http://lab.example/page?id=42#top")]
    // the query and the fragment dropped
    [InlineData("http://lab.example/page?id=42#a", "http://lab.example/page", "http://lab.example/page?id=42")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page", "http://lab.example/page?id=42")]
    // the query, the port and the userinfo of the loaded URL stay as they are
    [InlineData("https://lab.example:8443/a/b?x=1&y=2", "https://lab.example:8443/a/b#v", "https://lab.example:8443/a/b?x=1&y=2#v")]
    [InlineData("http://user@lab.example/page?id=42", "http://user@lab.example/page#v", "http://user@lab.example/page?id=42#v")]
    // an escaped fragment stays escaped
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page#a%20b", "http://lab.example/page?id=42#a%20b")]
    public void QueryKept_OnlyTheQueryDropped_KeepsTheQueryWithTheFragmentOfThePage(string loaded, string current, string expected) =>
        Assert.Equal(expected, SiteAddress.QueryKept(new Uri(loaded), new Uri(current)).AbsoluteUri);

    [Theory]
    // the loaded URL has no query
    [InlineData("http://lab.example/page", "http://lab.example/page#top")]
    [InlineData("http://lab.example/page#a", "http://lab.example/page#b")]
    // the URL has a query, another one or the same
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page?id=43#top")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example/page?id=42#top")]
    // another path, host, port or scheme
    [InlineData("http://lab.example/page?id=42", "http://lab.example/other#top")]
    [InlineData("http://lab.example/page?id=42", "http://other.example/page#top")]
    [InlineData("http://lab.example/page?id=42", "http://lab.example:8080/page#top")]
    [InlineData("http://lab.example/page?id=42", "https://lab.example/page#top")]
    public void QueryKept_NotOnlyTheQueryDropped_GivesTheUrl(string loaded, string current)
    {
        Uri url = new(current);

        Assert.Same(url, SiteAddress.QueryKept(new Uri(loaded), url));
    }

    [Fact]
    public void QueryKept_Null_Throws()
    {
        Uri url = new("http://lab.example/page");

        _ = Assert.Throws<ArgumentNullException>(() => SiteAddress.QueryKept(null!, url));
        _ = Assert.Throws<ArgumentNullException>(() => SiteAddress.QueryKept(url, null!));
    }
}
