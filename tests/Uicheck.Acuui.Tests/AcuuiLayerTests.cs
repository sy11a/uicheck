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

    [Fact]
    public void CacheLine_StaleBuilds_SaysYes()
    {
        string line = AcuuiLayer.CacheLine("b2", "b1", 100, string.Empty);

        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes from_cache=no transfer=100 delivery=network", line, StringComparison.Ordinal);
    }
}
