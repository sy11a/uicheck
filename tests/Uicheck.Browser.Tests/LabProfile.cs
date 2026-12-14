using Uicheck.Core.Sites;
using Uicheck.Testing;

namespace Uicheck.Browser.Tests;

// The profile of the fixture site: its login, its probe and its build settings.
internal static class LabProfile
{
    public static SiteProfile Make(Uri baseAddress, bool withBuild, string? layer = null, string name = "lab")
    {
        return new SiteProfile
        {
            Name = name,
            Layer = layer,
            Channel = BundledBrowser.Channel,
            BaseUrl = baseAddress,
            LoginUrl = new Uri(baseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(baseAddress, "/__login/home"), Selector = "#signed-in" },
            Build = withBuild
                ? new SiteBuild
                {
                    Page = "js:window.__BUILD__",
                    Server = new Uri(baseAddress, "/__build"),
                    ServerJson = "build",
                    Bundle = "/static/app.*.js",
                }
                : null,
        };
    }
}
