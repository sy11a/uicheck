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

        Assert.Equal(new Uri("http://127.0.0.1:41234/screen/SO301000"), url);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/screen/SO301000")]
    [InlineData("so301000")]
    [InlineData("http://evil.example/screen/SO301000")]
    [InlineData("SO301000\n")]
    [InlineData("")]
    public void OpenUrl_AnythingElse_IsNull(string text)
        => Assert.Null(new AcuuiLayer().OpenUrl(Profile(), text));

    private static SiteProfile Profile(string text) => Profile() with { BaseUrl = new Uri(text) };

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
        Assert.Equal(new Uri("http://127.0.0.1:41234/screen/SO301000"), layer.OpenUrl(Profile(), "SO301000"));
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
        Assert.Equal(new Uri("http://127.0.0.1:41235/screen/SO301000"), second.OpenUrl(Profile("http://127.0.0.1:41235/"), "SO301000"));
    }

    [Fact]
    public void CacheLine_StaleBuilds_SaysYes()
    {
        string line = AcuuiLayer.CacheLine("b2", "b1", 100, string.Empty);

        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes from_cache=no transfer=100 delivery=network", line, StringComparison.Ordinal);
    }
}
