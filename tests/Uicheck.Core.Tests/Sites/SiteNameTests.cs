using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The one validator of the name of a site (decision 0002 B4).
public sealed class SiteNameTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("default", true)]
    [InlineData("ok_1.x-2", true)]
    [InlineData("0lab", true)]
    [InlineData("A.b", true)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    [InlineData("-x", false)]
    [InlineData(".x", false)]
    [InlineData("_x", false)]
    [InlineData("a b", false)]
    [InlineData("a\n", false)]
    [InlineData("é", false)]
    public void IsValid_Table(string name, bool expected) =>
        Assert.Equal(expected, SiteName.IsValid(name));

    [Fact]
    public void IsValid_Null_IsFalse() =>
        Assert.False(SiteName.IsValid(null));

    [Fact]
    public void IsValid_Length_StopsAt64()
    {
        Assert.True(SiteName.IsValid(new string('a', 64)));
        Assert.False(SiteName.IsValid(new string('a', 65)));
    }
}
