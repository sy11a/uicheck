using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The cache command without a browser: the answer when the page is gone, and the readers of its line (the fresh test and
// the verdict) on the line of a page that shows no build (issue #211).
public sealed class CacheCommandTests
{
    private const string NoPageBuild =
        "build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri("http://127.0.0.1:5000/"),
        LoginProbe = new SiteLoginProbe { Url = new Uri("http://127.0.0.1:5000/__login/home"), Selector = "#signed-in" },
        Build = new SiteBuild
        {
            Page = "js:window.__BUILD__",
            Server = new Uri("http://127.0.0.1:5000/__build"),
            ServerJson = "build",
        },
    };

    // No page object (the browser is gone): the browser closed answer, exit 3, no verdict.
    [Fact]
    public async Task RunOnPage_NoPage_IsBrowserClosedExit3Async()
    {
        Answer answer = await CacheCommand.RunOnPageAsync(
            page: null, "lab", _profile, layer: null, TestContext.Current.CancellationToken);

        Assert.Equal(new Answer("browser closed: run the command again", ExitCode.Unavailable), answer);
    }

    // The line of a page that shows no build reads unknown and is not fresh.
    [Fact]
    public void Readers_PageWithoutABuild_VerdictUnknownNotFresh()
    {
        Answer answer = new(NoPageBuild, ExitCode.Ok);

        Assert.Equal("unknown", CacheCommand.Verdict(answer.Line));
        Assert.False(CacheCommand.IsFresh(answer));
    }
}
