using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// cache: the build of the page against the build of the server (decision 0002 B7).
public sealed partial class CacheTests
{
    [GeneratedRegex(@"^build=p""b1"" page=p""b1"" stale=no from_cache=(yes|no) transfer=\d+ delivery=\S+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Fresh { get; }

    [Fact]
    public async Task Cache_FreshPage_StaleNoCode0Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Assert.Matches(Fresh, reply.Line);
    }

    [Fact]
    public async Task Cache_AfterDeploy_StaleYesCode1Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("c", "open", "/");
        await lab.Fixture.DeployAsync();

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(1, reply.Code);
        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes ", reply.Line, StringComparison.Ordinal);
    }

    // The line of a page that shows no build, the server's build being b1 and no bundle on the page (issue #211).
    private const string NoPageBuild =
        "build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown";

    // Before any open the page of the session is about:blank: no build is read from it, so the verdict is unknown with
    // exit 0, never stale (issue #211).
    [Fact]
    public async Task Cache_BeforeAnyOpen_PageUnknownStaleUnknownCode0Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal((0, NoPageBuild), (reply.Code, reply.Line));
    }

    // An open page of the site that does not load the bundle of the build (window.__BUILD__ is not there).
    [Fact]
    public async Task Cache_OpenPageWithoutTheBuildMarker_PageUnknownStaleUnknownCode0Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply open = await lab.AskAsync("c", "open", "/__controls");
        Assert.Equal(0, open.Code);

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal((0, NoPageBuild), (reply.Code, reply.Line));
    }

    // A marker that gives blank text, null or undefined on the lab page (whose bundle came): no build read, unknown.
    [Theory]
    [InlineData("js:'   '")]
    [InlineData("js:' \\t\\n'")]
    [InlineData("js:null")]
    [InlineData("js:undefined")]
    public async Task Cache_MarkerGivesBlankText_PageUnknownStaleUnknownCode0Async(string marker)
    {
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            shape: profile => profile with { Build = profile.Build! with { Page = marker } });
        _ = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("build=p\"b1\" page=unknown stale=unknown from_cache=", reply.Line, StringComparison.Ordinal);
    }

    // The server does not tell its build: unknown, exit 0, whatever the page shows.
    [Fact]
    public async Task Cache_ServerBuildMissing_BuildUnknownStaleUnknownCode0Async()
    {
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            shape: profile => profile with { Build = profile.Build! with { Server = null } });
        _ = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Assert.StartsWith("build=unknown page=p\"b1\" stale=unknown from_cache=", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cache_NoBuildSettings_AnswersCode2AndOpenShowsNoBuildAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        HostReply open = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.DoesNotContain("build=", open.Line, StringComparison.Ordinal);
        Assert.Equal(2, reply.Code);
        Assert.Equal("no build settings for site lab", reply.Line);
    }
}
