using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The one origin compare of the core and the layers: scheme, host in its ASCII form, port (#34).
public sealed class SiteOriginTests
{
    [Theory]
    [InlineData("http://lab.example/", "http://lab.example/other?q=1#f")]
    [InlineData("http://lab.example/", "HTTP://lab.example/")]
    [InlineData("http://lab.example/", "http://LAB.Example/")]
    [InlineData("http://lab.example/", "http://lab.example:80/")]
    [InlineData("https://lab.example/", "https://lab.example:443/")]
    [InlineData("http://lab.example:8080/", "http://lab.example:8080/x")]
    [InlineData("http://bücher.example/", "http://xn--bcher-kva.example/")]
    [InlineData("http://BÜCHER.example/", "http://xn--bcher-kva.example/")]
    [InlineData("http://user:pass@lab.example/", "http://lab.example/")]
    [InlineData("http://user@lab.example/", "http://other@lab.example/")]
    [InlineData("http://[::1]:8080/", "http://[0:0:0:0:0:0:0:1]:8080/")]
    [InlineData("http://127.0.0.1:5000/", "http://127.0.0.1:5000/x")]
    public void Same_OneOriginWrittenTwoWays_IsTrue(string left, string right)
    {
        Assert.True(SiteOrigin.Same(new Uri(left), new Uri(right)));
        Assert.True(SiteOrigin.Same(new Uri(right), new Uri(left)));
    }

    [Theory]
    [InlineData("http://lab.example:8080/", "http://lab.example:8081/")]
    [InlineData("http://lab.example:8080/", "https://lab.example:8080/")]
    [InlineData("http://lab.example/", "https://lab.example/")]
    [InlineData("http://lab.example/", "http://other.example/")]
    [InlineData("http://lab.example/", "http://sub.lab.example/")]
    [InlineData("http://lab.example/", "http://lab.example./")]
    [InlineData("http://bücher.example/", "http://bucher.example/")]
    [InlineData("http://[::1]:8080/", "http://[::2]:8080/")]
    [InlineData("http://[::1]:8080/", "http://127.0.0.1:8080/")]
    [InlineData("http://lab.example/", "ftp://lab.example:80/")]
    public void Same_TwoOrigins_IsFalse(string left, string right)
    {
        Assert.False(SiteOrigin.Same(new Uri(left), new Uri(right)));
        Assert.False(SiteOrigin.Same(new Uri(right), new Uri(left)));
    }

    [Fact]
    public void Same_ARelativeUrl_IsFalse()
    {
        Assert.False(SiteOrigin.Same(new Uri("/x", UriKind.Relative), new Uri("http://lab.example/")));
        Assert.False(SiteOrigin.Same(new Uri("http://lab.example/"), new Uri("/x", UriKind.Relative)));
        Assert.False(SiteOrigin.Same(new Uri("/x", UriKind.Relative), new Uri("/x", UriKind.Relative)));
    }

    // The cases of the review of #34 (#34 round 2): the one origin compare against the forms that look alike.
    [Theory]
    [InlineData("https://faß.de/", "https://fass.de/")]
    [InlineData("https://example.com./", "https://example.com/")]
    [InlineData("http://[fe80::1%25a]/", "http://[fe80::1]/")]
    public void Same_TheReviewFormsThatLookAlike_IsFalse(string left, string right)
    {
        Assert.False(SiteOrigin.Same(new Uri(left), new Uri(right)));
        Assert.False(SiteOrigin.Same(new Uri(right), new Uri(left)));
    }

    // Only http and https URLs with a host have an origin to share: a file or an about URL never is the
    // origin of another, nor of itself.
    [Theory]
    [InlineData("file:///a/b", "file:///a/b")]
    [InlineData("file:///a/b", "file:///c/d")]
    [InlineData("about:blank", "about:blank")]
    public void Same_TwoUrlsThatAreNotWebUrls_IsFalse(string left, string right)
    {
        Assert.False(SiteOrigin.Same(new Uri(left), new Uri(right)));
        Assert.False(SiteOrigin.Same(new Uri(right), new Uri(left)));
    }

    [Theory]
    [InlineData("https://bücher.de/", "https://xn--bcher-kva.de/")]
    [InlineData("https://h:443/", "https://h/")]
    [InlineData("http://h:80/x", "http://H/y")]
    public void Same_TheReviewFormsOfOneOrigin_IsTrue(string left, string right)
    {
        Assert.True(SiteOrigin.Same(new Uri(left), new Uri(right)));
        Assert.True(SiteOrigin.Same(new Uri(right), new Uri(left)));
    }

    [Theory]
    [InlineData("http://lab.example/a/b?q=1#f", "http://lab.example")]
    [InlineData("HTTP://LAB.Example/", "http://lab.example")]
    [InlineData("http://lab.example:80/", "http://lab.example")]
    [InlineData("https://lab.example:443/", "https://lab.example")]
    [InlineData("http://lab.example:443/", "http://lab.example:443")]
    [InlineData("https://lab.example:8443/x", "https://lab.example:8443")]
    [InlineData("http://user:pass@lab.example:8080/", "http://lab.example:8080")]
    [InlineData("http://user@lab.example/", "http://lab.example")]
    [InlineData("http://bücher.example:8080/", "http://xn--bcher-kva.example:8080")]
    [InlineData("http://xn--bcher-kva.example/", "http://xn--bcher-kva.example")]
    [InlineData("http://[::1]:8080/", "http://[::1]:8080")]
    [InlineData("http://[0:0:0:0:0:0:0:1]/", "http://[::1]")]
    [InlineData("http://127.0.0.1:5000/", "http://127.0.0.1:5000")]
    [InlineData("http://lab.example./", "http://lab.example.")]
    public void Of_TheOriginAsText_NoUserinfoPunycodeAndOnlyANonDefaultPort(string text, string origin)
        => Assert.Equal(origin, SiteOrigin.Of(new Uri(text)));

    [Fact]
    public void Of_AUserAndAPassword_NeverReachTheText()
    {
        string origin = SiteOrigin.Of(new Uri("https://agent:s3cr3t@lab.example:8443/x"));

        Assert.DoesNotContain("agent", origin, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr3t", origin, StringComparison.Ordinal);
        Assert.DoesNotContain("@", origin, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_AnOriginOfAUrlThatIsTheSame_IsTheSameText()
    {
        Uri left = new("http://BÜCHER.example:80/a");
        Uri right = new("http://u@xn--bcher-kva.example/b");

        Assert.True(SiteOrigin.Same(left, right));
        Assert.Equal(SiteOrigin.Of(left), SiteOrigin.Of(right));
    }

    [Fact]
    public void Of_ARelativeUrl_Throws()
        => Assert.Throws<InvalidOperationException>(() => SiteOrigin.Of(new Uri("/x", UriKind.Relative)));
}
