using Xunit;

namespace Uicheck.Acuui.Tests;

// The URL of the shell of a screen the layer opens when the shell is asked for: Main?ScreenId=<id> on the application
// root of the site, the other keys of the query after the id.
public sealed class ScreenAddressShellUrlTests
{
    [Theory]
    [InlineData("http://h:1/", "SO301000", "", "http://h:1/Main?ScreenId=SO301000")]
    [InlineData("http://h:1/AcuDemo/", "SO301000", "", "http://h:1/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("http://h:1/AcuDemo", "SO301000", "", "http://h:1/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("http://h:1/AcuDemo/", "SO301000", "OrderType=SO", "http://h:1/AcuDemo/Main?ScreenId=SO301000&OrderType=SO")]
    [InlineData("http://h:1/", "AR301000", "a=1&b=2", "http://h:1/Main?ScreenId=AR301000&a=1&b=2")]
    public void ShellUrl_IsTheMainPageOfTheApplicationRootWithTheOtherKeysAfterTheId(string site, string screen, string query, string expected) =>
        Assert.Equal(new Uri(expected), ScreenAddress.ShellUrl(new Uri(site), screen, query));

    [Fact]
    public void ShellUrl_OfATextThatIsNoScreenId_Throws() =>
        _ = Assert.Throws<ArgumentException>(() => ScreenAddress.ShellUrl(new Uri("http://h:1/"), "so301000", string.Empty));
}
