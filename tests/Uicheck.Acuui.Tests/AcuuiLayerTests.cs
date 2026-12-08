using Uicheck.Core;
using Uicheck.Core.Sites;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Acuui.Tests;

public sealed class AcuuiLayerTests
{
    private static SiteProfile Profile()
    {
        return new()
        {
            Name = "lab",
            BaseUrl = new Uri("http://127.0.0.1:41234/"),
            LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:41234/p"), Selector = "#x" },
        };
    }

    [Fact]
    public void AcuuiLayer_IsASiteLayer_NamedAcuui()
    {
        ISiteLayer layer = new AcuuiLayer();

        Assert.Equal("acuui", layer.Name);
    }

    [Fact]
    public void StaleHints_NameResetCachesAndTheScreenToDoItOn()
    {
        Assert.Contains("Reset Caches", AcuuiLayer.StaleHints, StringComparison.Ordinal);
        Assert.Contains("SM203510", AcuuiLayer.StaleHints, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenUrl_ScreenId_IsTheScreenPathOnTheBaseUrl()
    {
        Uri? url = new AcuuiLayer().OpenUrl(Profile(), "SO301000");

        Assert.Equal(new Uri("http://127.0.0.1:41234/Scripts/Screens/SO301000.html"), url);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/screen/SO301000")]
    [InlineData("so301000")]
    [InlineData("http://evil.example/screen/SO301000")]
    [InlineData("SO301000\n")]
    [InlineData("")]
    [InlineData("/Scripts/Screens/SO301000.html")]
    [InlineData("Main")]
    [InlineData("Main?Screen=SO301000")]
    [InlineData("Main?ScreenId=so301000")]
    [InlineData("Mainly?ScreenId=SO301000")]
    [InlineData("so301000?OrderType=SO")]
    public void OpenUrl_AnythingElse_IsNull(string text)
        => Assert.Null(new AcuuiLayer().OpenUrl(Profile(), text));

    private static SiteProfile Profile(string text) => Profile() with { BaseUrl = new Uri(text) };

    // The screen URL is relative to the base: a site in a virtual directory keeps it.
    [Theory]
    [InlineData("http://h/AcuDemo/", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("https://h:8443/a/b/", "https://h:8443/a/b/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/", "http://h/Scripts/Screens/SO301000.html")]
    public void OpenUrl_ABaseWithAPath_KeepsThePath(string site, string expected)
        => Assert.Equal(new Uri(expected), new AcuuiLayer().OpenUrl(Profile(site), "SO301000"));

    [Theory]
    [InlineData("SO301000?OrderType=SO", "http://h/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO")]
    [InlineData("SO301000?OrderType=SO&OrderNbr=SO003105", "http://h/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO&OrderNbr=SO003105")]
    [InlineData("SO301000?", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    public void OpenUrl_AScreenIdWithAQuery_KeepsTheQuery(string text, string expected)
    {
        Uri? url = new AcuuiLayer().OpenUrl(Profile("http://h/AcuDemo/"), text);

        Assert.Equal(expected, url?.AbsoluteUri);
    }

    // A URL of the shell opens the screen itself, with the other keys of the query in their order.
    [Theory]
    [InlineData("http://h/AcuDemo/Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("/AcuDemo/Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo/(W(1))/Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("(W(1))/Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo/main?screenid=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo/Main?SCREENID=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData(
        "http://h/AcuDemo/Main?OrderType=SO&ScreenId=SO301000&OrderNbr=SO003105",
        "http://h/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO&OrderNbr=SO003105")]
    [InlineData(
        "Main?ScreenId=SO301000&b=2&a=1",
        "http://h/AcuDemo/Scripts/Screens/SO301000.html?b=2&a=1")]
    [InlineData("http://h/AcuDemo/Main?ScreenId=SO301000#top", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo/Main?ScreenId=SO301000&x=1#top", "http://h/AcuDemo/Scripts/Screens/SO301000.html?x=1")]
    [InlineData("HTTP://H/AcuDemo/Main?ScreenId=SO301000", "http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    public void OpenUrl_AUrlOfTheShell_IsTheScreenUrl(string text, string expected)
    {
        Uri? url = new AcuuiLayer().OpenUrl(Profile("http://h/AcuDemo/"), text);

        Assert.Equal(expected, url?.AbsoluteUri);
    }

    // The shell of another origin is not the site: the layer leaves it to the core, which opens it as it is.
    [Theory]
    [InlineData("http://evil.example/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("https://h/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("http://h:8080/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("//evil.example/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("\\\\evil.example/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("ftp://h/AcuDemo/Main?ScreenId=SO301000")]
    public void OpenUrl_AShellOfAnotherOrigin_IsNotRewritten(string text)
    {
        AcuuiLayer layer = new();

        Assert.Null(layer.OpenUrl(Profile("http://h/AcuDemo/"), text));
        Assert.Null(layer.OpenNote(Profile("http://h/AcuDemo/"), text));
    }

    // The note is said only when the layer opened the screen instead of the shell typed.
    [Theory]
    [InlineData("http://h/AcuDemo/Main?ScreenId=SO301000")]
    [InlineData("Main?ScreenId=SO301000&OrderType=SO")]
    [InlineData("http://h/AcuDemo/(W(1))/Main?screenid=SO301000")]
    public void OpenNote_AUrlOfTheShell_SaysTheScreenWasOpened(string text)
        => Assert.Equal("opened the screen, not the shell", new AcuuiLayer().OpenNote(Profile("http://h/AcuDemo/"), text));

    [Theory]
    [InlineData("SO301000")]
    [InlineData("SO301000?OrderType=SO")]
    [InlineData("http://h/AcuDemo/Scripts/Screens/SO301000.html")]
    [InlineData("http://h/AcuDemo/screen/SO301000")]
    [InlineData("http://h/AcuDemo/Main")]
    [InlineData("/")]
    [InlineData("")]
    public void OpenNote_AnythingButTheShell_IsNull(string text)
        => Assert.Null(new AcuuiLayer().OpenNote(Profile("http://h/AcuDemo/"), text));

    // An old record holds the /screen/<id> URL: still read, never built.
    [Theory]
    [InlineData("http://h/screen/SO301000")]
    [InlineData("http://h/AcuDemo/screen/SO301000?v=2")]
    public void OldScreenUrl_IsReadButNotBuilt(string old)
    {
        AcuuiLayer layer = new();

        Assert.Equal("SO301000", layer.Category(old));
        Assert.Equal("SO301000", ScreenAddress.ScreenFromUrl(new Uri(old)));
        Assert.DoesNotContain("/screen/", layer.OpenUrl(Profile("http://h/AcuDemo/"), "SO301000")!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void ForSite_TheSameOriginTwice_IsTrue()
    {
        AcuuiLayer layer = new();

        Assert.True(layer.ForSite(Profile()));
        Assert.True(layer.ForSite(Profile()));
    }

    [Theory]
    [InlineData("http://127.0.0.1:41234/other/path/")]
    [InlineData("HTTP://127.0.0.1:41234")]
    public void ForSite_TheSameOriginWrittenOtherwise_IsTrue(string text)
    {
        AcuuiLayer layer = new();

        Assert.True(layer.ForSite(Profile()));
        Assert.True(layer.ForSite(Profile(text)));
    }

    // The name of the site is pinned with the first profile, as the origin is: a second profile of the same origin
    // under another name refuses, so one layer never quietly switches to the overlay of another site.
    [Fact]
    public void ForSite_TheSameOriginUnderAnotherName_IsFalseAndTheFirstNameStays()
    {
        AcuuiLayer layer = new();
        Assert.True(layer.ForSite(Profile()));

        Assert.False(layer.ForSite(Profile() with { Name = "alt" }));

        Assert.True(layer.ForSite(Profile()));
        Assert.Equal(new Uri("http://127.0.0.1:41234/Scripts/Screens/SO301000.html"), layer.OpenUrl(Profile(), "SO301000"));
    }

    [Fact]
    public void ForSite_AnotherHostCaseAndTheDefaultPort_IsTheSameOrigin()
    {
        AcuuiLayer layer = new();

        Assert.True(layer.ForSite(Profile("https://Lab.Example/")));
        Assert.True(layer.ForSite(Profile("https://lab.example:443/x/")));
    }

    [Theory]
    [InlineData("http://127.0.0.1:41235/")]
    [InlineData("https://127.0.0.1:41234/")]
    [InlineData("http://localhost:41234/")]
    public void ForSite_AnotherOrigin_IsFalseAndTheFirstOriginStays(string other)
    {
        AcuuiLayer layer = new();
        Assert.True(layer.ForSite(Profile()));

        bool second = layer.ForSite(Profile(other));

        Assert.False(second);
        Assert.False(layer.ForSite(Profile(other)));
        Assert.True(layer.ForSite(Profile()));
        Assert.Equal(new Uri("http://127.0.0.1:41234/Scripts/Screens/SO301000.html"), layer.OpenUrl(Profile(), "SO301000"));
    }

    [Fact]
    public void ForSite_AnotherOriginFirst_ThatOriginIsTheSiteOfTheLayer()
    {
        AcuuiLayer layer = new();
        Assert.True(layer.ForSite(Profile("http://127.0.0.1:41235/")));

        Assert.False(layer.ForSite(Profile()));
    }

    [Fact]
    public void OpenUrl_AProfileOfAnotherOrigin_FailsWithTheLayerServesAnotherSite()
    {
        AcuuiLayer layer = new();
        Assert.True(layer.ForSite(Profile()));

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
            () => layer.OpenUrl(Profile("http://127.0.0.1:41235/"), "SO301000"));

        Assert.Equal("the layer serves another site", failure.Message);
    }

    [Fact]
    public void OpenUrl_OnALayerWithoutASite_TakesTheSiteOfTheProfile()
    {
        AcuuiLayer layer = new();

        _ = layer.OpenUrl(Profile(), "SO301000");

        Assert.False(layer.ForSite(Profile("http://127.0.0.1:41235/")));
    }

    [Fact]
    public void ForSite_TwoInstances_EachServeTheirOwnOrigin()
    {
        AcuuiLayer first = new();
        AcuuiLayer second = new();

        Assert.True(first.ForSite(Profile()));
        Assert.True(second.ForSite(Profile("http://127.0.0.1:41235/")));
        Assert.Equal(new Uri("http://127.0.0.1:41235/Scripts/Screens/SO301000.html"), second.OpenUrl(Profile("http://127.0.0.1:41235/"), "SO301000"));
    }

    [Fact]
    public void CacheLine_StaleBuilds_SaysYes()
    {
        string line = AcuuiLayer.CacheLine("b2", "b1", 100, string.Empty);

        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes from_cache=no transfer=100 delivery=network", line, StringComparison.Ordinal);
    }
}
