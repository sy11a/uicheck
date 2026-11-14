using Uicheck.Core.Host;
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

    // A name that ends with a dot is the name without it on Windows: refused on every system, and as the name of a
    // session too (#32, review minor 3).
    [Theory]
    [InlineData("a.")]
    [InlineData("lab.")]
    [InlineData("lab..")]
    [InlineData("a.b.")]
    [InlineData("0.")]
    public void IsValid_EndsWithADot_IsFalseForASiteAndASession(string name)
    {
        Assert.False(SiteName.IsValid(name));
        Assert.False(HostSession.IsValidName(name));
    }

    // A device name of Windows, in any case, with or without an extension: Windows opens the device, so it is refused
    // on every system, and as the name of a session too (#32, review minor 3).
    [Theory]
    [InlineData("con")]
    [InlineData("CON")]
    [InlineData("Con")]
    [InlineData("prn")]
    [InlineData("PRN")]
    [InlineData("aux")]
    [InlineData("aUx")]
    [InlineData("nul")]
    [InlineData("NUL")]
    [InlineData("com1")]
    [InlineData("COM5")]
    [InlineData("com9")]
    [InlineData("lpt1")]
    [InlineData("LpT7")]
    [InlineData("lpt9")]
    [InlineData("con.txt")]
    [InlineData("NUL.json")]
    [InlineData("aux.a.b")]
    [InlineData("com1.x")]
    [InlineData("Lpt9.state")]
    public void IsValid_WindowsDeviceName_IsFalseForASiteAndASession(string name)
    {
        Assert.False(SiteName.IsValid(name));
        Assert.False(HostSession.IsValidName(name));
    }

    // Names close to a device name, or with a dot inside: still names (#32, review minor 3).
    [Theory]
    [InlineData("a.b")]
    [InlineData("my.site.lab")]
    [InlineData("x.con")]
    [InlineData("lab.nul")]
    [InlineData("console")]
    [InlineData("con1")]
    [InlineData("conx.txt")]
    [InlineData("nul_x")]
    [InlineData("aux-1")]
    [InlineData("com0")]
    [InlineData("com10")]
    [InlineData("lpt0")]
    [InlineData("lpt")]
    [InlineData("com")]
    [InlineData("acon")]
    public void IsValid_NearADeviceNameOrWithADotInside_IsTrueForASiteAndASession(string name)
    {
        Assert.True(SiteName.IsValid(name));
        Assert.True(HostSession.IsValidName(name));
    }
}
